using NAudio.Wave;
using System.IO;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Threading;
using System.Runtime.InteropServices;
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
    // WinMM accepts shared PCM input. Keep packet framing identical to the test stream.
    const int Rate=16000, PacketMs=40, StallMs=2500;
    public const int PacketBytes=Rate*2*PacketMs/1000;
    readonly BlockingCollection<byte[]> q=new(1600/PacketMs);
    readonly WaveInEvent mic;
    readonly bool improve;
    int stopped,failed;
    bool Inactive=>Volatile.Read(ref stopped)!=0||Volatile.Read(ref failed)!=0;
    public event Action<string,bool> Heard;
    public event Action<string,bool,string> Button;
    public event Action<double> Level;
    public event Action<string> Failed;

    static void AddDevice(List<string> list,string name){
        // WinMM truncates names. Keep the old first match for saved preferences.
        string label=name;
        for(int n=2;list.Contains(label);n++)label=$"{name} ({n})";
        list.Add(label);
    }
    public static string[] Devices(){
        var a=new List<string>{"По умолчанию"};
        int count;
        try{count=WaveInEvent.DeviceCount;}catch{return a.ToArray();}
        for(int i=0;i<count;i++){
            // Preserve numeric IDs if one device vanishes during enumeration.
            string name;
            try{name=WaveInEvent.GetCapabilities(i).ProductName;}catch{name=null;}
            AddDevice(a,string.IsNullOrWhiteSpace(name)?$"Вход {i+1}":name);
        }
        return a.ToArray();
    }
    public Voice(int index,bool room){
        improve=room;
        mic=new WaveInEvent {DeviceNumber=index,WaveFormat=new WaveFormat(Rate,16,1),
                             BufferMilliseconds=PacketMs,NumberOfBuffers=6};
        mic.DataAvailable+=(s,e)=>{
            if(Inactive||e.BytesRecorded==0)return;
            // WaveInEvent reuses this buffer immediately after the callback returns.
            var data=e.Buffer.AsSpan(0,e.BytesRecorded).ToArray();
            try{
                if(!q.TryAdd(data))Fail("Не успеваю обработать звук. Закрой лишние программы.");
            }catch(InvalidOperationException){} // shutdown while copying
        };
        mic.RecordingStopped+=(s,e)=>Fail("Микрофон отключён. "+e.Exception?.Message);
    }
    void Fail(string reason){
        // A disconnect may also wake the stalled reader or cause a decoder error.
        if(Interlocked.Exchange(ref failed,1)!=0||Volatile.Read(ref stopped)!=0)return;
        q.CompleteAdding();
        Failed?.Invoke(reason);
    }
    static readonly JsonSerializerOptions GrammarJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    static string Grammar(string[] tokens){
        var lines=new List<string>{"[unk]","проверка голоса ошибся подождите нет не так сначала повторю я говорю другие слова","ну ой эм вернее точнее простите",
            "стоп отмена нет не подожди отменить отменяю"};
        var forms=new Dictionary<string,string[]>(StringComparer.Ordinal);
        var spoken=new string[tokens.Length];
        for(int i=0;i<tokens.Length;i++){
            string token=tokens[i];
            if(!forms.TryGetValue(token,out var variants))
                forms[token]=variants=MatchRu.Forms(token).ToArray();
            spoken[i]=variants[0];
        }
        // Vosk builds a bigram model. Overlap by one token so transitions at
        // phrase boundaries have the same support as those inside each phrase.
        for(int i=0;i<spoken.Length;i+=16){
            int start=Math.Max(0,i-1),end=Math.Min(i+16,spoken.Length);
            lines.Add(string.Join(" ",spoken,start,end-start));
        }
        if(spoken.Length>0)lines.Add(string.Join(" ",spoken,0,Math.Min(6,spoken.Length)));
        foreach(var variants in forms.Values)lines.AddRange(variants.Skip(1));
        // Give hesitations and aborts their own paths in Vosk. Without these,
        // "так, сейчас" can become "так, сначала" and a trailing "пауза"
        // may be lost. Do not insert or remove any words from decoded text.
        lines.AddRange(["ну вот","так сейчас","ой извините","э эм",
            "стой остановись погоди","пауза минутку отбой","пока не с"]);
        // Otherwise "стой" before the opening word may be decoded as "ой".
        if(spoken.Length>0)lines.Add("стой "+spoken[0]);
        return JsonSerializer.Serialize(lines,GrammarJson);
    }
    public static Decoder Make(RussianModel model,string[] tokens)=>new(model,Grammar(tokens));
    public async Task Start(string[] tokens,string[] names=null,bool bare=false){
        if(tokens==null&&names==null)throw new ArgumentException("Нет текста или команд.");
        Decoder rec=null;
        ButtonListener buttons=null;
        try{
            await Task.Run(()=>{
                if(Inactive)return;
                var model=ModelInstance.Value;
                if(tokens!=null)rec=Make(model,tokens);
                if(names!=null&&!Inactive)buttons=new ButtonListener(model,names,bare);
            });
        }catch{rec?.Dispose();buttons?.Dispose();throw;}
        if(Inactive){rec?.Dispose();buttons?.Dispose();return;}
        try{mic.StartRecording();}
        catch(Exception e){
            rec?.Dispose();buttons?.Dispose();
            throw new IOException("Проверь доступ к микрофону в Windows и выбранный вход. "+e.Message,e);
        }
        // Neither the blocking audio queue nor decoding should occupy a worker
        // needed by WinMM to dispatch its own buffers.
        _=Task.Factory.StartNew(()=>Work(rec,buttons),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    IEnumerable<byte[]> Packets(int timeout){
        while(!Inactive){
            // Silence arrives as ordinary PCM. Only missing packets signal a stall.
            if(q.TryTake(out var data,timeout)){yield return data;continue;}
            Fail("От микрофона перестал поступать звук. Проверь подключение.");
            yield break;
        }
    }
    void Work(Decoder rec,ButtonListener buttons){
        try{
            // One command per capture. No buffered utterances survive a transition.
            bool accepted=false;
            void ActionHeard(string name,bool click){
                if(accepted||Inactive)return;
                accepted=true;
                Button?.Invoke(name,click,buttons.Phrase);
            }
            Decode(rec,Packets(StallMs),improve,()=>Inactive||accepted,
                level=>Level?.Invoke(level),(s,final)=>Heard?.Invoke(s,final),buttons,ActionHeard);
        }catch(Exception e){Fail(e.Message);}
        finally{rec?.Dispose();buttons?.Dispose();}
    }
    sealed class InputFilter {
        double previous,filtered,gain=1,floor=.001;
        public double Process(byte[] bytes,bool improve){
            var samples=MemoryMarshal.Cast<byte,short>(bytes.AsSpan());
            if(samples.IsEmpty)return 0;
            double peak=0,energy=0;
            for(int i=0;i<samples.Length;i++){
                double v=samples[i];
                if(improve){
                    // First-order 75 Hz high pass, state preserved across packets.
                    filtered=.9714*(filtered+v-previous);previous=v;v=filtered;
                    samples[i]=(short)Math.Clamp(v,-32767,32767);
                    peak=Math.Max(peak,Math.Abs(v));
                }
                energy+=v*v;
            }
            double rms=Math.Sqrt(energy/samples.Length)/32768;
            if(improve){
                // Avoid lifting persistent low-level noise during a pause. No
                // gating or frame removal, even for very quiet consonants.
                floor+=(rms<floor ? .1 : .005)*(Math.Min(.008,rms)-floor);
                double target=rms>Math.Max(.0025,2*floor)?Math.Clamp(.05/rms,1,2):1;
                double cap=Math.Max(1,31200/Math.Max(1,peak));
                double next=Math.Min(cap,gain+.2*(target-gain));
                gain=Math.Min(cap,gain);
                if(gain!=1||next!=1){
                    double step=(next-gain)/samples.Length;
                    for(int i=0;i<samples.Length;i++){
                        gain+=step;
                        samples[i]=(short)(samples[i]*gain);
                    }
                }
                gain=next;
            }
            return Math.Clamp((20*Math.Log10(Math.Max(1e-6,rms))+63)/58,0,1);
        }
    }
    // The device and the Windows playback test use the same audio path.
    public static void Decode(Decoder rec,IEnumerable<byte[]> packets,bool improve,Func<bool> stoppedNow,
        Action<double> level,Action<string,bool> heard,ButtonListener buttons=null,Action<string,bool> button=null){
        var filter=new InputFilter();
        string last="",lastJson=null,heldFinal=null;
        foreach(var bytes in packets){
            if(stoppedNow())break;
            if(bytes.Length==0)continue;
            level(filter.Process(bytes,improve));
            buttons?.Feed(bytes,button);
            if(stoppedNow())break;
            if(rec==null)continue;
            // Don't let an early script endpoint dispose the capture just
            // before the same audio resolves into an actionable command.
            if(heldFinal!=null&&!buttons.IsDeciding){
                heard(heldFinal,true);heldFinal=null;
                if(stoppedNow())break;
            }
            bool final=rec.AcceptWaveform(bytes,bytes.Length);
            var result=final?rec.Result():rec.PartialResult();
            if(!final&&result==lastJson)continue;
            lastJson=final?null:result;
            using var json=JsonDocument.Parse(result);
            var words=json.RootElement.TryGetProperty(final?"text":"partial",out var t)?t.GetString()??"":"";
            if(final&&buttons?.IsDeciding==true){
                if(heldFinal!=null)heard(heldFinal,true);
                heldFinal=words;
            }else if(final||words!=last)heard(words,final);
            last=final?"":words;
        }
    }
    internal static void CheckAudio(Action<bool,string> check){
        // No physical microphone, timers or sleeps required on the CI runner.
        using(var test=new Voice(-1,true)){
            int failures=0;
            test.Failed+=_=>failures++;
            test.q.Add(new byte[PacketBytes]);
            using var packets=test.Packets(0).GetEnumerator();
            check(packets.MoveNext()&&failures==0,"silent buffer keeps capture alive");
            check(!packets.MoveNext()&&failures==1,"missing packets trigger recovery");
            test.Fail("late disconnect");
            check(failures==1,"one failure per capture session");
        }
        var names=new List<string>();
        AddDevice(names,"USB");AddDevice(names,"USB");
        check(names.SequenceEqual(new[]{"USB","USB (2)"}),"distinct duplicate inputs");
        var filter=new InputFilter();
        var pcm=new byte[PacketBytes];
        check(filter.Process(pcm,true)==0,"silent level");
        var samples=MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
        samples.Fill(250);
        var raw=pcm.ToArray();
        check(filter.Process(pcm,false)>0&&pcm.SequenceEqual(raw),"unprocessed PCM is unchanged");
        for(int i=0;i<10;i++){samples.Fill(250);filter.Process(pcm,true);}
        check(Math.Abs((int)samples[^1])<2,"sustained DC filtered");
        var words=Enumerable.Repeat("текст",2000).ToArray();
        words[15]="добрый";words[16]="день";words[^1]="конец";
        var grammar=Grammar(words);
        check(grammar.Contains("стоп")&&grammar.Contains("отмена")&&grammar.Contains("нет не"),"cancellation words available in grammar");
        check(grammar.Contains("так сейчас")&&grammar.Contains("ой извините"),"conversational starts and corrections");
        check(grammar.Contains("стой")&&grammar.Contains("остановись")&&grammar.Contains("погоди")&&
              grammar.Contains("пауза")&&grammar.Contains("минутку")&&grammar.Contains("отбой"),"spoken interruptions");
        check(grammar.Contains("стой текст"),"abort before the first word");
        check(grammar.Contains("добрый день")&&grammar.Contains("конец"),"long grammar preserves boundaries and last word");
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref stopped,1)!=0)return;
        q.CompleteAdding();
        try{mic.StopRecording();}catch{}
        try{mic.Dispose();}catch{}
    }
}
