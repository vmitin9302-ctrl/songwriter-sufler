using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using static Studio.TextTools;
namespace Studio;

sealed partial class AppWindow {
    sealed record ShowPlan(MiniSkydive.Display Display,ChromeDemo.Binding Window,string Track,string Instrument,bool Spoken=false,bool Bare=false);
    ShowPlan plan;
    bool ScriptPlan=>plan is {Spoken:false};
    Action closeButtons;
    string trackName="",instrumentName="";
    long lastDisplay;
    Button director,manual;
    TextBlock stateLabel;
    CancellationTokenSource move;
    HwndSource hook;
    const int HotkeyId=0x53F4;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);

    void PaintPlan(){
        if(director==null||project==null||editing||cues.Count==0)return;
        var action=cues[line].Action;
        director.Content=plan==null?"Показ в Chrome":"Показ включён";
        manual.Visibility=ScriptPlan&&action!=""&&move==null?Visibility.Visible:Visibility.Collapsed;
        manual.ToolTip=Description(action);
        stateLabel.Visibility=plan==null?Visibility.Collapsed:Visibility.Visible;
        if(plan!=null){
            stateLabel.Text="Chrome"+"   ·   экран "+plan.Display.Name+
                (plan.Spoken?plan.Bare?"   /   По названию":"   /   Голосовые команды":action==""?"":"   /   "+Description(action))+"    ·    F8 стоп";
            stateLabel.Foreground=Green;
        }
    }
    void CancelMovement(){
        var pendingMove=move;move=null;
        pendingMove?.Cancel();
    }
    void Disarm(){
        CancelMovement();plan=null;knownPanels=null;
        StopPresenter();
        ChromeDemo.ForgetMenu();
        if(hook!=null){
            UnregisterHotKey(hook.Handle,HotkeyId);
            hook.RemoveHook(StopKey);hook=null;
        }
    }
    void Panic(){
        if(plan==null)return;
        Disarm();
        Stop();
        closeButtons?.Invoke();
        if(project!=null&&!editing){
            PaintPlan();
            status.Text=stageStatus.Text="Показ остановлен";
            feedback.Text="Управление Chrome отключено. Можно продолжить чтение вручную.";
        }
    }
    nint StopKey(nint hwnd,int msg,nint key,nint flags,ref bool handled){
        if(msg==0x0312&&key==HotkeyId){handled=true;Panic();}
        return 0;
    }
    bool Enable(ShowPlan next){
        var handle=new WindowInteropHelper(this).Handle;
        var source=HwndSource.FromHwnd(handle);
        if(source==null||!RegisterHotKey(handle,HotkeyId,0x4000,0x77))return false;
        hook=source;hook.AddHook(StopKey);
        presenterLease=PresenterControl.Begin(handle,PresenterMoved);
        checkedAt=PresenterControl.Revision;
        plan=next;lastDisplay=plan.Display.Handle;
        trackName=plan.Track;instrumentName=plan.Instrument;
        PaintPlan();
        return true;
    }
    static string Description(string action)=>ChromeDemo.Describe(action);
    static bool Winter(Project p){
        if(p?.Script==null||!p.Script.Contains("@ФОТОКОНКУРС",StringComparison.OrdinalIgnoreCase))return false;
        var tags=TextTools.Strip(p.Script).Split('\n').Select(s=>s.Trim()).Where(s=>s.StartsWith('@')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return tags.Contains("@ФОТОКОНКУРС")&&tags.Contains("@АРТИСТ")&&tags.Contains("@СТРАНИЦА_ПЕСНИ");
    }
    Border LivePanel(Func<string,Action,bool,string,Button> action,out TextBlock label,out TextBlock captionText){
        var choices=db.Projects.Where(Winter).OrderByDescending(p=>p.Changed).ToList();
        void Load(){
            Project p=choices.Count==1?choices[0]:null;
            if(choices.Count>1){
                var dialog=Dialog("Выбери новогодний обзор",660,470);
                var body=new DockPanel{Margin=new Thickness(18)};
                Put(body,T("Выбери версию проекта",20,Gold,true));
                var versions=new StackPanel();
                foreach(var option in choices){
                    var title=T(option.Title,16,Paper,true);title.TextWrapping=TextWrapping.Wrap;
                    var choose=B("",()=>{p=option;dialog.Close();});
                    choose.Content=Stack(title,T($"Изменён {option.Changed:dd.MM.yyyy HH:mm}   ·   Реплика {option.At+1}",14,Muted));
                    Named(choose,option.Title);
                    versions.Children.Add(choose);
                }
                Put(body,B("Отмена",dialog.Close),Dock.Bottom);
                Put(body,new ScrollViewer{Content=versions,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                dialog.Content=body;dialog.ShowDialog();
                if(p==null)return;
            }
            if(p!=null){Read(p);if(project==p&&!editing)Demonstration();return;}
            var f=new OpenFileDialog{Title="Выбери Novogodniy-obzor.json",Filter="Проект суфлёра|*.json",FileName="Novogodniy-obzor.json"};
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
            if(Directory.Exists(folder))f.InitialDirectory=folder;
            if(f.ShowDialog(this)!=true)return;
            try{
                if(new FileInfo(f.FileName).Length>5_000_000)throw new IOException("Выбери файл одного проекта.");
                var loaded=ProjectArchive.Load(f.FileName).SingleOrDefault(Winter);
                if(loaded==null)throw new IOException("Выбери новый проект Novogodniy-obzor.json с командами для Chrome.");
                loaded.Title=Unique(loaded.Title+" · Chrome",null);db.Projects.Insert(0,loaded);
                if(!Save()){db.Projects.Remove(loaded);return;}
                Read(loaded);
                if(project==loaded&&!editing)Demonstration();
            }catch(Exception e){Note(e.Message);}
        }
        string caption=choices.Count switch{0=>"Загрузить обзор",1=>"Новогодний обзор",_=>$"Выбрать обзор · {choices.Count}"};
        var buttons=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Rows=2};
        buttons.Children.Add(action("Проверка курсора",CursorTest,true,"Быстрая проба без микрофона и проекта"));
        buttons.Children.Add(action("Кнопки голосом",Demonstration,false,"Отдельные голосовые команды без сценария"));
        buttons.Children.Add(action("Карта приложения",ShowSiteMap,false,"Изученные элементы и маршруты"));
        buttons.Children.Add(action(caption,Load,false,choices.Count==1?"Открыть проект «"+choices[0].Title+"»":caption));
        label=T("Сонграйтер в Chrome",16,Gold,true);
        captionText=T(choices.Count==1?"Проект · "+choices[0].Title:"",13,Muted);
        captionText.TextWrapping=TextWrapping.NoWrap;captionText.TextTrimming=TextTrimming.CharacterEllipsis;
        captionText.ToolTip=captionText.Text;
        var panel=Card(Stack(label,buttons,captionText),8);
        panel.Background=Blend(.55,"#6834777A","#50265766","#472C3652");return panel;
    }
    static void OpenSite(){
        var exe=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
            .Select(dir=>Path.Combine(Environment.GetFolderPath(dir),"Google","Chrome","Application","chrome.exe")).FirstOrDefault(File.Exists)
            ??throw new IOException("Установи Google Chrome.");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        start.ArgumentList.Add("--force-renderer-accessibility");
        start.ArgumentList.Add("https://easysong.ru/webapp/");
        using var process=Process.Start(start)??throw new IOException("Проверь установку Chrome.");
    }
    async void Learn(ShowPlan live){
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try{
            var items=await ChromeDemo.ScanBoundAsync(live.Window,cts.Token);
            if(plan==live&&!cts.IsCancellationRequested)RememberMap(items);
        }catch(Exception){ /* The optional index never interrupts the take. */ }
    }
    void Demonstration(){
        if(editing)return;
        bool standalone=project==null;
        Stop();Disarm();PaintPlan();
        var marked=cues.Select((c,i)=>(c,i)).Where(x=>!standalone&&x.c.Action!="").ToList();
        var d=Dialog("Показ в Chrome   ·   Суфлёр 5.4.3",756,814);
        d.Background=Twilight;
        var layout=new DockPanel{Margin=new Thickness(22,18,22,18)};
        d.Content=layout;
        var area=new StackPanel();
        void Add(UIElement e)=>area.Children.Add(e);
        var screens=MiniSkydive.Displays();
        var here=(long)MiniSkydive.MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        var initial=screens.Find(s=>s.Handle==lastDisplay)??screens.Find(s=>s.Handle!=here)??screens.FirstOrDefault();
        var displays=new ComboBox{ItemsSource=screens,SelectedItem=initial,FontSize=16,Padding=new Thickness(10),Margin=new Thickness(4,4,4,10)};
        var title=Named(Input(trackName),"Песня с вокалом");var instrument=Named(Input(instrumentName),"Инструментал");
        var alert=T("",14,Gold,true);
        var fromStart=new CheckBox{Content="Читать с самого начала",IsChecked=line==0,Foreground=Paper,FontSize=15,Margin=new Thickness(6,10,6,8)};
        var jumpToFirst=new CheckBox{Content="Сразу к первой реплике с наведением",IsChecked=false,Foreground=Paper,FontSize=15,Margin=new Thickness(6,9,6,8)};
        fromStart.Checked+=(_,_)=>jumpToFirst.IsChecked=false;
        jumpToFirst.Checked+=(_,_)=>fromStart.IsChecked=false;
        var spoken=new CheckBox{Content="Голосовые команды без меток",IsChecked=marked.Count==0,IsEnabled=marked.Count>0,Foreground=Green,FontSize=17,FontWeight=FontWeights.Bold,Margin=new Thickness(6)};
        var bare=new CheckBox{Content="Нажимать и по одному названию без «нажми»",IsChecked=false,Foreground=Paper,FontSize=15,Margin=new Thickness(6)};
        var options=Stack(T("Говори отдельной фразой. «Нажми Все функции», «Открой Песни» или «Наведи на Песни». После короткой паузы суфлёр выполнит одну команду.",14,Muted),
            bare,T("Отдельное «Песни» откроет раздел. Похожие слова могут вызвать переход. Для обычного рассказа оставь галочку выключенной.",13,Muted));
        var markedList=new StackPanel();
        void SwitchMode(){
            bool byName=spoken.IsChecked==true;
            options.Visibility=byName?Visibility.Visible:Visibility.Collapsed;
            markedList.Visibility=byName?Visibility.Collapsed:Visibility.Visible;
            if(byName)jumpToFirst.IsChecked=false;
        }
        spoken.Checked+=(_,_)=>SwitchMode();spoken.Unchecked+=(_,_)=>SwitchMode();
        SwitchMode();
        var diagnostics=new TextTools.Diagnostics();
        if(!standalone)Parse(project.Script,diagnostics);
        int invalid=diagnostics.Invalid;
        if(invalid>0)alert.Text=diagnostics.Issue;
        bool Checking=false;
        using var closed=new CancellationTokenSource();
        d.Closed+=(_,_)=>closed.Cancel();
        async void Connect(bool start){
            if(Checking)return;
            if(start&&invalid>0){alert.Text=diagnostics.Issue;return;}
            if(displays.SelectedItem is not MiniSkydive.Display chosen||!MiniSkydive.Displays().Contains(chosen)){
                alert.Text="Список экранов изменился. Открой настройки показа заново.";return;
            }
            if(!MiniSkydive.Installed){alert.Text="Переустанови Суфлёр 5.4.3. Модуль MiniSkydive отсутствует.";return;}
            int firstContest=marked.FirstOrDefault(x=>x.c.Action=="@ФОТОКОНКУРС").i;
            bool commands=spoken.IsChecked==true;
            int at=standalone||fromStart.IsChecked==true?0:!commands&&marked.Count>0&&jumpToFirst.IsChecked==true?marked[0].i:line;
            if(!standalone&&commands){
                while(at<cues.Count&&cues[at].Screen)at++;
                if(at>=cues.Count){alert.Text="Выбери раздел с текстом или открой «Кнопки голосом» из проектов.";return;}
            }
            string vocal=title.Text.Trim(),music=instrument.Text.Trim();
            if(!commands&&!standalone){
                if(start&&RequiredOpener(cues,at) is {Length:>0} need){alert.Text=need;return;}
                var remaining=cues.Skip(at).ToArray();
                var issue=TakeTools.Requires(remaining,vocal,music);
                if(start&&issue!=""){alert.Text=issue;return;}
                try{
                    foreach(var key in remaining.Select(c=>c.Action).Where(TextTools.RouteTag).Distinct()){
                        var route=LearnedMap.Current.Lookup(key,false);
                        if(route==null){alert.Text="В карте нажми «Пройти путь» для маршрута · "+key;return;}
                        if(start&&RouteNeedsTrack(route.Trail)&&TakeTools.Requires([new Cue{Action="@ТРЕК"}],vocal,music)!=""){
                            alert.Text="Для маршрута нужно точное название песни с вокалом.";return;
                        }
                    }
                }catch(IOException e){alert.Text=e.Message;return;}
            }
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(closed.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            Checking=true;area.IsEnabled=false;
            try{
                alert.Text="Ищу окно Сонграйтера на экране "+chosen.Name+"…";
                var window=await ChromeDemo.ConnectAsync(chosen.Handle,start&&!commands&&!standalone&&Winter(project)&&at<=firstContest,timeout.Token);
                timeout.Token.ThrowIfCancellationRequested();
                if(!start){
                    var scanned=await ChromeDemo.ScanBoundAsync(window,timeout.Token);
                    timeout.Token.ThrowIfCancellationRequested();
                    RememberMap(scanned);
                    string tracks=await ChromeDemo.TrackStatusAsync(vocal,music,window,timeout.Token);
                    alert.Text=$"Chrome на экране {chosen.Name}. Видимых и доступных элементов в карте — {scanned.Count}. "+tracks+
                        (!commands?" "+TakeTools.Requires(cues.Skip(at),vocal,music):"");
                    return;
                }
                if(!commands&&Winter(project)&&at<=firstContest){
                    var home=await ChromeDemo.ScanBoundAsync(window,timeout.Token);
                    if(!home.Any(x=>x.Label.StartsWith("Фотоконкурс",StringComparison.Ordinal))){
                        alert.Text="Не вижу фотоконкурс на главной. Проверь страницу или начни с раздела после конкурса.";return;
                    }
                }
                timeout.Token.ThrowIfCancellationRequested();
                if(!Enable(new ShowPlan(chosen,window,vocal,music,commands,commands&&bare.IsChecked==true))){
                    alert.Text="F8 занята. Освободи клавишу аварийной остановки и повтори.";return;
                }
                if(!standalone&&(at!=line||fromStart.IsChecked==true||jumpToFirst.IsChecked==true||!commands&&cues[line].Action!=""))Jump(at);
                d.DialogResult=true;
            }catch(OperationCanceledException){alert.Text="Не дождался Chrome. Проверь окно и повтори.";}
            catch(Exception ex){Disarm();PaintPlan();alert.Text=ex.Message;}
            finally{Checking=false;area.IsEnabled=true;}
        }
        Put(layout,Stack(Capsule("EASYSONG.RU   /   CHROME",Green,Paint("#3534988F")),T(standalone?"Кнопки голосом":"Читаешь ты, мышь ведёт суфлёр",25,Paper,true)));
        var footer=Row(B("Начать по голосу",()=>Connect(true),true),B("Проверить окно",()=>Connect(false)),B(standalone?"Отмена":"Только чтение",d.Close));
        if(!standalone)footer.Children.Insert(1,B("Автопрогон",()=>{
            if(Checking)return;
            if(displays.SelectedItem is MiniSkydive.Display m)lastDisplay=m.Handle;
            trackName=title.Text.Trim();instrumentName=instrument.Text.Trim();
            d.Close();Dispatcher.InvokeAsync(Rehearse);
        }));
        Put(layout,Stack(alert,footer),Dock.Bottom);
        Add(Card(Stack(T("1    Открой Сонграйтер в Chrome",17,Gold,true),
            T("Выбери тот же монитор, который записывает FocuSee. Оставь суфлёр на другом. Оставь одно видимое окно Сонграйтера на выбранном экране.",14,Muted),
            displays,Row(B("Открыть сайт",()=>{try{OpenSite();}catch(Exception ex){alert.Text=ex.Message;}}),
                B("Карта приложения",()=>{d.Close();Dispatcher.InvokeAsync(ShowSiteMap);}))),12));
        var mode=Stack(marked.Count==0?T("Голосовые команды без меток",17,Green,true):spoken,options,markedList);
        if(!standalone)mode.Children.Add(fromStart);
        Add(Card(mode,12));
        var tracks=Stack(T("Песня с вокалом",14,Paper,true),title,T("Инструментал",14,Paper,true),instrument,
            T("Для меню песни или студии введи точное название. При открытии студии сайт подготовит бесплатный фрагмент. Запуск воспроизведения и заказ обработки остаются за тобой.",14,Muted));
        Add(Card(new Expander{Header=marked.Any(x=>TakeTools.Vocal(x.c.Action)||TakeTools.Instrument(x.c.Action))?"Треки для показа  ·  нужны по сценарию":"Треки для показа",Foreground=Gold,FontSize=16,
            IsExpanded=marked.Any(x=>x.c.Action is "@ТРЕК" or "@СТУДИЯ_ВОКАЛ" or "@СТУДИЯ_МУЗЫКА" or "@ИНСТРУМЕНТАЛ" or "@УЛУЧШИТЬ_ЗВУЧАНИЕ"),Content=tracks},12));
        var group=new StackPanel();
        foreach(var (cue,i) in marked){
            var row=new DockPanel();Put(row,T(Description(cue.Action),13,Gold,true),Dock.Right);
            var label=T($"{i+1}   {cue.Text}",13);label.TextWrapping=TextWrapping.NoWrap;label.ToolTip=cue.Text;label.TextTrimming=TextTrimming.CharacterEllipsis;
            Put(row,label);group.Children.Add(row);
        }
        markedList.Children.Add(Stack(T("По сценарию   ·   "+marked.Count+" действий   ·   "+cues.Count(c=>c.Screen)+" ручных шагов",16,Green,true),
            T(invalid>0?diagnostics.Issue:Winter(project)?
                "Проверь «Фотоконкурс» на главной, треки в «Песнях» и сохранённую обработку. В FocuSee выбери экран Chrome.":"Говори «Давай ещё раз» для повтора. Видимость кнопок проверяется на месте.",14,Gold,true),
            T("Для знакомых инструментов суфлёр сам откроет главное меню и «Все функции». В редакторе он может выбрать вкладку перед настройкой.",13,Muted),
            new ScrollViewer{Content=group,MaxHeight=90,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},jumpToFirst));
        Add(T("Суфлёр нажимает кнопки навигации и меняет макет без сохранения. При выходе из редактора несохранённый пример пропадёт. Скрой личные данные заранее. В любой момент возьми мышь. Продолжай читать после ручного действия. F8 — стоп.",14,Muted));
        Put(layout,new ScrollViewer{Content=area,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        if(d.ShowDialog()==true&&plan!=null){
            if(standalone){ButtonConsole();return;}
            BeginTake();if(!plan.Spoken)Learn(plan);
            ToggleMic();
        }
    }
    // A manual jump never executes a command. Only a final match at a boundary
    // or the dedicated manual control can start one operation at a time.
    bool EndOfCommand(bool final)=>ScriptPlan&&final&&limit>first&&confirmed==tokens.Length&&cues[limit-1].Action!="";
    async void RunStep(bool resume){
        if(!ScriptPlan||project==null||move!=null||cues[line].Action=="")return;
        int current=line;
        var cue=cues[current];
        var live=plan;
        var observed=new RehearsalObservation();
        long stamp=PresenterControl.Revision;
        string selected=SelectedTrack(live,cue.Action);
        var lease=PauseForChrome(resume);
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(TextTools.RouteTag(cue.Action)?135:48));
        move=cts;PaintPlan();
        go.Content="Остановить";
        SayState("Автоматический показ",Description(cue.Action));
        try{
            if(!MiniSkydive.Displays().Contains(live.Display))
                throw new IOException("Изменилось расположение мониторов. Открой «Показ в Chrome» ещё раз.");
            // Only the explicit manual button itself causes a fresh raw-input
            // event. Wait for its release, never for an old spoken command.
            if(!resume&&!PresenterControl.Ready){
                await Task.Delay(PresenterControl.QuietMs+40,cts.Token);
                if(stamp!=PresenterControl.Revision)throw new IOException(PresenterControl.PauseHint);
            }
            using var watch=PresenterControl.Watch(cts);
            cts.Token.ThrowIfCancellationRequested();
            bool needsCheck=checkedAt!=stamp||pendingResult!=null;
            bool completed=false;
            if(needsCheck){
                SayState("Проверка состояния");
                bool sent=pendingResult is {Clicked:true} old&&old.At==current;
                string state=await ChromeDemo.ResumeCheckAsync(cue.Action,selected,live.Window,sent,cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                completed=state=="done";
                if(!completed&&!CanResume(state,sent))throw new IOException(state);
            }
            SayState("Автоматический показ",Description(cue.Action));
            string result;
            if(completed)result="Действие уже выполнено.";
            else if(cue.Action=="@МОИ_РЕЛИЗЫ_НАВЕСТИ"&&Winter(project)&&
                await ChromeDemo.OptionalReleasesMissing(live.Window,cts.Token))
                result="Пункта «Мои релизы» нет. Объясни путь словами.";
            else using(MiniSkydive.Prepare())result=await ChromeDemo.RunAsync(cue.Action,selected,live.Window,observed,cts.Token);
            if(move!=cts||plan!=live)return;
            cts.Token.ThrowIfCancellationRequested();
            checkedAt=stamp;pendingResult=null;
            Finish(result);
            Learn(live);
        }catch(Exception e){
            if(move!=cts||plan!=live)return;
            bool manual=observed.Intervened||stamp!=PresenterControl.Revision||!PresenterControl.Ready;
            var reason=manual?PresenterControl.PauseHint:e is OperationCanceledException?"Время ожидания вышло. Проверь окно Chrome.":e.Message;
            pendingResult=new(current,observed.Clicked||pendingResult is {Clicked:true} old&&old.At==current,reason);
            if(resume){
                // The line was genuinely spoken. Keep its outcome separately;
                // no deferred command or timer is allowed to reissue it.
                Finish(reason);
                if(plan==live){
                    SayState(manual?"Ручное управление":"Требуется действие ведущего",reason);
                    if(manual&&!settling)InspectAfterInput();
                }
            }else{
                move=null;Jump(current);
                SayState("Требуется действие ведущего",reason);
            }
        }finally{DiscardCarry(lease);}
        void Finish(string result){
            move=null;
            if(current+1<cues.Count){
                if(resume){AdvanceLive(current+1,lease);lease=null;}
                else Jump(current+1);
                if(result.StartsWith("Пункта «Мои релизы»",StringComparison.Ordinal)){tip.Text=result;tip.Visibility=Visibility.Visible;}
                previousCue=current;lastEnd=DateTime.UtcNow;
                if(!resume)feedback.Text=result;
            }else if(pendingResult!=null){
                // Keep the last cue available for manual verification.
                Jump(current,keepCarry:lease!=null);
                if(resume){ResumeReading(lease);lease=null;}
                SayState("Требуется действие ведущего",result);
            }else{
                Disarm();PaintPlan();complete=true;go.Content="Ещё раз";
                status.Text=stageStatus.Text="Показ завершён";feedback.Text=result;
            }
        }
    }

    void CheckDirector(Action<bool,string> check){
        check(!Winter(null),"standalone button control without project");
        const string DemoScript="Открою раздел с песнями.\n@ПЕСНИ\nВыбираю эту песню.\n@ТРЕК\nПокажу три варианта.\n@ПОДЕЛИТЬСЯ\n## ЭКРАН | Завершение\nГотово";
        Read(new Project{Script=DemoScript,Title="Проверка показа"});
        BeginWindow(0);
        check(limit==3&&!EndOfCommand(true),"automation defaults off even for a marked script");
        plan=new ShowPlan(new MiniSkydive.Display(1,"2",-1920,0,1920,1080,false),new ChromeDemo.Binding(1,0,0),"Трек","");
        foreach(int i in Enumerable.Range(0,3)){
            Jump(i);BeginWindow(0);
            check(limit==i+1&&tokens.Length==MatchRu.Words(cues[i].Text).Length,"command bounds "+i);
            string phrase=string.Join(' ',tokens.Select(MatchRu.Say));
            ApplySpeech(phrase,false);
            check(!EndOfCommand(false)&&confirmed==0&&move==null,"partial cannot fire command "+i);
            if(i==0){
                ApplySpeech(phrase+" ой нет",true);
                check(!EndOfCommand(true)&&move==null,"rescinded command stays on the same line");
                Jump(i,3);BeginWindow(pending);
                ApplySpeech("песнями",true);
                check(!EndOfCommand(true)&&confirmed==0,"manual word click cannot arm action suffix");
                ApplySpeech("открою раздел",true);
                check(confirmed==2,"pause inside an armed line");
                ApplySpeech("стоп",true);
                ApplySpeech("с песнями",true);
                check(!EndOfCommand(true)&&confirmed==0&&project.Word==0,"cancel clears command progress and saved word");
                Jump(i);BeginWindow(0);
            }
            ApplySpeech(phrase,true);
            check(EndOfCommand(true)&&move==null,"complete match at boundary "+i);
        }
        Jump(3);check(move==null&&cues[line].Screen,"manual navigation never clicks");
        plan=plan with{Spoken=true};Jump(0);BeginWindow(0);
        ApplySpeech("открою раздел с песнями",true);
        check(limit==3&&line==1&&manual.Visibility==Visibility.Collapsed&&!EndOfCommand(true),"free speech never fires script directives");
        Panic();check(plan==null&&move==null,"emergency disarms");
        Read(new Project{Script="Открываю Песни.\nЗдесь можно выбрать трек.",Title="Без меток"});
        BeginWindow(0);
        check(ReadCommand("открываю песни")==2&&ReadCommand("открываю")==1&&ReadCommand("нажми все функции")==0&&
            confirmed==0,"spoken command advances only matching script words after success");
        Read(new Project{Script="Сегодня я коротко расскажу про новую студию.\nОткрою раздел с песнями.\n@ПЕСНИ",Title="Пересказ"});
        plan=new ShowPlan(new MiniSkydive.Display(1,"2",-1920,0,1920,1080,false),new ChromeDemo.Binding(1,0,0),"Трек","");
        BeginWindow(0);
        ApplySpeech("сегодня расскажу про новую студию",true);
        check(line==1&&confirmed==ends[0]&&!EndOfCommand(true),"return to the text just before a marked cue");
        ApplySpeech("раздел с песнями",true);
        check(!EndOfCommand(true),"no inferred first word inside an armed line");
        ApplySpeech("открою открою раздел с песнями",true);
        check(EndOfCommand(true),"complete command after hesitation");
        Panic();
        check(MiniSkydive.Installed&&File.Exists(Path.Combine(AppContext.BaseDirectory,"SiteMap.tsv")),"installed pointer and website directory");
    }
}
