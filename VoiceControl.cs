using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace Studio;

sealed partial class AppWindow {
    CancellationTokenSource readingChrome;
    Action refreshConsole;
    void RefreshSpokenScreen(){
        if(plan is not {Spoken:true}||voice==null||probe||editing||move!=null||!PresenterControl.Ready)return;
        if(project==null){refreshConsole?.Invoke();return;}
        // Keep the capture and position. Never apply a queued button from
        // the previous vocabulary after manual input changed the screen.
        var lease=PauseForChrome(true);
        ResumeReading(lease);
    }
    ChromeDemo.Seen[] knownPanels;
    async Task<ChromeDemo.ButtonScreen> PrepareButtons(ShowPlan live){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        readingChrome=cts;
        try{
            if(knownPanels==null){
                var saved=await Task.Run(()=>{
                    try{return LearnedMap.Current.Load().Where(x=>x.Trail!=null).ToArray();}
                    catch(IOException){return Array.Empty<ChromeDemo.Seen>();}
                },cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                knownPanels=saved;
            }
            var screen=await ChromeDemo.ReadButtons(live.Window,live.Track,live.Instrument,knownPanels,cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if(plan!=live)throw new OperationCanceledException();
            RememberMap(screen.Rows);
            return screen;
        }finally{if(readingChrome==cts)readingChrome=null;}
    }

    static string CommandTitle(string name,bool click)=>(click?"Нажимаю · ":"Навожу · ")+name;
    static string StopReason(Exception ex)=>ex is OperationCanceledException?
        "Время ожидания вышло. Проверь результат в Chrome.":ex.Message;
    async Task<string> MoveByName(ShowPlan live,ChromeDemo.ButtonScreen screen,string name,bool click){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(32));
        using var watch=PresenterControl.Watch(cts);
        move=cts;
        long revision=PresenterControl.Revision;
        try{
            if(!MiniSkydive.Displays().Contains(live.Display))throw new IOException("Изменилось расположение мониторов. Выбери экран заново.");
            cts.Token.ThrowIfCancellationRequested();
            var chosen=screen.Find(name,click);
            if(revision!=checkedAt&&click&&chosen?.Tag?.StartsWith('@')==true){
                string state=await ChromeDemo.ResumeCheckAsync(chosen.Tag,SelectedTrack(live,chosen.Tag),live.Window,false,cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                if(state=="done"){checkedAt=revision;return "Уже выполнено.";}
                if(state!="ready")throw new IOException(state);
            }
            using var pointer=MiniSkydive.Prepare();
            var result=await ChromeDemo.SpeakAsync(screen,name,click,live.Track,live.Instrument,cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            checkedAt=revision;
            return result;
        }finally{if(move==cts)move=null;}
    }
    // A command may be a line the presenter is reading, or an aside. Only
    // commit the exact next words of the script and never skip a screen cue.
    int ReadCommand(string phrase){
        int end=MatchRu.Align(tokens,confirmed,phrase,true);
        if(end<=confirmed)return confirmed;
        var said=phrase.Replace('ё','е');
        return string.Join(' ',tokens[confirmed..end].Select(MatchRu.Say)).Replace('ё','е')==said?end:confirmed;
    }
    async void SpokenAction(ShowPlan live,ChromeDemo.ButtonScreen screen,string name,bool click,string phrase){
        if(project==null||move!=null||!live.Spoken||plan!=live||voice==null)return;
        int before=confirmed,end=ReadCommand(phrase),next=limit;
        long stamp=PresenterControl.Revision;
        var lease=PauseForChrome(true);
        int ticket=session;
        status.Text=stageStatus.Text=CommandTitle(name,click);
        feedback.Text="Отпусти мышь. F8 — стоп.";go.Content="Остановить";
        try{
            string result=await MoveByName(live,screen,name,click);
            if(plan!=live||ticket!=session)return;
            if(end>before){
                confirmed=end;
                if(end==tokens.Length){
                    if(next==cues.Count){
                        RestoreConfirmed();PaintWords(true);complete=true;Disarm();PaintPlan();
                        status.Text=stageStatus.Text="Сценарий прочитан";feedback.Text=result;go.Content="Ещё раз";return;
                    }
                    Jump(next,keepCarry:lease!=null);
                    if(cues[next].Screen)return;
                }else RestoreConfirmed();
            }
            if(end>before){previousCue=Math.Max(0,line-1);lastEnd=DateTime.UtcNow;}
            ResumeReading(lease);lease=null;
        }catch(Exception ex){
            if(plan!=live||ticket!=session)return;
            if(stamp!=PresenterControl.Revision||!PresenterControl.Ready){
                ResumeReading(lease);lease=null;
                SayState("Ручное управление",PresenterControl.PauseHint);
                return;
            }
            status.Text="Команда на паузе";feedback.ToolTip=feedback.Text=stageStatus.Text=StopReason(ex)+"   ·   Пробел — продолжить";
            go.Content="Продолжить";
        }finally{DiscardCarry(lease);}
    }

    // Reuse the monitor binding, microphone, emergency hotkey and dispatcher
    // without creating a project or modifying the last saved reading position.
    void ButtonConsole(){
        var live=plan;
        var d=Dialog("Кнопки голосом   ·   Суфлёр",716,670);
        d.Background=Twilight;
        var body=new DockPanel{Margin=new Thickness(24,18,24,18)};
        var signal=T("Подключаюсь…",26,Green,true);
        var result=T("Дождись статуса «Слушаю».",16,Paper,true);
        var level=new ProgressBar{Height=5,Minimum=0,Maximum=1,Background=Soft,Foreground=Green,BorderThickness=new Thickness(0),Margin=new Thickness(5,8,5,10)};
        var names=T("",15);
        var point=T("",15,Muted);
        var device=T("",13,Muted);device.TextWrapping=TextWrapping.NoWrap;device.TextTrimming=TextTrimming.CharacterEllipsis;
        Button retry=null;
        retry=B("Обновить и продолжить",Listen,true);
        var hint=T(live.Bare?"Можно сказать отдельно «Песни» или «Все функции». Для коротких и похожих названий добавь «Нажми».":"Скажи «Нажми Все функции» или «Наведи на Песни». Для следующей команды дождись «Слушаю».",15,Muted);
        var actions=Row(retry,B("Остановить",Panic));
        var note=T("F8 остановит мышь и микрофон суфлёра. Запись FocuSee продолжится.",14,Gold);
        Put(body,actions,Dock.Bottom);
        Put(body,note,Dock.Bottom);
        Put(body,Stack(Capsule("CHROME   /   ЭКРАН "+live.Display.Name,Green,Paint("#3534988F")),signal,level,device,
            new ScrollViewer{Content=result,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=86}));
        Put(body,new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Stack(hint,
            Card(Stack(T("Нажми…",18,Gold,true),names),14),Card(Stack(T("Наведи на…",18,Green,true),point),14))});
        d.SizeChanged+=(_,e)=>{
            bool compact=e.NewSize.Height<570||e.NewSize.Width<600;
            body.Margin=compact?new Thickness(10,6,10,8):new Thickness(24,18,24,18);
            signal.FontSize=compact?19:26;
            note.FontSize=compact?12:14;
            result.FontSize=compact?14:16;
            foreach(Button b in actions.Children)b.Padding=compact?new Thickness(9,7,9,7):new Thickness(16,10,16,10);
        };
        d.Content=body;
        consoleState=text=>signal.Text=text;
        void Pause(string reason){
            Stop();level.Value=0;signal.Text="Пауза";signal.Foreground=Gold;
            result.Text=reason;retry.IsEnabled=true;
        }
        async void Run(ChromeDemo.ButtonScreen screen,string name,bool click){
            Stop();
            int ticket=session;long stamp=PresenterControl.Revision;
            retry.IsEnabled=false;level.Value=0;signal.Text=CommandTitle(name,click);
            result.Text="Отпусти мышь. F8 — стоп.";
            try{
                string answer=await MoveByName(live,screen,name,click);
                if(ticket!=session||plan!=live)return;
                result.Text=answer;Listen();
            }catch(Exception ex){
                if(ticket!=session||plan!=live)return;
                if(stamp==PresenterControl.Revision&&PresenterControl.Ready){Pause(StopReason(ex));return;}
                signal.Text="Ручное управление";result.Text="Команда снята. Следующая только по голосу.";
                while(ticket==session&&plan==live&&!PresenterControl.Ready)await Task.Delay(85);
                if(ticket==session&&plan==live)Listen();
            }
        }
        async void Listen(){
            if(!d.IsLoaded||plan!=live||move!=null)return;
            Stop();int ticket=session;long inputStamp=PresenterControl.Revision;
            retry.IsEnabled=false;signal.Text="Проверяю кнопки…";signal.Foreground=Green;
            try{
                var screen=await PrepareButtons(live);
                if(plan!=live||ticket!=session)return;
                var press=screen.Examples(true);
                names.Text=press.Length==0?"На этом экране доступно только наведение.":string.Join("   ·   ",press);
                point.Text=string.Join("   ·   ",screen.Examples(false));
                if(point.Text=="")point.Text="Нет доступных названий для наведения.";
                var v=new Voice(DeviceIndex(),db.Room){EndpointId=db.DeviceId,ProtectPlayback=db.Protect};voice=v;
                device.Text="Микрофон   ·   "+(string.IsNullOrWhiteSpace(db.Device)?"По умолчанию в Windows":db.Device);
                device.ToolTip=device.Text;
                v.CommandFeedback+=message=>Dispatcher.InvokeAsync(()=>{
                    if(ticket==session&&v==voice&&ready&&!blocked&&plan==live)result.Text=message;
                });
                v.Playback+=active=>Dispatcher.InvokeAsync(()=>{
                    if(v!=voice||!active)return;
                    ready=false;blocked=true;signal.Text="Звучит аудио   ·   жду тишины";level.Value=0;
                });
                v.Level+=x=>Dispatcher.InvokeAsync(()=>{if(v==voice&&ready&&!blocked)level.Value=x;});
                v.LiveReady+=generation=>Dispatcher.InvokeAsync(()=>{
                    if(ticket!=session||v!=voice||plan!=live||!v.LiveEpoch(generation))return;
                    if(inputStamp!=PresenterControl.Revision||!PresenterControl.Ready){
                        if(PresenterControl.Ready)Listen();
                        return;
                    }
                    ready=true;blocked=false;level.Value=0;signal.Text="Слушаю";retry.IsEnabled=true;
                    if(!result.Text.StartsWith("Готово",StringComparison.Ordinal)&&!result.Text.StartsWith("Указатель",StringComparison.Ordinal))result.Text=live.Bare?"Скажи название кнопки и сделай паузу.":"Скажи «Открой Песни» и сделай паузу. Одно название без «Открой» сейчас отключено.";
                });
                v.Button+=(name,click,_)=>Dispatcher.InvokeAsync(()=>{
                    if(ticket!=session||v!=voice||plan!=live)return;
                    if(inputStamp!=PresenterControl.Revision||!PresenterControl.Ready){
                        if(PresenterControl.Ready)Listen();
                        return;
                    }
                    if(!ready||blocked||!v.CanDeliverButton){
                        // Playback may have invalidated this utterance after it was queued.
                        // The old decoder has finished, so restart without replaying it.
                        Listen();return;
                    }
                    Run(screen,name,click);
                });
                v.Failed+=s=>Dispatcher.InvokeAsync(()=>{if(ticket==session&&v==voice)Pause(s);});
                await v.Start(null,screen.Names,live.Bare);
            }catch(Exception e){if(ticket==session&&plan==live)Pause(StopReason(e));}
        }
        refreshConsole=Listen;
        closeButtons=()=>{if(d.IsVisible)d.Close();};
        d.Loaded+=(_,_)=>Listen();
        d.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;Panic();}};
        d.Closing+=(_,_)=>{closeButtons=null;Disarm();Stop();};
        try{d.ShowDialog();}finally{refreshConsole=null;closeButtons=null;Disarm();Stop();}
    }
}
