"""Generate a synthetic public test phrase for Windows CI, never shipped with the app."""
from pathlib import Path
import sys
import numpy as np
from piper.voice import PiperVoice, SynthesisConfig

voice = PiperVoice.load(sys.argv[1])
config = SynthesisConfig(length_scale=1.08, noise_scale=0.3, noise_w_scale=0.25)
def render(text, path):
    audio = [chunk.audio_float_array for chunk in voice.synthesize(text, syn_config=config)]
    samples = np.concatenate(audio)
    duration = len(samples) / voice.config.sample_rate
    at = np.arange(round(duration * 16000)) * voice.config.sample_rate / 16000
    mono = np.interp(at, np.arange(len(samples)), samples)
    pcm = (np.clip(mono, -1, 1) * 14000).astype("<i2")
    path.write_bytes(bytes(6400) + pcm.tobytes() + bytes(96000))


target = Path(sys.argv[2])
render("Друзья, всем привет!", target)
for name, text in (
    ("open", "Нажми все функции."),
    ("point", "Наведи на песни."),
    ("stop", "Стой, нажми все функции."),
    ("no", "Не нажимай песни."),
    ("label", "Песни."),
):
    render(text, target.with_name(name + ".pcm"))
