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
        "я","ты","мы","он","тут","здесь","как","есть","а","и","вот","это","что","если","уже","сначала",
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
        static readonly JsonSerializerOptions GrammarJson=new(){Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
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
                foreach(var prefix in new[]{"не","нет","стоп","стой","я","сейчас","отмена","ты"})
                    lines.Add(prefix+" "+verb);
                lines.Add(verb+" не");
                lines.Add(verb+" стоп");
                foreach(var control in Controls)lines.Add(verb+" "+control);
                foreach(var name in names)lines.Add(verb+" "+name);
            }
            // Give a repeated verb or an audible filler its own path.
            // Do not weaken the guards on missing words, gaps or confidence.
            foreach(var verb in new[]{"открой","нажми","наведи"}){
                for(int i=0;i<45;i++){
                    lines.Add(verb+" э");
                    lines.Add(verb+" эм");
                    lines.Add(verb+" "+verb);
                }
            }
            // Give rejected narration and singular names real alternatives to
            // a command without lowering confidence thresholds.
            for(int i=0;i<4;i++){
                foreach(var prefix in new[]{"кто","что","я","ты","он","ну","а","и","ой"}){
                    lines.Add(prefix+" открываю");
                    lines.Add(prefix+" открой");
                }
                lines.Add("кто открывает");
                lines.Add("давай открою");
                lines.Add("открывает песни");
                lines.Add("открою песни");
            }
            // Vosk learns bigram weights from example counts. A repeated
            // «открой» competes against every visible destination plus the
            // nearly homophonic «свой». Penalize «песню» as a command by
            // preserving its own distinct acoustic path.
            lines.AddRange(Enumerable.Repeat("открой песню",24));
            lines.AddRange(Enumerable.Repeat("открой открой",620));
            if(names.Contains("все функции"))
                lines.AddRange(Enumerable.Repeat("открываю все функции",180));
            if(names.Contains("песни"))
                for(int i=0;i<24;i++){
                    lines.Add("открой песни");
                    lines.Add("открываю песни");
                }
            // Model common menu links and negations explicitly so a quiet
            // "не" is less likely to be absorbed into the next word.
            foreach(var name in names){
                lines.Add("не "+name);
                if(name is "песни" or "все функции"){
                    // Keep guard phrases competitive with first-person commands.
                    for(int i=0;i<22;i++){
                        // Two samples per competing narration prefix balance the bigram weights.
                        lines.Add("открываю "+name);
                        lines.Add("открываю "+name);
                        lines.Add("я открываю");
                        lines.Add("не открываю");
                        lines.Add("ты открой");
                        lines.Add("я открою");
                        lines.Add("э "+name);
                        lines.Add("эм "+name);
                    }
                }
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
            return JsonSerializer.Serialize(lines,GrammarJson);
        }
        public Command Match(string text){
            if(string.IsNullOrWhiteSpace(text)||Cancel(text))return default;
            // Permit one repeated leading verb, never discard a prefix,
            // negation, a destination, or another complete command.
            var parts=text.Split(' ');
            if(parts.Length>=3&&parts[0]==parts[1]&&parts[0] is "открой" or "нажми" or "наведи")
                text=text[(parts[0].Length+1)..];
            if(parts.Length>=3&&parts[0] is "открой" or "нажми" or "наведи"&&parts[1] is "э" or "эм")
                text=parts[0]+" "+string.Join(" ",parts[2..]);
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
    readonly List<double> crossings=new(700);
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
        if(attack.Count>0)return;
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
            int changes=0;
            for(int j=1;j<bin.Length;j++)if((bin[j]<0)!=(bin[j-1]<0))changes++;
            crossings.Add((double)changes/bin.Length);
        }
    }
    bool blocked;
    internal bool IsDeciding=>attack.Count!=0||length!=0&&!blocked;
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
    // A reduced initial «а», «и» or «я» may merge with an opening verb
    // and disappear from the transcript. Reject a separate loud burst
    // followed by a long energy valley within that same decoded word.
    static bool DetachedPrefix(List<double> levels,double onset,double duration,bool imperative=false){
        int start=Math.Max(0,(int)Math.Round(onset*100));
        if(levels==null||duration<.30||levels.Count<start+25)return false;
        double peak=levels.Max(),early=0;
        int at=start;
        for(int i=start;i<start+8;i++){
            if(levels[i]<=early)continue;
            early=levels[i];at=i;
        }
        if(early<peak*.37||early<120)return false;
        int gap=0;
        for(int i=at+1;i<start+25;i++){
            if(levels[i]>early*.26)gap=0;
            else if(++gap>=8){
                // In «от-крой» the consonant cluster can be almost silent.
                // Only a sustained stressed vowel inside the same verb can
                // explain that gap. Never borrow sound from the destination.
                // The stressed syllable must also exceed the initial
                // burst. An equally loud leading «а» can be a separate word.
                if(!imperative)return true;
                double prefix=early;
                for(int j=at+1;j<=i-gap;j++)prefix=Math.Max(prefix,levels[j]);
                int end=Math.Min(levels.Count,start+(int)Math.Floor(duration*100+1e-6));
                int sustained=0;double stressed=0;
                for(int j=i+1;j<end;j++){
                    if(levels[j]<prefix*.37){sustained=0;stressed=0;continue;}
                    stressed=Math.Max(stressed,levels[j]);
                    if(++sustained>=14&&stressed>=prefix*1.2)return false;
                }
                return true;
            }
        }
        return false;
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
        // A delayed first-person verb or "открой" can hide a lost leading
        // pronoun. Reject it even inside the normal 45 ms tolerance.
        string verb=words[0].GetProperty("word").GetString();
        bool sensitiveStart=verb is "открываю" or "нажимаю" or "открой";
        double duration=words[0].GetProperty("end").GetDouble()-onset;
        if(verb is "открываю" or "открой" && DetachedPrefix(levels,onset,duration,verb=="открой"))return false;
        if(sensitiveStart&&first>=onset&&onset>0)return false;
        // The lower cutoff helps short, clipped imperatives. A longer
        // first word may also contain a swallowed pronoun or interjection.
        double minFirst=cmd.Bare ? .82 : verb=="открой"&&duration<.42 ? .56 : .64;
        // A noisy "стой, открой" can decode as "открой, открой".
        // A restart is safe only when both copies are high-confidence.
        if(words.GetArrayLength()>=3&&verb=="открой"&&
           words[1].GetProperty("word").GetString()=="открой"){
            minFirst=.95;
            if(words[1].GetProperty("conf").GetDouble()<minFirst)return false;
        }
        if(words[0].GetProperty("conf").GetDouble()<minFirst)return false;
        // A leading syllable such as “я” or “не” may be missing from the transcript.
        if(first-onset>.045||end-last>.105||last-first<(cmd.Bare ? .27 : .32))return false;
        // In a short direct click, one weak noun can redirect the whole
        // command even when the verb is certain. A point has no side effect.
        if(cmd.Click&&words.GetArrayLength()==2&&words[1].GetProperty("conf").GetDouble()<.74)return false;
        double previous=first;
        foreach(var word in words.EnumerateArray()){
            if(word.GetProperty("conf").GetDouble()<(cmd.Bare ? .82 : .52)
                ||word.GetProperty("start").GetDouble()-previous>.075&&!QuietGap(previous,word.GetProperty("start").GetDouble()))return false;
            previous=word.GetProperty("end").GetDouble();
        }
        return true;
    }
    // Confirm a separated, short broadband noise burst. A voiced syllable
    // or an unknown token must still veto the whole utterance.
    double VerifiedEnd(JsonElement result,Command cmd,double end){
        if(cmd.Bare||cmd.Name==null||!result.TryGetProperty("result",out var words)||words.GetArrayLength()==0)return end;
        var last=words[words.GetArrayLength()-1];
        double finish=last.GetProperty("end").GetDouble();
        if(end-finish is <=.105 or >.46||words.EnumerateArray().Any(w=>w.GetProperty("conf").GetDouble()<.94))return end;
        int a=(int)Math.Ceiling((finish+.09)*100), b=energy.Count-1;
        // A reflected vowel decays for several frames. Only consider this
        // path when the preceding audio confirmed a strong, unique echo.
        if(lag>0&&end-finish<=.225){
            int start=(int)Math.Ceiling(finish*100);
            if(start+8<=energy.Count){
                double top=0,prior=peak;
                bool fades=true;
                for(int j=start;j<Math.Min(energy.Count,(int)Math.Ceiling(end*100));j++){
                    var value=energy[j];
                    if(value>.13*peak||value>prior*1.35+threshold||crossings[j]>.23)fades=false;
                    prior=value;top=Math.Max(value,top);
                }
                if(fades&&prior<top*.55)return finish;
            }
        }
        double floor=Math.Max(75,threshold);
        while(b>a&&energy[b]<=floor)b--;
        if(a+3>=b)return end;
        if(energy[a]>floor||energy[a+1]>floor){
            int start=(int)Math.Ceiling(finish*100);
            int first=a;
            while(first>start+1&&energy[first-1]>floor)first--;
            if(first<=start+1||energy[first-2]>floor||energy[first-1]>floor)return end;
            a=first;
        }
        while(a<b&&energy[a]<=floor)a++;
        if(b-a is <8 or >25)return end;
        // Only the first and last bins may straddle a burst edge.
        for(int i=a;i<=b;i++){
            if(energy[i]>.12*peak||energy[i]<=floor)return end;
            if(i>a&&i<b&&(crossings[i] is <.36 or >.64))return end;
        }
        return finish;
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
    // Estimate a single strong room reflection from differentiated speech.
    // Reject ambiguous lags, repetitive tones and weak correlations.
    const int First=Rate/40,Last=Rate/10;
    readonly List<byte[]> attack=new();
    readonly short[] delay=new short[Last+1];
    int lag,index;double echo;
    void EstimateEcho(){
        lag=index=0;echo=0;
        var data=attack.SelectMany(b=>MemoryMarshal.Cast<byte,short>(b.AsSpan()).ToArray()).ToArray();
        if(data.Length<=Last+1)return;
        var f=new float[data.Length-1];double total=0;
        for(int i=0;i<f.Length;i++){f[i]=data[i+1]-data[i];total+=f[i]*f[i];}
        double a=total,b=total,best=0,runner=0;
        for(int k=1;k<=Last;k++){
            a-=f[^k]*f[^k];b-=f[k-1]*f[k-1];
            if(k<First||Math.Min(a,b)<1e6)continue;
            var dot=0d;
            for(int j=0;j<f.Length-k;j++)dot+=f[j]*f[j+k];
            double similarity=dot/Math.Sqrt(a*b);
            if(similarity>best){runner=best;best=similarity;lag=k;echo=dot/a;}
            else runner=Math.Max(runner,similarity);
        }
        if(best<=.40||runner>.87*best||echo is <.36 or >.8)lag=0;
        Array.Clear(delay);
    }
    void Process(byte[] pcm,double rms,Action<string,bool> recognized){
        if(attack.Count>0||(length==0&&rms>threshold)){
            attack.Add(pcm);
            if(attack.Count<10)return;
            EstimateEcho();
            foreach(var part in attack)Correct(part,recognized);
            attack.Clear();
            return;
        }
        Correct(pcm,recognized);
    }
    void Correct(byte[] pcm,Action<string,bool> recognized){
        if(lag>0){
            pcm=pcm.ToArray();
            var samples=MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
            for(int i=0;i<samples.Length;i++){
                short raw=samples[i];
                samples[i]=(short)Math.Clamp(raw-echo*delay[index],short.MinValue,short.MaxValue);
                delay[index]=raw;
                index=(index+1)%lag;
            }
        }
        var data=MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
        double sum=0;
        foreach(double n in data)sum+=n*n;
        ProcessClean(pcm,Math.Sqrt(sum/data.Length),recognized);
    }
    void ProcessClean(byte[] pcm,double rms,Action<string,bool> recognized){
        var samples=MemoryMarshal.Cast<byte,short>(pcm.AsSpan());
        bool voice=rms>threshold;
        if(length==0){
            if(!voice){
                inhibit=Math.Max(0,inhibit-samples.Length);
                previous=pcm;
                return;
            }
            blocked=inhibit>0;
            energy.Clear();crossings.Clear();peak=0;notified=false;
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
            double end=VerifiedEnd(result,cmd,(double)(leading+length-quiet)/Rate);
            if(Reliable(result,cmd,(double)leading/Rate,end,energy,threshold))confirmed=cmd;
            else if(length-quiet>=Rate/6){
                string heard=text.Replace("[unk]","…").Trim();
                if(heard.Length>90)heard=heard[..90]+"…";
                string why=string.IsNullOrEmpty(heard)?"Речь не разобрана. Проверь выбранный микрофон.":
                    Cancel(text)&&!text.Contains("[unk]")?"Команда отменена.":
                    cmd.Name!=null&&result.TryGetProperty("result",out var ts)&&ts.GetArrayLength()>0&&end-ts[ts.GetArrayLength()-1].GetProperty("end").GetDouble()>.105?
                        "После команды слышен звук. Убери эхо и дождись тишины.":
                    cmd.Name!=null?"Не уверен в словах или паузе внутри команды. Скажи её отдельно.":
                    "Нет точной команды. Скажи «Открой» или «Наведи на» и название из списка.";
                Feedback?.Invoke(heard==""?why:"Слышу «"+heard+"». "+why);
            }
        }
        // A fresh recognizer resets timestamps and acoustic history. Only
        // build it if a new utterance actually starts on this same screen.
        decoder?.Dispose();
        decoder=null;
        inhibit=Cancel(text)?Rate/2:0;
        length=quiet=leading=0;peak=0;lag=0;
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
        check(commands.Match("открой эм песни").Click&&commands.Match("наведи э на песни")==new Command("песни",false,false)&&
              commands.Match("открой эм не песни")==default&&commands.Match("открой э песни стоп")==default,"bounded hesitation keeps cancellation");
        var bare=new Commands(["главную","песни","песни эй ай","все","все функции","все функции раздела","медиа","медиа раздел","стоп","нет","кнопку песни"],true);
        check(bare.Match("на главную")==new Command("главную",true,true)&&bare.Match("песни").Bare&&bare.Match("все функции").Bare&&bare.Match("все")==default
            &&bare.Match("нажми все")==default&&bare.Match("медиа").Bare
            &&bare.Match("стоп")==default&&bare.Match("нажми кнопку песни")==default,"bare labels opt-in and ambiguity");
        using var sample=JsonDocument.Parse("""{"result":[{"word":"нажми","start":0.08,"end":0.49,"conf":1},{"word":"песни","start":0.51,"end":0.94,"conf":0.75}]}""");
        var root=sample.RootElement;
        var song=commands.Match("нажми песни");
        check(Reliable(root,song,.04,1)&&!Reliable(root,song,.04,1.26)&&!Reliable(root,bare.Match("песни"),.04,1),
            "require aligned word boundaries and confidence");
        using var joined=JsonDocument.Parse("""{"result":[{"word":"открой","start":0.00,"end":0.51,"conf":0.58},{"word":"песни","start":0.51,"end":0.94,"conf":0.98}]}""");
        using var quick=JsonDocument.Parse("""{"result":[{"word":"открой","start":0.00,"end":0.30,"conf":0.58},{"word":"песни","start":0.30,"end":0.75,"conf":0.98}]}""");
        var open=commands.Match("открой песни");
        check(!Reliable(joined.RootElement,open,.04,1)&&Reliable(quick.RootElement,open,.04,.80)&&
              commands.Match("ой открой песни")==default&&commands.Grammar().Contains("ой открой",StringComparison.Ordinal),
              "preserve a clipped imperative without accepting a merged introduction");
        using var uncertain=JsonDocument.Parse("""{"result":[{"word":"нажми","start":0.03,"end":0.49,"conf":1},{"word":"фотоконкурс","start":0.51,"end":1.26,"conf":0.67}]}""");
        check(!Reliable(uncertain.RootElement,commands.Match("нажми фотоконкурс"),.04,1.28),
            "a short click requires an unambiguous destination as well as a clear verb");
        using var stray=JsonDocument.Parse("""{"result":[{"word":"открываю","start":0.10,"end":0.60,"conf":1},{"word":"песни","start":0.63,"end":1.2,"conf":1}]}""");
        check(!Reliable(stray.RootElement,commands.Match("открываю песни"),.04,1.21)&&
            commands.Match("я открываю песни")==default&&commands.Match("ты открой песни")==default,
            "a dropped leading syllable must not turn narration into a click");
        using var clipped=JsonDocument.Parse("""{"result":[{"word":"открой","start":0.06,"end":0.43,"conf":0.99},{"word":"песни","start":0.43,"end":0.95,"conf":1}]}""");
        check(!Reliable(clipped.RootElement,commands.Match("открой песни"),.04,1),
            "reject a delayed «открой» even at high confidence");
        using var restart=JsonDocument.Parse("""{"result":[{"word":"открой","start":0,"end":0.27,"conf":0.7},{"word":"открой","start":0.27,"end":0.60,"conf":1},{"word":"песни","start":0.60,"end":1.05,"conf":1}]}""");
        check(!Reliable(restart.RootElement,commands.Match("открой открой песни"),.04,1.06),
            "low-confidence repeated verb cannot override a possible stop");
        var burst=Enumerable.Repeat(300d,100).ToList();
        for(int i=5;i<11;i++)burst[i]=2600;
        burst[31]=4500;
        check(DetachedPrefix(burst,.04,.59)&&!DetachedPrefix(burst,.04,.27),
            "separate leading syllable inside prolonged verb");
        for(int i=25;i<41;i++)burst[i]=3200;
        check(!DetachedPrefix(burst,.04,.43,true)&&DetachedPrefix(burst,.04,.34,true)&&
            DetachedPrefix(burst,.04,.43),"distinguish a stressed verb ending from a separate prefix or the next word");
        for(int i=25;i<41;i++)burst[i]=2500;
        check(DetachedPrefix(burst,.04,.43,true),"a leading syllable louder than the verb still vetoes the command");
        for(int i=11;i<25;i++)burst[i]=1200;
        check(!DetachedPrefix(burst,.04,.59),"continuous onset is not a separate syllable");
        var nav=new Commands(["песни","все функции",IntentRu.Marker+"@ПЕСНИ",IntentRu.Marker+"@ВСЕ_ФУНКЦИИ"],false);
        foreach(var phrase in new[]{"кто открывает песни","он открывает песни","давай открою песни","что открываю все функции",
            "открой я песни","открой не открой песни","открой открой песни стоп","открой песню","я открой песни"})
            check(nav.Match(phrase)==default,"keep narration, self-cancellation and incomplete labels out of navigation: "+phrase);
        check(nav.Match("открой открой песни")==new Command("песни",true,false)
            &&nav.Match("открываю все функции")==new Command("все функции",true,false),"complete restarts and tool names");
        using var delayed=JsonDocument.Parse("""{"result":[{"word":"нажми","start":0.04,"end":0.38,"conf":1},{"word":"песни","start":0.60,"end":0.97,"conf":1}]}""");
        var gap=Enumerable.Repeat(0d,120).ToList();
        check(Reliable(delayed.RootElement,song,.04,1,gap,60),"quiet pause in button command");
        gap[48]=900;
        check(!Reliable(delayed.RootElement,song,.04,1,gap,60),"reject unknown sound in button command");
    }
}
