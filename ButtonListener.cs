using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
namespace Studio;

// Separate from the script decoder. Its grammar changes with the current Chrome
// screen. Nothing here moves the mouse or resolves a label to a DOM element.
internal sealed class ButtonListener : IDisposable {
    // Present in the bundled Vosk 0.3.38. Require timings as well as text:
    // Vosk can silently drop an unknown prefix or suffix even with [unk].
    [DllImport("libvosk",CallingConvention=CallingConvention.Cdecl)]
    static extern void vosk_recognizer_set_words(Decoder decoder,int enabled);

    static readonly string[] Click=[
        "открой","открываю","нажми","нажимаю","перейди на"
    ];
    static readonly string[] Hover=["наведи на","наведи мышку на","наведи курсор на"];
    static readonly string[] Controls=["на кнопку","кнопку","на","раздел","вкладку"];
    static readonly string[] Guards=[
        "[unk]","не","нет","стоп","стой","пауза","подожди","погоди","остановись","отбой","отмена","отмени",
        "не надо","пока не","я не","нет не","не нажимай","не открывай","не выбирай",
        "я","мы","он","тут","здесь","как","есть","а","и","вот","это","что","если","уже","сначала",
        "сейчас","потом","можно","мне","надо","скажи","говорю","скажу","сказал","сказать","покажу",
        "например","пожалуйста","давайте","кнопка","как открыть","чтобы открыть","как нажать",
        "открываем","нажимаем","как открою","как открой","как открываю","я открываю","я нажимаю","открою","пишет","письма","почту","песню","песня","пестик","песни не","делать","открой мне"
    ];
    static bool Cancel(string text)=>text.Split(' ').Any(w=>w is
        "не" or "нет" or "стоп" or "стой" or "пауза" or "подожди" or "погоди" or "остановись" or
        "отбой" or "отмена" or "отмени" or "[unk]");

    // Vosk compiles a bigram model, not an allowlist. Only accept a whole,
    // unambiguous utterance. Never search inside a sentence or use MatchRu's
    // tolerant script alignment for a command.
    readonly record struct Command(string Name,bool Click,bool Bare);
    sealed class Commands {
        readonly HashSet<string> names;
        readonly bool bare;
        readonly IntentRu.Screen intents;
        public Commands(IEnumerable<string> keys,bool bare){
            names=new(keys.Where(s=>!string.IsNullOrWhiteSpace(s)&&!Cancel(s)),StringComparer.Ordinal);
            intents=new IntentRu.Screen(names);
            names.RemoveWhere(n=>n.StartsWith(IntentRu.Marker,StringComparison.Ordinal));
            this.bare=bare;
        }
        public string Grammar(){
            var lines=new List<string>(Guards);
            foreach(var verb in Click.Concat(Hover)){
                foreach(var prefix in new[]{"не","нет","стоп","стой","я","сейчас","отмена"})
                    lines.Add(prefix+" "+verb);
                lines.Add(verb+" не");
                lines.Add(verb+" стоп");
                foreach(var control in Controls)lines.Add(verb+" "+control);
                foreach(var name in names)lines.Add(verb+" "+name);
            }
            // Model common menu links and negations explicitly so a quiet
            // "не" is less likely to be absorbed into the next word.
            foreach(var name in names){
                lines.Add("не "+name);
                if(name is "песни" or "медиа" or "главную" or "чарты" or "тарифы" or "мои тексты" or "мои релизы" or "публикацию музыки" or "мою артист страницу"){
                    for(int i=0;i<25;i++)lines.Add("открой "+name);
                    if(name=="песни")for(int i=0;i<20;i++){
                        lines.Add("открой песни");lines.Add("наведи на песни");
                    }
                    for(int i=0;i<4;i++){
                        lines.Add("кнопку "+name);
                        lines.Add("на "+name);
                        lines.Add("наведи на "+name);
                    }
                }
            }
            for(int i=0;i<18;i++)
                foreach(var verb in Click){
                    lines.Add("я "+verb);
                    lines.Add("не "+verb);
                    lines.Add(verb+" не");
                    lines.Add("как "+verb);
                }
            if(bare){
                // Vosk estimates transition weights from repeated examples.
                // Balance this single-word destination against the many longer
                // phrases starting with it. This changes no confidence checks.
                if(names.Contains("главная"))for(int i=0;i<125;i++)lines.Add("главная");
                lines.AddRange(names);
                foreach(var name in names){
                    if(name is "песни" or "все функции")lines.Add("кнопка "+name);
                    if(name is "песни" or "все функции" or "фотоконкурс" or "главная" or "тарифы" or "мои тексты" or "мои релизы" or "чарты")
                        for(int i=0;i<15;i++)lines.Add(name);
                }
            }
            lines.AddRange(intents.Grammar());
            return JsonSerializer.Serialize(lines,new JsonSerializerOptions{Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping});
        }
        public Command Match(string text){
            if(string.IsNullOrWhiteSpace(text)||Cancel(text))return default;
            // Permit one repeated leading verb, never discard a prefix,
            // negation, a destination, or another complete command.
            var parts=text.Split(' ');
            if(parts.Length>=3&&parts[0]==parts[1]&&parts[0] is "открой" or "нажми" or "наведи")
                text=text[(parts[0].Length+1)..];
            string destination=intents.Match(text);
            foreach(string verb in Hover.Concat(Click)){
                if(!text.StartsWith(verb+" ",StringComparison.Ordinal))continue;
                bool click=!verb.StartsWith("наведи",StringComparison.Ordinal);
                string rest=text[(verb.Length+1)..];
                string name=names.Contains(rest)?rest:null;
                foreach(string control in Controls){
                    if(!rest.StartsWith(control+" ",StringComparison.Ordinal))continue;
                    var shorter=rest[(control.Length+1)..];
                    if(!names.Contains(shorter))continue;
                    if(name!=null)return default;
                    name=shorter;
                }
                if(name=="все"&&rest==name&&names.Contains("все функции"))return default;
                if(name!=null)return new(name,click,false);
                return !click||destination==null?default:new(destination,true,false);
            }
            if(destination!=null)return new(destination,true,false);
            if(bare&&text=="на главную"&&names.Contains("главную"))return new("главную",true,true);
            if(!bare||!names.Contains(text)||text.Length<5||text is "назад" or "закрыть" or "далее" or "наведи"
                ||Click.Contains(text)||Hover.Contains(text)||Guards.Contains(text))return default;
            return new(text,true,true);
        }
    }

    const int Rate=16000, EndSamples=Rate*360/1000, MaxSamples=Rate*6;
    readonly RussianModel model;
    readonly Commands commands;
    readonly string grammar;
    readonly int pause;
    Decoder decoder;
    byte[] previous;
    int length,leading,quiet,inhibit;
    // Per-command acoustic evidence in 10 ms bins. No microphone audio is saved.
    readonly List<double> energy=new(700);
    readonly double[] room=new double[20];
    int roomCount,roomIndex;
    double threshold=62,peak;
    bool notified;
    readonly List<byte[]> calibration=new(5);
    public Action<string> Feedback {get;set;}
    void Observe(double rms){
        room[roomIndex]=rms;
        roomIndex=(roomIndex+1)%room.Length;
        roomCount=Math.Min(room.Length,roomCount+1);
        if(roomCount<5)return;
        Span<double> values=stackalloc double[room.Length];
        room.AsSpan(0,roomCount).CopyTo(values);
        var levels=values[..roomCount];levels.Sort();
        double floor=levels[(roomCount-1)/4],middle=levels[roomCount/2],top=levels[roomCount-2];
        // Use the quiet interval, not a sustained vowel, to learn the room.
        // A loud intermittent fan can vary too much for the old min/max gate.
        double value=Math.Clamp(Math.Max(floor*1.75,Math.Min(top*1.28,middle*2.6)),45,2400);
        if(length==0||blocked)threshold=value;
        else if(peak<Math.Max(540,1.65*middle)||peak<Math.Max(1000,threshold*1.6)&&top<1.9*middle)
            threshold=Math.Max(threshold,value);
    }
    void Measure(byte[] data){
        var samples=MemoryMarshal.Cast<byte,short>(data.AsSpan());
        for(int i=0;i<samples.Length;i+=160){
            var bin=samples.Slice(i,Math.Min(160,samples.Length-i));
            double total=0;
            foreach(double a in bin)total+=a*a;
            energy.Add(Math.Sqrt(total/bin.Length));
        }
    }
    bool blocked;
    internal bool IsDeciding=>length!=0&&!blocked;
    public string Phrase {get;private set;}="";
    public ButtonListener(RussianModel model,string[] names,bool bare=false){
        this.model=model;
        commands=new(names.Where(n=>!string.IsNullOrWhiteSpace(n)&&(n.StartsWith(IntentRu.Marker,StringComparison.Ordinal)||n.Split(' ').All(model.Contains))),bare);
        grammar=commands.Grammar();
        pause=bare?Rate*480/1000:EndSamples;
        Open();
    }
    void Open(){
        decoder=new Decoder(model,grammar);
        vosk_recognizer_set_words(decoder,1);
    }
    static bool Reliable(JsonElement result,Command cmd,double onset,double end,List<double> levels=null,double gate=0){
        bool QuietGap(double from,double to){
            if(levels==null||cmd.Bare||to-from>.315)return false;
            int a=Math.Max(0,(int)Math.Ceiling((from+.022)*100)),b=Math.Min(levels.Count,(int)Math.Floor((to-.022)*100));
            if(b-a<2)return false;
            int first=a,last=b;
            while(first<last&&first-a<3&&levels[first]>Math.Max(85,gate*1.1))first++;
            while(last>first&&b-last<3&&levels[last-1]>Math.Max(85,gate*1.1))last--;
            if(last-first<2)return false;
            for(int j=first;j<last;j++)if(levels[j]>Math.Max(85,gate*1.1))return false;
            return true;
        }
        if(cmd.Name==null||!result.TryGetProperty("result",out var words)||words.GetArrayLength()==0)return false;
        double first=words[0].GetProperty("start").GetDouble();
        double last=words[words.GetArrayLength()-1].GetProperty("end").GetDouble();
        double minFirst=cmd.Bare ? .82 : words[0].GetProperty("word").GetString()=="открой" ? .56 : .64;
        if(words[0].GetProperty("conf").GetDouble()<minFirst)return false;
        if(first-onset>.07||end-last>.105||last-first<(cmd.Bare ? .27 : .32))return false;
        double previous=first;
        foreach(var word in words.EnumerateArray()){
            if(word.GetProperty("conf").GetDouble()<(cmd.Bare ? .82 : .52)
                ||word.GetProperty("start").GetDouble()-previous>.075&&!QuietGap(previous,word.GetProperty("start").GetDouble()))return false;
            previous=word.GetProperty("end").GetDouble();
        }
        return true;
    }
    // One worker owns both Feed and Dispose. Input is filtered mono PCM in
    // 40 ms packets, the same buffers that continue to the script decoder.
    public void Feed(byte[] pcm,Action<string,bool> recognized){
        if(pcm.Length<2)return;
        static double Rms(byte[] buffer){
            var data=MemoryMarshal.Cast<byte,short>(buffer.AsSpan());
            double sum=0;
            foreach(double sample in data)sum+=sample*sample;
            return Math.Sqrt(sum/data.Length);
        }
        double rms=Rms(pcm);
        Observe(rms);
        // Calibrate on the first 200 ms. Replay the original packets even
        // when the speaker started immediately, so a prefix is never cut.
        if(!calibrated){
            calibration.Add(pcm);
            if(roomCount<5)return;
            calibrated=true;
            if(room.Max()>Math.Max(700,threshold*2.5))threshold=62;
            else if(room.Max()<=1000)threshold=Math.Max(threshold,room.Max()*1.15);
            foreach(var b in calibration)Process(b,Rms(b),recognized);
            calibration.Clear();
            return;
        }
        Process(pcm,rms,recognized);
    }
    bool calibrated;
    void Process(byte[] pcm,double rms,Action<string,bool> recognized){
        var samples=MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
        bool voice=rms>threshold;
        if(length==0){
            if(!voice){
                inhibit=Math.Max(0,inhibit-samples.Length);
                previous=pcm;
                return;
            }
            blocked=inhibit>0;
            energy.Clear();peak=0;notified=false;
            leading=previous?.Length/2??0;
            if(!blocked){
                if(decoder==null)Open();
                if(previous!=null){Measure(previous);decoder.AcceptWaveform(previous,previous.Length);}
            }
            previous=null;
        }
        length+=samples.Length;
        peak=Math.Max(peak,rms);
        quiet=voice?0:quiet+samples.Length;
        if(length-quiet>MaxSamples)blocked=true;
        // Do not split on Vosk's internal endpoint. Wait for the acoustic
        // boundary so "нажми песни ... стоп" cannot become two commands.
        if(!blocked){Measure(pcm);decoder.AcceptWaveform(pcm,pcm.Length);}
        if(length>Rate*3&&!notified){
            notified=true;
            Feedback?.Invoke("Не слышу паузу. Сделай короткую паузу и проверь шум у микрофона.");
        }
        if(quiet<pause)return;

        string text="";
        Command confirmed=default;
        if(!blocked){
            using var doc=JsonDocument.Parse(decoder.FinalResult());
            var result=doc.RootElement;
            text=result.GetProperty("text").GetString()??"";
            var cmd=commands.Match(text);
            if(Reliable(result,cmd,(double)leading/Rate,(double)(leading+length-quiet)/Rate,energy,threshold))confirmed=cmd;
            else if(length-quiet>=Rate/6){
                string heard=text.Replace("[unk]","…").Trim();
                if(heard.Length>90)heard=heard[..90]+"…";
                string why=string.IsNullOrEmpty(heard)?"Речь не разобрана. Проверь выбранный микрофон.":
                    Cancel(text)&&!text.Contains("[unk]")?"Команда отменена.":
                    cmd.Name!=null?"Не уверен в команде. Скажи её отдельно.":
                    "Нет точной команды. Скажи «Открой» или «Наведи на» и название из списка.";
                Feedback?.Invoke(heard==""?why:"Слышу «"+heard+"». "+why);
            }
        }
        // A fresh recognizer resets timestamps and acoustic history. Only
        // build it if a new utterance actually starts on this same screen.
        decoder?.Dispose();
        decoder=null;
        inhibit=Cancel(text)?Rate/2:0;
        length=quiet=leading=0;peak=0;
        previous=pcm;
        if(confirmed.Name==null)return;
        Phrase=text;
        recognized(confirmed.Name,confirmed.Click);
    }
    public void Dispose()=>decoder?.Dispose();

    public static void Check(Action<bool,string> check){
        var commands=new Commands(["песни","все функции","убрать вокал","фотоконкурс","мои релизы"],false);
        check(commands.Match("открой песни")==new Command("песни",true,false)
            &&commands.Match("перейди на песни")==new Command("песни",true,false)
            &&commands.Match("нажми все функции").Click
            &&commands.Match("нажми на кнопку убрать вокал").Name=="убрать вокал"
            &&commands.Match("открываю фотоконкурс").Name=="фотоконкурс","complete voice commands");
        check(commands.Match("наведи на песни")==new Command("песни",false,false)
            &&commands.Match("наведи курсор на мои релизы")==new Command("мои релизы",false,false),"hover never clicks");
        foreach(var phrase in new[]{"","песни","перейди не на песни","перейди на песни стоп","не перейди на песни","я нажми песни","не открой песни","открой не песни","стоп нажми песни",
            "нажми песни стоп","нажми песни и","нажми все","открой песни [unk]","открой песни открой песни"})
            check(commands.Match(phrase)==default,"reject incomplete or unsafe command: "+phrase);
        var bare=new Commands(["главную","песни","песни эй ай","все","все функции","все функции раздела","медиа","медиа раздел","стоп","нет","кнопку песни"],true);
        check(bare.Match("на главную")==new Command("главную",true,true)&&bare.Match("песни").Bare&&bare.Match("все функции").Bare&&bare.Match("все")==default
            &&bare.Match("нажми все")==default&&bare.Match("медиа").Bare
            &&bare.Match("стоп")==default&&bare.Match("нажми кнопку песни")==default,"bare labels opt-in and ambiguity");
        using var sample=JsonDocument.Parse("""{"result":[{"word":"нажми","start":0.08,"end":0.49,"conf":1},{"word":"песни","start":0.51,"end":0.94,"conf":0.75}]}""");
        var root=sample.RootElement;
        var song=commands.Match("нажми песни");
        check(Reliable(root,song,.04,1)&&!Reliable(root,song,.04,1.26)&&!Reliable(root,bare.Match("песни"),.04,1),
            "require aligned word boundaries and confidence");
        using var delayed=JsonDocument.Parse("""{"result":[{"word":"нажми","start":0.04,"end":0.38,"conf":1},{"word":"песни","start":0.60,"end":0.97,"conf":1}]}""");
        var gap=Enumerable.Repeat(0d,120).ToList();
        check(Reliable(delayed.RootElement,song,.04,1,gap,60),"quiet pause in button command");
        gap[48]=900;
        check(!Reliable(delayed.RootElement,song,.04,1,gap,60),"reject unknown sound in button command");
    }
}
