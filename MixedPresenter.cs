using System.IO;
using System.Windows;

namespace Studio;

sealed partial class AppWindow {
    IDisposable presenterLease;
    long checkedAt;
    bool settling;
    string screenNote="";
    int screenFrom=-1;
    sealed record PendingResult(int At,bool Clicked,string Message);
    PendingResult pendingResult;
    Action<string> consoleState;

    int AfterScreens(int start){
        int i=start;
        while(i<cues.Count&&cues[i].Screen)i++;
        return i;
    }
    void StopPresenter(){
        presenterLease?.Dispose();presenterLease=null;
        pendingResult=null;consoleState=null;
        ClearHandoff();
    }
    void ClearHandoff(){screenNote="";screenFrom=-1;}
    void SayState(string state,string detail=""){
        if(plan==null)return;
        if(project==null){consoleState?.Invoke(state);return;}
        if(editing||status==null||probe||blocked)return;
        stageStatus.Text=status.Text=state;
        if(detail!="")feedback.ToolTip=feedback.Text=detail;
        if(stateLabel!=null){
            stateLabel.Text=state+"   ·   Chrome "+plan.Display.Name+"   ·   F8 стоп";
            stateLabel.Foreground=state.StartsWith("Требуется",StringComparison.Ordinal)||state.StartsWith("Ручное",StringComparison.Ordinal)?Gold:Green;
        }
    }
    void ShowHandoff(){
        if(!ScriptPlan||project==null||editing||probe)return;
        if(screenFrom>=0){
            tip.Text=screenNote;tip.ToolTip=screenNote;tip.Visibility=Visibility.Visible;
            SayState("Ручное управление","Выполни действие в Chrome, затем читай с выделенного слова.");
        }else if(!PresenterControl.Ready)SayState("Ручное управление",PresenterControl.PauseHint);
        else if(pendingResult!=null)SayState("Требуется действие ведущего",pendingResult.Message);
        else if(ready)SayState("Слушаю");
    }
    // A manual part remains the saved cue until the following speech has
    // actually matched. Dictation and other incidental audio cannot dismiss it.
    void ReleaseScreenHint(){
        if(screenFrom<0||confirmed==0)return;
        ClearHandoff();
        Labels();
        if(PresenterControl.Ready&&!blocked)SayState("Слушаю");
    }
    void AdvanceLive(int start,IDisposable lease=null){
        int next=ScriptPlan?AfterScreens(start):start;
        if(next>=cues.Count){
            Jump(start);
            if(ScriptPlan)SayState("Ручное управление","Заверши последний ручной шаг.");
            return;
        }
        Jump(next,keepCarry:lease!=null);
        if(next>start){
            screenFrom=start;
            screenNote="Вручную   ·   "+string.Join(" ",cues.GetRange(start,next-start).Select(c=>c.Text));
            // Content from a dialog or local file is never interpreted as
            // permission. Only a subsequent live utterance can issue a tag.
            Remember(start,0);
            checkedAt=-1;
            ShowHandoff();
        }
        if(!cues[next].Screen)ResumeReading(lease);
    }
    // May also run while a browser transition is handing its capture to the
    // next speech window. Input events and the quiet period grant no click.
    void PresenterMoved(){
        if(plan==null)return;
        ChromeDemo.ForgetMenu();
        CancelPreview();
        if(voice!=null||move!=null||consoleState!=null)
            SayState("Ручное управление",PresenterControl.PauseHint);
        if(!settling)InspectAfterInput();
    }
    async void InspectAfterInput(){
        if(settling||plan==null||presenterLease==null)return;
        var lease=presenterLease;
        settling=true;
        try{
            while(lease==presenterLease&&plan!=null){
                while(!PresenterControl.Ready&&lease==presenterLease)await Task.Delay(85);
                if(lease!=presenterLease||plan==null)return;
                if(move!=null){await Task.Delay(65);continue;}
                var live=plan;
                if(live.Spoken){
                    RefreshSpokenScreen();
                    return;
                }
                if(project==null||editing||probe||voice==null)return;
                var mark=pendingResult;
                int index=mark?.At??(limit-1);
                if(index<0||index>=cues.Count||cues[index].Action==""){
                    if(screenFrom<0)SayState("Готов к продолжению");
                    return;
                }
                int ticket=session;
                long revision=PresenterControl.Revision;
                var tag=cues[index].Action;
                string state;
                using var probeCancel=new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var watch=PresenterControl.Watch(probeCancel);
                SayState("Проверка состояния");
                try{
                    state=await ChromeDemo.ResumeCheckAsync(tag,SelectedTrack(live,tag),live.Window,mark?.Clicked==true,probeCancel.Token);
                }catch(Exception){state="Проверь активную вкладку и открытые окна.";}
                if(lease!=presenterLease||plan!=live)return;
                if(revision!=PresenterControl.Revision)continue;
                if(ticket!=session||move!=null||voice==null||pendingResult!=mark)return;
                if(mark!=null&&state=="done")pendingResult=null;
                if(state is "ready" or "done"){
                    SayState(mark!=null&&state=="ready"?"Требуется действие ведущего":"Готов к продолжению",
                        state=="done"?"Этот шаг уже выполнен. Продолжай читать.":mark==null?"Читай с выделенного слова.":"Шаг остался за тобой. Отложенных кликов нет.");
                }else SayState("Требуется действие ведущего",state);
                return;
            }
        }finally{
            settling=false;
            if(lease!=presenterLease&&presenterLease!=null&&!PresenterControl.Ready)
                _=Dispatcher.InvokeAsync(PresenterMoved);
        }
    }
    static bool CanResume(string decision,bool clicked)=>!clicked&&decision=="ready";
    void CheckPresenter(Action<bool,string> check){
        PresenterControl.Checks(check);
        var p=new Project{Title="Ручные сцены",Script="Покажу наши песни.\n@ПЕСНИ\n## ЭКРАН | Фото\nВыбери фото.\nВведи пожелание.\n## ГОЛОС | Дальше\nТеперь покажу варианты оформления.\nВыбираю вариант дизайна.\n@ДИЗАЙН"};
        Read(p);
        var live=new ShowPlan(new MiniSkydive.Display(1,"2",-1920,0,1920,1080,false),new ChromeDemo.Binding(1,0,0),"Песня","Музыка");
        plan=live;
        check(!CanResume("Экран сменился",false)&&!CanResume("Заверши ввод",false),"mixed 03 unrelated section and focused edit hold automatic input");
        check(AfterScreens(1)==3&&AfterScreens(2)==3&&AfterScreens(3)==3,"mixed 05 manual photo and text cues point to following narration");
        check(!CanResume("done",false)&&!CanResume("ready",true)&&CanResume("ready",false),"mixed 07 already selected design or sent click never replayed");
        Jump(3);BeginWindow(0);voice=new Voice(-1,true);ready=true;
        screenFrom=1;screenNote="Покажи пример.";
        PlaybackChange(voice,true);
        check(blocked&&screenFrom==1&&line==3&&move==null,"mixed 08 playback does not dismiss the presenter cue");
        PlaybackChange(voice,false);
        check(SelectedTrack(live,"@СТУДИЯ_МУЗЫКА")=="Музыка"&&SelectedTrack(live,"@СТУДИЯ_ВОКАЛ")=="Песня","mixed 09 manual instrumental uses the correct title");
        check(!CanResume("done",true)&&!CanResume("done",false),"mixed 10 observed open and closed states never generate a second click");
        CatchText(voice,"теперь покажу варианты оформления",true);
        check(confirmed==0&&screenFrom==1,"manual screen cannot be passed by retained speech");
        ProcessSpeech(voice,"теперь покажу варианты оформления",true,null);
        check(voice!=null&&screenFrom<0&&confirmed==4&&line==4&&move==null,"mixed 11 fresh speech releases a screen transition without a key");
        var mic=voice;
        PresenterMoved();ProcessSpeech(voice,"выбираю",true,null);
        check(voice==mic&&line==4&&confirmed==5&&move==null,"mixed 14 override does not turn off reading or fire an incomplete command");
        using var inFlight=new CancellationTokenSource();
        move=inFlight;
        Panic();
        check(inFlight.IsCancellationRequested&&voice==null&&plan==null&&move==null&&presenterLease==null,"mixed 15 F8 disarms, cancels, never re-enables");
    }
}
