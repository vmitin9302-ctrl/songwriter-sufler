"""One local process, no files or sockets for dictation. stdin/stdout are private pipes."""
import base64
import json
import os
from pathlib import Path
import sys

os.environ.update(HF_HUB_OFFLINE='1', HF_HUB_DISABLE_TELEMETRY='1',
                  OMP_NUM_THREADS='2', OPENBLAS_NUM_THREADS='1', TOKENIZERS_PARALLELISM='false')
import numpy as np
import onnxruntime as ort
from tokenizers import Tokenizer
from faster_whisper import WhisperModel

root = Path(__file__).resolve().parent
options = ort.SessionOptions()
options.intra_op_num_threads = 2
options.inter_op_num_threads = 1
options.add_session_config_entry("session.intra_op.allow_spinning", "0")
network = ort.InferenceSession(str(root / 'semantic/model_quint8_avx2.onnx'), options,
                               providers=['CPUExecutionProvider'])
encoder = Tokenizer.from_file(str(root / 'semantic/tokenizer.json'))
encoder.enable_truncation(max_length=112)
encoder.enable_padding(pad_id=1, pad_token='<pad>')
whisper = WhisperModel(str(root / 'whisper'), device='cpu', compute_type='int8', cpu_threads=2,
                       num_workers=1, local_files_only=True)


def compare(said, expected):
    lines = encoder.encode_batch([said, expected])
    tokens = np.array([line.ids for line in lines], dtype=np.int64)
    mask = np.array([line.attention_mask for line in lines], dtype=np.int64)
    fields = {'input_ids': tokens, 'attention_mask': mask, 'token_type_ids': np.zeros_like(mask)}
    vectors = network.run(None, {entry.name: fields[entry.name] for entry in network.get_inputs()})[0]
    both = np.sum(vectors * mask[:, :, None], axis=1)
    both /= np.maximum(np.linalg.norm(both, axis=1, keepdims=True), 1e-8)
    return float(both[0] @ both[1])


def check(audio, expected):
    if not 9600 <= len(audio) <= 16000 * 2 * 20 or len(audio) % 2:
        return {}
    pcm = np.frombuffer(audio, dtype='<i2').astype(np.float32) / 32768
    if np.max(np.abs(pcm)) < 0.008:
        return {}
    parts, _ = whisper.transcribe(pcm, language='ru', task='transcribe', beam_size=1,
                                  temperature=0, condition_on_previous_text=False, vad_filter=False,
                                  without_timestamps=True, max_new_tokens=110)
    parts = list(parts)
    if not parts or any(x.no_speech_prob > .55 or x.avg_logprob < -1.05 for x in parts):
        return {}
    words = ' '.join(s.text.strip() for s in parts).strip()[:420]
    return {'words': words, 'score': compare(words, expected[:420])} if words and expected else {}


if __name__ == '__main__':
    if len(sys.argv) == 3 and sys.argv[1] == '--check':
        result = check(Path(sys.argv[2]).read_bytes(), 'Друзья, всем привет!')
        if not result or result['score'] < .45 or compare('Открываем раздел Песни', 'Открываем раздел Песни') < .98:
            raise RuntimeError('neural speech test failed')
        print('Local Faster-Whisper + MiniLM OK', round(result['score'], 2))
        sys.exit(0)
    print('READY', flush=True)
    for line in sys.stdin.buffer:
        try:
            packet = json.loads(line)
            response = check(base64.b64decode(packet['pcm'], validate=True), packet['expected'])
        except Exception:
            response = {'error': True}
        print(json.dumps(response, ensure_ascii=True, allow_nan=False), flush=True)
