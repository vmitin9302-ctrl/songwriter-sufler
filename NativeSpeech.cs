using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace Studio;

// Vosk 0.3.38's managed grammar overload marshals the string as ANSI on Windows.
// The C API expects UTF-8 for grammar, vocabulary queries and all returned JSON.
internal static class SpeechApi {
    const string Lib="libvosk";
    // Vosk borrows each const char* for the duration of its call. Keep the
    // final zero byte explicit and reject hidden suffixes after embedded NUL.
    internal static byte[] Utf8Z(string text){
        ArgumentNullException.ThrowIfNull(text);
        if(text.Contains('\0'))throw new ArgumentException("Недопустимый нулевой символ.",nameof(text));
        int count=Encoding.UTF8.GetByteCount(text);
        var bytes=new byte[checked(count+1)];
        Encoding.UTF8.GetBytes(text.AsSpan(),bytes.AsSpan(0,count));
        return bytes;
    }
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern IntPtr vosk_model_new([In] byte[] path);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern void vosk_model_free(IntPtr model);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern int vosk_model_find_word(RussianModel model,[In] byte[] word);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern IntPtr vosk_recognizer_new_grm(RussianModel model,float rate,[In] byte[] grammar);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern void vosk_recognizer_free(IntPtr recognizer);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern int vosk_recognizer_accept_waveform(Decoder recognizer,byte[] pcm,int length);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern IntPtr vosk_recognizer_result(Decoder recognizer);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern IntPtr vosk_recognizer_partial_result(Decoder recognizer);
    [DllImport(Lib, CallingConvention=CallingConvention.Cdecl)]
    internal static extern IntPtr vosk_recognizer_final_result(Decoder recognizer);
}
internal sealed class RussianModel:SafeHandleZeroOrMinusOneIsInvalid {
    public RussianModel(string folder):base(true){
        SetHandle(SpeechApi.vosk_model_new(SpeechApi.Utf8Z(folder)));
        if(IsInvalid)throw new InvalidOperationException("Не удалось открыть модель речи. Повтори установку.");
        if(!Contains("привет"))throw new InvalidOperationException("Не читается русский словарь модели речи.");
    }
    public bool Contains(string word)=>SpeechApi.vosk_model_find_word(this,SpeechApi.Utf8Z(word))>=0;
    protected override bool ReleaseHandle(){SpeechApi.vosk_model_free(handle);return true;}
}
internal sealed class Decoder:SafeHandleZeroOrMinusOneIsInvalid {
    public Decoder(RussianModel model,string grammar):base(true){
        SetHandle(SpeechApi.vosk_recognizer_new_grm(model,16000f,SpeechApi.Utf8Z(grammar)));
        if(IsInvalid)throw new InvalidOperationException("Не удалось подготовить словарь. Проверь текст раздела.");
    }
    public bool AcceptWaveform(byte[] data,int len){
        if(len<0||len>data.Length||len%2!=0)throw new ArgumentOutOfRangeException(nameof(len));
        int result=SpeechApi.vosk_recognizer_accept_waveform(this,data,len);
        if(result<0)throw new InvalidOperationException("Ошибка распознавания звука.");
        return result!=0;
    }
    // Native result buffers belong to the decoder and change on its next call.
    static string Read(IntPtr p)=>Marshal.PtrToStringUTF8(p)??throw new InvalidOperationException("Пустой ответ модели речи.");
    public string Result()=>Read(SpeechApi.vosk_recognizer_result(this));
    public string PartialResult()=>Read(SpeechApi.vosk_recognizer_partial_result(this));
    public string FinalResult()=>Read(SpeechApi.vosk_recognizer_final_result(this));
    protected override bool ReleaseHandle(){SpeechApi.vosk_recognizer_free(handle);return true;}
}