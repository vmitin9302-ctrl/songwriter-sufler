using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Studio;
sealed partial class AppWindow {
    NeuralReader neural;
    int revision;
    bool blocked;
    CancellationTokenSource preview;
    IDisposable handoff;
    long vetoUntil;
    long startedTake;
    int previousCue=-1;
    DateTime lastEnd;
    readonly Dictionary<string,int> candidates=new();
    readonly List<string> retakes=new();
    int commandBoundary=>ScriptPlan&&limit>first&&cues[limit-1].Action!=""?(ends.Length>1?ends[^2]:0):tokens.Length;
    string ArmedTag=>ScriptPlan&&limit>first?cues[limit-1].Action:"";
    void CancelPreview(){
        var previous=preview;preview=null;previous?.Cancel();previous?.Dispose();
    }
    static string SelectedTrack(ShowPlan live,string tag)=>TakeTools.Instrument(tag)?live.Instrument:live.Track;
    void Predict(){
        CancelPreview();
        var live=plan;
        string action=ArmedTag;
        if(smoke||action=="")return;
        preview=new CancellationTokenSource(TimeSpan.FromSeconds(2));
        _=ChromeDemo.PreviewAsync(action,SelectedTrack(live,action),live.Window,preview.Token);
    }
    void ReleaseCarry(){
        var lease=handoff;handoff=null;lease?.Dispose();
    }
    IDisposable PauseForChrome(bool resume){
        var lease=resume?voice?.Hold():null;
        Stop();
        handoff=lease;
        return lease;
    }
    // The session can change while the pointer is travelling. Never dispose
    // the next session's capture from the continuation of the previous one.
    void DiscardCarry(IDisposable lease){
        if(lease!=null&&ReferenceEquals(lease,handoff))ReleaseCarry();
    }
    void ResumeReading(IDisposable lease){
        if(lease!=null&&!ReferenceEquals(lease,handoff))return;
        int at=Math.Clamp(pending-basis,0,Math.Max(0,words.Count-1));
        BeginWindow(at);
        if(tokens.Length>0)StartMic(tokens,lease:lease);else DiscardCarry(lease);
    }
    void PlaybackChange(Voice source,bool active){
        if(source!=voice)return;
        blocked=active;revision++;
        if(active){
            aligner.Reset();
            if(confirmed>=commandBoundary&&ArmedTag!="")confirmed=commandBoundary;
            RestoreConfirmed();meter.Value=0;
            status.Text=stageStatus.Text="Звучит аудио   ·   жду тишины";
            feedback.Text="Чтение и команды на паузе, пока слышен системный звук.";
        }else{
            status.Text=stageStatus.Text="Слушаю";feedback.Text="Продолжай с выделенного слова.";ShowHandoff();
        }
    }
    void CatchText(Voice source,string raw,bool final){
        if(!final||source!=voice||blocked||project==null||screenFrom>=0||string.IsNullOrWhiteSpace(raw))return;
        // Ignore retakes and never arm a new action from buffered syllables.
        if(TakeTools.Retake(raw)||TakeTools.Veto(raw))return;
        int safe=commandBoundary;
        if(confirmed>=safe){feedback.Text="Переход завершён. Скажи следующую команду отдельно.";return;}
        var progress=new MatchRu.SpeechAligner().Align(tokens[..safe],confirmed,raw,true,false);
        if(progress>confirmed)CommitText(Math.Min(progress,safe));
    }
    void CommitText(int end){
        if(end<=confirmed||end>commandBoundary||project==null||voice==null)return;
        aligner.Reset();revision++;
        confirmed=end;RestoreConfirmed();ReleaseScreenHint();retries=0;
        if(end<tokens.Length)return;
        if(limit<cues.Count){
            int next=limit;
            AdvanceLive(next);
        }else{
            Stop();pending=stable=confirmed=end;PaintWords(true);Disarm();PaintPlan();
            complete=true;go.Content="Ещё раз";status.Text=stageStatus.Text="Сценарий прочитан";
        }
    }
    void ProcessSpeech(Voice source,string raw,bool final,byte[] audio){
        if(source!=voice||!ready||blocked||project==null)return;
        if(!string.IsNullOrWhiteSpace(raw))revision++;
        int pos=confirmed;
        int index=Array.BinarySearch(ends,confirmed);
        int at=first+Math.Min(ends.Length-1,index<0?~index:index+1);
        if(final&&TakeTools.Retake(raw)&&!TakeTools.Retake(cues[line].Text)){
            RepeatCue();return;
        }
        // A single final result may contain narration, an abort, and a whole
        // tagged line. Remember the abort even if it precedes the boundary.
        bool veto=final&&ArmedTag!=""&&TakeTools.CancelScript(tokens,confirmed,raw);
        if(veto)vetoUntil=Environment.TickCount64+2000;
        if(ArmedTag!=""&&Environment.TickCount64<vetoUntil){
            // A later hypothesis can finish the narration and begin a command
            // in the same packet. Never save its first words or compound carry.
            if(!final)return;
            int boundary=commandBoundary;
            if(confirmed<boundary)
                confirmed=Math.Min(boundary,aligner.Align(tokens,confirmed,raw,true,true,boundary));
            else confirmed=boundary;
            aligner.Reset();RestoreConfirmed();
            feedback.Text="Переход отменён. Подожди две секунды и начни реплику с начала.";return;
        }
        // Tagged narration requires the line itself. Conversational intents
        // belong to ButtonListener in the explicitly selected free mode.
        Hear(raw,final);
        if(!final||source!=voice||at<first||at>=limit)return;
        ReleaseScreenHint();
        if(line>at){previousCue=line-1;lastEnd=DateTime.UtcNow;return;}
        if(line!=at||TakeTools.Veto(raw))return;
        string expected=cues[at].Text;
        if(pos==basis&&cues[at].Action==""){
            var suggestion=TakeTools.Suggest(expected,raw??"");
            if(suggestion!=""&&candidates.Count<100)candidates[suggestion]=candidates.GetValueOrDefault(suggestion)+1;
        }
        if(db.Neural&&neural!=null&&audio!=null&&line==at&&confirmed<commandBoundary&&
           cues[line].Action==""&&pending==confirmed&&ends[line-first]>confirmed){
            VerifyReading(source,revision,at,pos,audio);
        }
    }
    async void VerifyReading(Voice source,int stamp,int at,int start,byte[] pcm){
        int end=ends[at-first],ticket=session;
        if(end>commandBoundary||start>=end||end-start<3)return;
        string rest=string.Join(' ',tokens[start..end]);
        var result=await neural.Verify(pcm,rest);
        if(source!=voice||ticket!=session||stamp!=revision||project==null||blocked||line!=at||!ready)return;
        if(neural?.Failed==true){feedback.Text="Дополнительная проверка недоступна. Основное распознавание работает.";return;}
        if(string.IsNullOrWhiteSpace(result?.words)||TakeTools.Veto(result.words)||TakeTools.Retake(result.words))return;
        int aligned=new MatchRu.SpeechAligner().Align(tokens[..end],start,result.words,true,false);
        if(TakeTools.CanAlign(result.words,rest,result.score))aligned=end;
        if(aligned<=confirmed||aligned>end||aligned<=start+1)return;
        CommitText(aligned);
    }
    void LogRetake(int target){
        var elapsed=TimeSpan.FromMilliseconds(Math.Max(0,Environment.TickCount64-startedTake));
        var mark=$"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}   ·   реплика {target+1}   ·   {cues[target].Section}";
        retakes.Add(mark);
        if(retakes.Count>100)retakes.RemoveAt(0);
        if(smoke)return;
        try{
            var folder=Path.Combine(Library.Folder,"Дубли");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder,project.Id.ToString("N",System.Globalization.CultureInfo.InvariantCulture)+".txt"),DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)+"   ·   "+mark+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    async void RepeatCue(){
        if(project==null||voice==null||move!=null||blocked)return;
        if(pending!=confirmed)RestoreConfirmed();
        int target=line;
        if(confirmed==basis&&previousCue==line-1&&previousCue>=0&&!cues[previousCue].Screen&&
           (DateTime.UtcNow-lastEnd).TotalSeconds<12)target=previousCue;
        var live=plan;
        string tag=ScriptPlan?cues[target].Action:"";
        LogRetake(target);
        Jump(target);
        previousCue=-1;
        if(tag!=""){
            int ticket=session;
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(14));
            using var guard=PresenterControl.Watch(cts);
            move=cts;PaintPlan();
            status.Text=stageStatus.Text="Повтор   ·   проверяю экран";
            bool ok=false;
            try{
                if(MiniSkydive.Displays().Contains(live.Display))
                    ok=await ChromeDemo.ReadyForRetake(tag,SelectedTrack(live,tag),live.Window,cts.Token);
            }catch(Exception){ok=false;}
            finally{if(move==cts)move=null;}
            if(plan!=live||ticket!=session)return;
            PaintPlan();
            if(!ok&&!PresenterControl.Ready){ToggleMic();ShowHandoff();return;}
            if(!ok){
                status.Text=stageStatus.Text="Повтор   ·   проверь экран и нажми пробел";
                feedback.Text="Верни нужный экран вручную. Последнее действие не повторялось.";
                return;
            }
        }
        ToggleMic();
    }
    void BeginTake(){
        previousCue=-1;startedTake=Environment.TickCount64;retakes.Clear();
    }
    void WarmReader(){
        if(smoke||!db.Neural||!NeuralReader.Installed||neural!=null)return;
        neural=new NeuralReader();
        _=neural.Verify(null,"");
    }
    void EndReader(){neural?.Dispose();neural=null;}
    void OfferCorrections(StackPanel holder,TextBox dict){
        foreach(var suggestion in candidates.Where(e=>e.Value>=2).OrderByDescending(e=>e.Value).Take(5)){
            if(dict.Text.Contains(suggestion.Key))continue;
            var p=suggestion.Key.Split(" = ");
            var use=new CheckBox{Content="Слышал «"+p[1]+"» вместо «"+p[0]+"»   ·   "+suggestion.Value+" раза",Foreground=Paper,FontSize=14,Margin=new Thickness(6)};
            use.Checked+=(_,_)=>dict.Text=dict.Text.TrimEnd()+"\n"+suggestion.Key;
            use.Unchecked+=(_,_)=>dict.Text=string.Join("\n",dict.Text.Split('\n').Where(s=>s.Trim()!=suggestion.Key));
            holder.Children.Add(use);
        }
    }
}

sealed partial class AppWindow {
    void CheckSession(Action<bool,string> check){
        Read(new Project{Title="Репетиция",Script="В начале показываю главную страницу.\nДавайте перейдём в наши песни.\n@ПЕСНИ\nТеперь выбираю песню."});
        plan=new ShowPlan(new MiniSkydive.Display(1,"2",-1920,0,1920,1080,false),new ChromeDemo.Binding(1,0,0),"","");
        BeginWindow(0);voice=new Voice(-1,true);ready=true;
        ProcessSpeech(voice,"в начале стоп показываю главную страницу давайте перейдем в наши песни",true,null);
        check(confirmed<=commandBoundary&&move==null&&vetoUntil>0,"stopping in the lead-in vetoes the whole action");
        ProcessSpeech(voice,"давайте перейдем в наши песни",true,null);
        check(confirmed<=commandBoundary&&move==null,"no queued action behind a spoken stop");
        vetoUntil=0;
        Jump(0);BeginWindow(0);voice=new Voice(-1,true);ready=true;
        ProcessSpeech(voice,"в начале стоп",true,null);
        vetoUntil=Environment.TickCount64+60_000;
        ProcessSpeech(voice,"показываю главную страницу давайте",true,null);
        check(confirmed==commandBoundary&&pending==commandBoundary&&move==null,"cooldown never retains part of the next command");
        vetoUntil=0;
        ApplySpeech("перейдем в наши песни",true);
        check(confirmed==commandBoundary&&move==null,"a suffix cannot authorize a command after cooldown");
        Jump(0);BeginWindow(0);voice=new Voice(-1,true);ready=true;
        CatchText(voice,"в начале показываю главную страницу давайте перейдем в наши песни",true);
        check(confirmed==5&&line==1&&move==null&&commandBoundary==5,"buffered reading cannot execute even a correct command");
        CatchText(voice,"давайте перейдем в наши песни",true);
        check(confirmed==5&&move==null,"no stale click on second buffered packet");
        ApplySpeech("давайте",true);
        PlaybackChange(voice,true);
        check(confirmed==5&&blocked&&line==1&&move==null,"playback drops partially spoken command");
        PlaybackChange(voice,false);
        check(!blocked&&stageStatus.Text=="Слушаю","fullscreen shows when to resume");
        ProcessSpeech(voice,"откроем раздел песни",true,null);
        check(confirmed==commandBoundary&&move==null,"a question is not a replacement for a tagged line");
        var prior=voice;
        var dummy=new DummyLease();handoff=dummy;
        Jump(2,keepCarry:true);
        check(!dummy.Released&&voice==null&&previousCue==-1,"capture retained across transition");
        CatchText(prior,"теперь выбираю песню",true);
        check(confirmed==0,"stale transcript cannot advance a new session");
        Panic();
        check(dummy.Released&&handoff==null&&plan==null,"F8 drops transition buffer");
        Jump(2);BeginWindow(0);voice=new Voice(-1,true);ready=true;
        CatchText(voice,"теперь выбираю песню",true);
        check(complete&&voice==null,"last ordinary line can finish during transition");
    }
    sealed class DummyLease:IDisposable{
        public bool Released;
        public void Dispose()=>Released=true;
    }
}
