using NAudio.Wave;
using System.IO;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Encodings.Web;
using System.Threading;
using System.Runtime.InteropServices;
namespace Studio;
sealed partial class Voice : IDisposable {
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
    readonly int index;
    Capture source;
    Task worker;
    byte[][] catchup=[];
    int epoch,muted;
    public bool ProtectPlayback {get;set;}=true;
    public string[] Hints {get;set;}
    public event Action<bool> Playback;
    public event Action<int> LiveReady;
    public bool LiveEpoch(int generation)=>!Inactive&&Volatile.Read(ref epoch)==generation&&Volatile.Read(ref muted)==0;
    internal const int NeuralPcmLimit=Rate*2*20;
    public event Action<string,bool> CatchUp;
    public event Action<byte[]> Utterance;
    readonly bool improve;
    int stopped,failed;
    bool Inactive=>Volatile.Read(ref stopped)!=0||Volatile.Read(ref failed)!=0;
    public event Action<string,bool> Heard;
    public event Action<string,bool,string> Button;
    public event Action<string> CommandFeedback;
    int acceptedEpoch=-1;
    public bool CanDeliverButton=>!Inactive&&Volatile.Read(ref muted)==0&&Volatile.Read(ref acceptedEpoch)==Volatile.Read(ref epoch);
    public event Action<double> Level;
    public event Action<string> Failed;

    // Numeric WinMM indexes change when a microphone is disconnected.
    // Query the endpoint without opening it. Never persist a raw device path.
    [DllImport("winmm.dll",ExactSpelling=true)]
    static extern uint waveInMessage(nint device,uint message,nint value,nuint size);
    static string Endpoint(int index){
        if(!OperatingSystem.IsWindows())return "";
        const uint getId=0x0800+17,getSize=0x0800+18; // DRV_QUERYFUNCTIONINSTANCEID(SIZE)
        nint buffer=Marshal.AllocHGlobal(4096);
        try{
            if(waveInMessage(index,getSize,buffer,0)!=0)return "";
            int size=Marshal.ReadInt32(buffer);
            if(size is <4 or >4096||size%2!=0||waveInMessage(index,getId,buffer,(nuint)size)!=0)return "";
            var id=Marshal.PtrToStringUni(buffer,size/2).TrimEnd('\0');
            if(string.IsNullOrWhiteSpace(id))return "";
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(id)));
        }finally{Marshal.FreeHGlobal(buffer);}
    }
    internal sealed record Input(string Label,string Name,string Id);
    static void AddDevice(List<Input> list,string name,string id){
        string label=name;
        for(int n=2;list.Any(d=>d.Label==label);n++)label=$"{name} ({n})";
        list.Add(new(label,name,id));
    }
    internal static Input[] Devices(){
        var list=new List<Input>{new("По умолчанию","","")};
        int count;
        try{count=WaveInEvent.DeviceCount;}catch{return list.ToArray();}
        for(int i=0;i<count;i++){
            string name;
            try{name=WaveInEvent.GetCapabilities(i).ProductName;}catch{name=null;}
            AddDevice(list,string.IsNullOrWhiteSpace(name)?$"Вход {i+1}":name,Endpoint(i));
        }
        return list.ToArray();
    }
    internal static int ResolveDevice(Input[] list,string label,string id){
        if(!string.IsNullOrWhiteSpace(id)){
            int k=Array.FindIndex(list,d=>d.Id==id);
            return k>0&&Array.FindLastIndex(list,d=>d.Id==id)==k?k:-1;
        }
        if(string.IsNullOrWhiteSpace(label)||label==list[0].Label)return 0;
        int i=Array.FindIndex(list,d=>d.Label==label);
        return i>0&&list.Count(d=>d.Name==list[i].Name)==1?i:-1;
    }
    public string EndpointId {get;init;}="";
    public Voice(int index,bool room){this.index=index;improve=room;}
    void Fail(string reason){
        // A disconnect may also wake the stalled reader or cause a decoder error.
        if(Interlocked.Exchange(ref failed,1)!=0||Volatile.Read(ref stopped)!=0)return;
        Failed?.Invoke(reason);
    }
    static readonly JsonSerializerOptions GrammarJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    static string Grammar(string[] tokens,string[] hints=null){
        var lines=new List<string>{"[unk]","проверка голоса ошибся подождите нет не так сначала повторю я говорю другие слова","ну ой эм вернее точнее простите",
            "стоп отмена нет не подожди отменить отменяю"};
        lines.AddRange(["давай ещё раз","повторим дубль"]);
        if(hints!=null)lines.AddRange(hints.Where(h=>!string.IsNullOrWhiteSpace(h)));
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
    public static Decoder Make(RussianModel model,string[] tokens,string[] hints=null)=>new(model,Grammar(tokens,hints));
    public async Task Start(string[] tokens,string[] names=null,bool bare=false,IDisposable carry=null){
        if(tokens==null&&names==null)throw new ArgumentException("Нет текста или команд.");
        if(source!=null)throw new InvalidOperationException("Микрофон уже запущен.");
        Decoder rec=null;
        ButtonListener buttons=null;
        void Prepare(){
            if(Inactive)return;
            var model=ModelInstance.Value;
            if(tokens!=null)rec=Make(model,tokens,Hints);
            if(names!=null&&!Inactive)buttons=new ButtonListener(model,names,bare);
        }
        try{
            await Task.Run(Prepare);
            if(Inactive)return;
            if(index>=0&&EndpointId!=""&&Endpoint(index)!=EndpointId)
                throw new IOException("Список входов изменился. Выбери микрофон заново.");
            source=(carry as Carry)?.Take();
            if(source!=null&&!source.Attach(this)){
                source.Close();source=null;
            }
            if(source==null){
#if BROWSER_CHECK
                throw new IOException("Audio fixture missing. Refusing to open a physical microphone.");
#else
                source=new Capture(this);
                source.Start();
#endif
            }
            if(Inactive)return;
            if(index>=0&&EndpointId!=""&&Endpoint(index)!=EndpointId)
                throw new IOException("Вход изменился во время подключения. Выбери микрофон заново.");
            if(Volatile.Read(ref muted)!=0)Playback?.Invoke(true);
        }catch(Exception e){
            source?.Close();
            rec?.Dispose();buttons?.Dispose();
            throw new IOException("Проверь доступ к микрофону в Windows и выбранный вход. "+e.Message,e);
        }finally{
            if(Inactive){
                source?.Close(this);
                rec?.Dispose();buttons?.Dispose();
            }
        }
        // The audio queue must not occupy a worker needed by WinMM.
        worker=Task.Factory.StartNew(()=>Work(rec,buttons,tokens,names,bare),
            CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    IEnumerable<byte[]> Packets(int timeout){
        while(!Inactive){
            if(q.TryTake(out var data,timeout)){yield return data;continue;}
            if(Inactive)yield break;
            Fail("От микрофона перестал поступать звук. Проверь подключение.");
            yield break;
        }
    }
    static double Energy(byte[] data){
        var samples=MemoryMarshal.Cast<byte,short>(data.AsSpan());
        double sum=0;
        foreach(double s in samples)sum+=s*s;
        return samples.Length==0?0:Math.Sqrt(sum/samples.Length);
    }

    // A phrase may straddle the hand-off. Keep sending it only to CatchUp
    // until a real pause, then use a fresh decoder for the next live phrase.
    // No queued transition audio is fed to buttons, retakes or Whisper.
    void Replay(Decoder rec,byte[][] history,Func<bool> stop){
        if(history.Length==0)return;
        int quiet=0,voiced=0;
        const int pause=Rate*2*360/1000;
        bool spoke=false;
        // A stationary noise floor must not extend replay into the first
        // live command. Estimate it only from the quietest retained frames.
        double threshold=90;
        if(history.Length>=10){
            var energy=history.Select(Energy).Order().ToArray();
            threshold=Math.Clamp(energy[energy.Length/10]*1.8,90,400);
        }
        IEnumerable<byte[]> Bridge(){
            foreach(var pcm in history){
                if(stop())yield break;
                if(Energy(pcm)>threshold){quiet=0;spoke=true;voiced+=pcm.Length;}else quiet+=pcm.Length;
                yield return pcm;
            }
            // A short transient in the old buffer is not a spoken phrase.
            // Feed the transient only to the buffered decoder.
            if(!spoke||voiced<Rate*2*80/1000||quiet>=pause)yield break;
            // Bound the extra wait in a noisy room. At timeout only the text
            // can advance. The old and the new commands never share a decoder.
            for(int n=0;n<3000/PacketMs&&quiet<pause&&!stop();n++){
                if(!q.TryTake(out var pcm,StallMs))yield break;
                if(pcm.Length==0||stop())yield break;
                quiet=Energy(pcm)>threshold?0:quiet+pcm.Length;
                yield return pcm;
            }
        }
        Decode(rec,Bridge(),improve,stop,_=>{},(s,f)=>{if(!stop())CatchUp?.Invoke(s,f);});
        if(rec!=null&&spoke&&!stop()){
            using var doc=JsonDocument.Parse(rec.FinalResult());
            if(!stop()&&doc.RootElement.TryGetProperty("text",out var text)&&!string.IsNullOrWhiteSpace(text.GetString()))
                CatchUp?.Invoke(text.GetString(),true);
        }
    }
    void Work(Decoder rec,ButtonListener buttons,string[] tokens,string[] names,bool bare){
        try{
            bool accepted=false;
            int generation=0,announced=-1;
            void Ready(){
                if(announced==generation||!LiveEpoch(generation))return;
                announced=generation;
                LiveReady?.Invoke(generation);
            }
            bool Stale()=>Inactive||accepted||Volatile.Read(ref epoch)!=generation;
            bool StopNow()=>Stale()||Volatile.Read(ref muted)!=0;
            void ActionHeard(string name,bool click){
                if(StopNow())return;
                accepted=true;
                Volatile.Write(ref acceptedEpoch,generation);
                Button?.Invoke(name,click,buttons.Phrase);
            }
            var history=Interlocked.Exchange(ref catchup,[]);
            if(history.Length!=0){
                try{Replay(rec,history,StopNow);}
                finally{foreach(var pcm in history)Array.Clear(pcm);}
                rec?.Dispose();rec=null;
            }
            while(!Inactive&&!accepted){
                // Reset both decoders after playback. Ignoring only callbacks
                // would let an old partial command fire on the next silence.
                if(Volatile.Read(ref epoch)!=generation){
                    rec?.Dispose();rec=null;
                    buttons?.Dispose();buttons=null;
                    generation=Volatile.Read(ref epoch);
                }
                if(rec==null&&tokens!=null)rec=Make(ModelInstance.Value,tokens,Hints);
                if(buttons==null&&names!=null)buttons=new ButtonListener(ModelInstance.Value,names,bare);
                if(buttons!=null&&CommandFeedback!=null)
                    buttons.Feedback=message=>{if(!StopNow())CommandFeedback?.Invoke(message);};
                // Signal only after replay completed and both fresh decoders
                // exist. If playback is active wait for the first unmuted PCM.
                Ready();
                Decode(rec,Packets(StallMs),improve,Stale,
                    x=>{if(!StopNow()){Ready();Level?.Invoke(x);}},
                    (s,f)=>{if(!StopNow())Heard?.Invoke(s,f);},buttons,ActionHeard,
                    Utterance==null?null:pcm=>{if(!StopNow())Utterance?.Invoke(pcm);},
                    ()=>{if(!StopNow())CommandFeedback?.Invoke("Реплика длиннее 20 секунд. Продолжаю основное распознавание.");});
            }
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
    // Keep only one completed segment in RAM. Do not splice together chunks
    // of long speech or hand Whisper a phrase missing its beginning.
    sealed class Segment {
        public bool Overflow=>overflow;
        readonly Queue<byte[]> data=new();
        int size;
        bool active,overflow;
        public void Push(byte[] pcm){
            if(overflow)return;
            if(!active){
                active=Energy(pcm)>75;
                while(!active&&data.Count>=6)size-=data.Dequeue().Length;
            }
            if(size+pcm.Length>NeuralPcmLimit){data.Clear();overflow=true;return;}
            data.Enqueue(pcm);size+=pcm.Length;
        }
        public byte[] Finish(){
            var output=active&&!overflow?new byte[size]:null;
            int at=0;
            if(output!=null)foreach(var pcm in data){pcm.CopyTo(output,at);at+=pcm.Length;}
            data.Clear();size=0;active=overflow=false;
            return output;
        }
    }
    // The device and the Windows playback test use the same audio path.
    public static void Decode(Decoder rec,IEnumerable<byte[]> packets,bool improve,Func<bool> stoppedNow,
        Action<double> level,Action<string,bool> heard,ButtonListener buttons=null,Action<string,bool> button=null,Action<byte[]> utterance=null,Action overflow=null){
        var filter=new InputFilter();
        string last="",lastJson=null,heldFinal=null;
        Segment segment=utterance==null?null:new();
        byte[] heldPcm=null;
        void Finish(string words,byte[] pcm){
            if(stoppedNow())return;
            if(pcm!=null)utterance(pcm);
            if(!stoppedNow())heard(words,true);
        }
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
                Finish(heldFinal,heldPcm);heldFinal=null;heldPcm=null;
                if(stoppedNow())break;
            }
            if(segment!=null&&!segment.Overflow){segment.Push(bytes);if(segment.Overflow)overflow?.Invoke();}
            bool final=rec.AcceptWaveform(bytes,bytes.Length);
            var result=final?rec.Result():rec.PartialResult();
            if(!final&&result==lastJson)continue;
            lastJson=final?null:result;
            using var json=JsonDocument.Parse(result);
            var words=json.RootElement.TryGetProperty(final?"text":"partial",out var t)?t.GetString()??"":"";
            if(final&&buttons?.IsDeciding==true){
                if(heldFinal!=null)Finish(heldFinal,heldPcm);
                heldFinal=words;heldPcm=segment?.Finish();
            }else if(final)Finish(words,segment?.Finish());
            else if(words!=last)heard(words,false);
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
        var names=new List<Input>{new("По умолчанию","","")};
        AddDevice(names,"USB","a");AddDevice(names,"USB","b");
        check(names[2].Label=="USB (2)"&&ResolveDevice([..names],"USB","")==-1&&
            ResolveDevice([names[0],names[2],names[1]],"USB","a")==2&&ResolveDevice([..names],"USB","gone")==-1,
            "duplicate names use endpoint identity, require confirmation if unknown");
        var segment=new Segment();
        var sample=Enumerable.Repeat((byte)8,PacketBytes).ToArray();
        for(int i=0;i<NeuralPcmLimit/PacketBytes;i++)segment.Push(sample);
        check(!segment.Overflow&&segment.Finish()?.Length==640000,"local neural limit includes exactly twenty seconds");
        for(int i=0;i<=NeuralPcmLimit/PacketBytes;i++)segment.Push(sample);
        check(segment.Overflow&&segment.Finish()==null&&!segment.Overflow,"oversize segment is skipped and reset");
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
        check(grammar.Contains("давай ещё раз")&&grammar.Contains("повторим дубль")
            &&Grammar(words,["открывай раздел"]).Contains("открывай раздел"),"retakes and optional intent hints");
        CheckCapture(check);
    }
    public void Dispose(){
        if(Interlocked.Exchange(ref stopped,1)!=0)return;
        source?.Close(this);
        q.CompleteAdding();
        while(q.TryTake(out _)){}
        foreach(var pcm in Interlocked.Exchange(ref catchup,[]))Array.Clear(pcm);
    }
}
