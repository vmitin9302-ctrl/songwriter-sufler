using NAudio.Wave;
using System.IO;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Threading;
namespace Studio;
sealed class Voice : IDisposable {
    public static readonly string ModelFolder=Path.Combine(AppContext.BaseDirectory,"model");
    public static readonly Lazy<RussianModel> ModelInstance=new(()=>{
        Vosk.Vosk.SetLogLevel(-1);
        if(!File.Exists(Path.Combine(ModelFolder,"am","final.mdl")))throw new DirectoryNotFoundException("Не найдена русская модель. Повтори установку.");
        // The native library accepts a narrow path. Resolve all application data via
        // absolute paths and give Vosk a relative ASCII path in our install folder.
        string previous=Environment.CurrentDirectory;
        try{Environment.CurrentDirectory=AppContext.BaseDirectory;return new RussianModel("model");}
        finally{Environment.CurrentDirectory=previous;}
    });
    readonly BlockingCollection<byte[]> q=new(80);
    readonly WaveInEvent mic;
    readonly bool improve;
    int stopped;
    public event Action<string,bool> Heard;
    public event Action<double> Level;
    public event Action<string> Failed;
    public static string[] Devices(){
        var a=new List<string>{"По умолчанию"};
        try{for(int i=0;i<WaveInEvent.DeviceCount;i++)a.Add(WaveInEvent.GetCapabilities(i).ProductName);}catch{}
        return a.ToArray();
    }
    public Voice(int index,bool room){
        improve=room;
        mic=new WaveInEvent {DeviceNumber=index,WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=64,NumberOfBuffers=5};
        mic.DataAvailable+=(s,e)=>{
            if(Volatile.Read(ref stopped)!=0||e.BytesRecorded==0)return;
            var data=new byte[e.BytesRecorded];Buffer.BlockCopy(e.Buffer,0,data,0,data.Length);
            try{if(!q.TryAdd(data))Failed?.Invoke("Не успеваю обработать звук. Закрой лишние программы и повтори.");}catch(InvalidOperationException){}
        };
        mic.RecordingStopped+=(s,e)=>{if(Volatile.Read(ref stopped)==0)Failed?.Invoke(e.Exception?.Message??"Микрофон отключён.");};
    }
    public static Decoder Make(RussianModel model,string[] tokens){
        var lines=new List<string>{"[unk]","проверка голоса ошибся подождите нет не так сначала повторю я говорю другие слова","ну ой эм вернее точнее простите"};
        foreach(var phrase in tokens.Chunk(16))lines.Add(string.Join(" ",phrase.Select(MatchRu.Say)));
        // Give the initial phrase context even when followed by hundreds of words.
        lines.Add(string.Join(" ",tokens.Take(6).Select(MatchRu.Say)));
        foreach(var word in tokens.Distinct())lines.AddRange(MatchRu.Forms(word).Skip(1));
        return new Decoder(model,JsonSerializer.Serialize(lines,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
    }
    public async Task Start(string[] tokens){
        var rec=await Task.Run(()=>Make(ModelInstance.Value,tokens));
        if(Volatile.Read(ref stopped)!=0){rec?.Dispose();return;}
        _=Task.Run(()=>Work(rec));
        mic.StartRecording();
    }
    // The device and the Windows playback test use the same audio path.
    void Work(Decoder rec){
        try{
            Decode(rec,q.GetConsumingEnumerable(),improve,()=>Volatile.Read(ref stopped)!=0,
                level=>Level?.Invoke(level),(s,final)=>Heard?.Invoke(s,final));
        }catch(Exception e){if(Volatile.Read(ref stopped)==0)Failed?.Invoke(e.Message);}
        finally{rec.Dispose();}
    }
    public static void Decode(Decoder rec,IEnumerable<byte[]> packets,bool improve,Func<bool> stoppedNow,
        Action<double> level,Action<string,bool> heard){
            double previous=0,filtered=0,gain=1;
            string last="";
            foreach(var bytes in packets){
                if(stoppedNow())break;
                double peak=0,energy=0;
                for(int i=0;i+1<bytes.Length;i+=2){
                    double v=BitConverter.ToInt16(bytes,i);
                    if(improve){
                        filtered=.9714*(filtered+v-previous);previous=v;v=filtered;
                        short f=(short)Math.Clamp(v,-32767,32767);
                        bytes[i]=(byte)f;bytes[i+1]=(byte)(f>>8);
                    }
                    energy+=v*v;peak=Math.Max(peak,Math.Abs(v));
                }
                double rms=Math.Sqrt(energy*2/bytes.Length)/32768;
                level(Math.Clamp((20*Math.Log10(Math.Max(1e-6,rms))+63)/58,0,1));
                if(improve){
                    var target=rms>.003?Math.Clamp(.05/rms,1,2):1;
                    gain=Math.Min(Math.Max(1,31200/Math.Max(1,peak)),gain+.25*(target-gain));
                    for(int i=0;i+1<bytes.Length;i+=2){
                        short f=(short)Math.Clamp(BitConverter.ToInt16(bytes,i)*gain,-32767,32767);
                        bytes[i]=(byte)f;bytes[i+1]=(byte)(f>>8);
                    }
                }
                bool final=rec.AcceptWaveform(bytes,bytes.Length);
                var result=final?rec.Result():rec.PartialResult();
                using var json=JsonDocument.Parse(result);
                var words=json.RootElement.TryGetProperty(final?"text":"partial",out var t)?t.GetString()??"":"";
                if(final||words!=last)heard(words,final);
                last=final?"":words;
            }
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref stopped,1)!=0)return;
        q.CompleteAdding();
        try{mic.StopRecording();}catch{}
        try{mic.Dispose();}catch{}
    }
}