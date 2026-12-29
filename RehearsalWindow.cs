using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using Microsoft.Win32;
using static Studio.TextTools;

namespace Studio;

sealed partial class AppWindow {
    static bool RouteNeedsTrack(string trail)=>trail?.Split('>').Any(t=>t is "@ТРЕК" or "@СТУДИЯ_ВОКАЛ")==true;
    // A fresh run cannot assume that an open studio belongs to the
    // requested song. Give the exact safe starting cue without moving text.
    static string RequiredOpener(List<Cue> all,int start){
        // Validate the entire remaining sequence. Remember earlier openers only
        // to suggest a restart point, never as evidence for a fresh session.
        int menu=-1,formats=-1,studio=-1;
        for(int i=0;i<all.Count;i++){
            string tag=all[i].Action;
            if(all[i].Screen||string.IsNullOrEmpty(tag))continue;
            string parent=ChromeDemo.RehearsalParent(tag);
            if(i>=start&&parent is "studio" or "track" or "formats"){
                bool sound=parent=="studio";
                int opener=sound?studio:menu;
                if(opener<start){
                    string what=sound?"открытия студии":"выбора трека";
                    if(opener>=0)return $"Для проверки песни начни с реплики {opener+1} · {what}. Открой «Песни» в Chrome.";
                    string missing=sound?"@СТУДИЯ_ВОКАЛ или @СТУДИЯ_МУЗЫКА":parent=="formats"?"@ТРЕК и @ПОДЕЛИТЬСЯ":"@ТРЕК";
                    return $"Перед репликой {i+1} нужна подготовка. Добавь отдельные реплики с метками {missing}.";
                }
                if(parent=="formats"&&formats<menu)
                    return $"Перед репликой {i+1} после выбора трека добавь реплику с меткой @ПОДЕЛИТЬСЯ.";
                if(parent=="track"&&formats>=menu)
                    return $"В реплике {i+1} меню трека уже сменилось выбором формата. Перенеси этот шаг перед @ПОДЕЛИТЬСЯ.";
                if(tag=="@ВЫДЕЛИТЬ_ВОКАЛ"&&all[opener].Action=="@СТУДИЯ_МУЗЫКА")
                    return $"Реплика {i+1} ссылается на вокал в студии инструментала. Перенеси её к песне с вокалом.";
            }
            switch(tag){
                case "@СТУДИЯ_ВОКАЛ":case "@СТУДИЯ_МУЗЫКА":
                    studio=i;menu=formats=-1;break;
                case "@ТРЕК":menu=i;formats=studio=-1;break;
                case "@ПОДЕЛИТЬСЯ":formats=i;break;
                case "@ГЛАВНАЯ":case "@ПЕСНИ":case "@ЗАКРЫТЬ_СТУДИЮ":case "@ЗАКРЫТЬ_МЕНЮ":
                case "@СТОРИС":case "@СТРАНИЦА_ПЕСНИ":case "@ПОДАРОК":case "@АРТИСТ":
                    studio=menu=formats=-1;break;
            }
        }
        return "";
    }
    static string RehearsalRequirements(Cue[] remaining,string vocal,string instrumental){
        var required=remaining.ToList();
        foreach(var tag in remaining.Select(c=>c.Action).Where(RouteTag).Distinct()){
            var route=LearnedMap.Current.Lookup(tag,true);
            if(route==null)return "В карте выбери цель и нажми «Пройти путь». Проверь метку "+tag;
            if(RouteNeedsTrack(route.Trail))required.Add(new Cue{Action="@ТРЕК"});
        }
        return TakeTools.Requires(required,vocal,instrumental);
    }
    void Rehearse(){
        if(project==null||editing||move!=null)return;
        Stop();Disarm();PaintPlan();
        var d=BuildRehearsal();
        d.ShowDialog();
    }
    const string CursorScript=@"# Проверка курсора
Здесь находится блок быстрого доступа.
@БЫСТРЫЙ_ДОСТУП
Откроем раздел с песнями.
@ПЕСНИ
Вернёмся на главную страницу.
@ГЛАВНАЯ";
    void CursorTest(){
        if(project!=null||editing||move!=null)return;
        Stop();Disarm();
        BuildRehearsal(true).ShowDialog();
    }
    Window BuildRehearsal(bool quick=false,Action<bool,string> layoutCheck=null,Project sample=null){
        // The short built-in test must never overwrite an unsaved script,
        // create a project, or move the current project's reading position.
        var project=quick?new Project{Title="Проверка курсора   ·   Одно наведение и два клика",Script=CursorScript}:sample??this.project;
        var cues=quick||sample!=null?Parse(project.Script):this.cues;
        var line=quick||sample!=null?0:this.line;
        var d=Dialog("Автопрогон   /   Суфлёр 5.4.3",792,794);
        d.Background=Twilight;
        var page=new DockPanel{Margin=new Thickness(20,14,20,16),UseLayoutRounding=true};
        d.Content=page;
        var monitors=MiniSkydive.Displays();
        var here=(long)MiniSkydive.MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        var initial=monitors.Find(m=>m.Handle==lastDisplay)??monitors.Find(m=>m.Handle!=here)??monitors.FirstOrDefault();
        var screens=new ComboBox{ItemsSource=monitors,SelectedItem=initial,Padding=new Thickness(9),FontSize=16,Margin=new Thickness(4)};
        var speed=new ComboBox{ItemsSource=new[]{"Быстро    ·    0,45 с","Обычно    ·    1 с","Подробно    ·    2 с"},SelectedIndex=quick?2:1,FontSize=16,Padding=new Thickness(9),Margin=new Thickness(4)};
        var title=Named(Input(trackName),"Песня с вокалом");var music=Named(Input(instrumentName),"Инструментал");
        Named(screens,"Экран с Chrome");Named(speed,"Пауза на цели");
        var voiceBox=Stack(T("Песня с вокалом",14,Paper,true),title);
        var musicBox=Stack(T("Инструментал",14,Paper,true),music);
        var trackBox=Stack(T("Точные названия из «Песен»",16,Gold,true),voiceBox,musicBox,
            T("Студия может подготовить бесплатный фрагмент. Прослушивание и заказ обработки остаются за тобой.",13,Muted));
        var manualPause=new CheckBox{Content="Останавливаться на ручных сценах",Foreground=Paper,FontSize=15,Margin=new Thickness(6,10,6,6)};
        var fromHere=new CheckBox{Content=$"С текущей реплики  ·  {line+1}",Foreground=Paper,FontSize=15,Margin=new Thickness(6,10,6,6),Visibility=line>0?Visibility.Visible:Visibility.Collapsed};
        var capture=new CheckBox{Content="Фрагменты публичных кнопок при ошибке",Foreground=Paper,FontSize=14,Margin=new Thickness(6,6,6,4)};
        var includeText=new CheckBox{Content="Включить текст реплик в отчёт",Foreground=Paper,FontSize=14,Margin=new Thickness(6,6,6,4)};
        var privacy=Stack(includeText,capture,T("Проверь реплики перед отправкой. Снимки сохраняются отдельно в личной папке Суфлёра. Скрытые и личные элементы не снимаются.",13,Muted));
        var totals=T("",15,Green,true);
        var info=T("",14,Gold,true);
        var current=T("",23,Paper,true);
        var detail=T("",15,Muted);
        var progress=new ProgressBar{Height=6,Minimum=0,Margin=new Thickness(4,9,4,9),Foreground=Green,Background=Soft,BorderThickness=new Thickness(0)};
        var log=Named(Input("",true),"Ход проверки");log.IsReadOnly=true;log.FontSize=14;log.Height=172;
        var preview=T("",14,Muted);
        var details=new Expander{Header="Последовательность действий",Content=preview,Foreground=Gold,FontSize=15,Margin=new Thickness(5)};
        var selectors=new Grid();
        selectors.ColumnDefinitions.Add(new ColumnDefinition());
        selectors.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(205)});
        selectors.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        selectors.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
        var monitorField=Stack(T("Экран с Chrome",16,Paper,true),screens);
        var speedField=Stack(T("Пауза на цели",16,Paper,true),speed);
        selectors.Children.Add(monitorField);selectors.Children.Add(speedField);
        var setup=Stack(Card(Stack(selectors,
            T("Открой Сонграйтер в Chrome на экране, который обычно записывает FocuSee. Суфлёр оставь на другом. Запись включать не нужно.",14,Muted),
            Row(fromHere,manualPause),
            T("Если действие обязательно или его назначение неизвестно, Суфлёр остановится и без галочки.",13,Muted),
            trackBox),13),
            Card(Stack(T("Сохрани черновики и отпусти мышь",16,Gold,true),
            T(quick?"Открой главную страницу Сонграйтера. Сначала курсор укажет на заголовок «Быстрый доступ». Затем он нажмёт «Песни» и «Главная».":"Суфлёр действительно нажимает кнопки в Chrome. При выходе из редактора несохранённые изменения могут пропасть. Для полного обзора начни с главной.",14,Muted),details,privacy),13));
        var running=Stack(Card(Stack(current,detail,progress),16),T("Ход проверки",15,Muted,true),log);
        var scroll=new ScrollViewer{Content=Stack(setup,running),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var heading=T("Автопрогон",25,Paper,true);
        var caption=T(project.Title,15,Muted);
        caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.ToolTip=project.Title;
        var legend=Row(T("◯   Наведение",15,Paint("#45E3CA"),true),T("◯   Перед нажатием",15,Paint("#FFBD53"),true),T("F8   Пауза",15,Paper,true));
        var header=Stack(Row(heading,T("БЕЗ МИКРОФОНА",12,Green,true)),caption,legend,totals);
        var diagnostics=new TextTools.Diagnostics();
        if(!quick)Parse(project.Script,diagnostics);
        int invalid=diagnostics.Invalid;
        int start=0;
        RehearsalPlan queue=null;
        ChromeDemo.Binding window=null;
        CancellationTokenSource active=null;
        bool closing=false,waitingManual=false,stopped=false;
        string runFolder="";
        bool imageError=false;
        void SaveImage(RehearsalObservation obs){
            if(!obs.Capture||obs.Screenshot is not {Length:>0 and <200000}||obs.Intervened)return;
            try{
                // Only ChromeDemo's allowlisted, bounded PNG crop may arrive here.
                // Do not place any image beside a potentially shareable report.
                var dir=Path.Combine(Library.Folder,"Проверки",runFolder);
                Directory.CreateDirectory(dir);
                string name=queue.Id+"-"+Guid.NewGuid().ToString("N")[..8]+".png";
                using(var file=new FileStream(Path.Combine(dir,name),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    file.Write(obs.Screenshot);
                queue.Image(runFolder+"/"+name);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or NotSupportedException){
                imageError=true;
                log.AppendText("Снимок не сохранён. Проверь доступ к личной папке Суфлёра.\r\n");
            }
        }
        var notice=new ScrollViewer{Content=info,MaxHeight=72,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        void Notice(string text){info.Text=text;notice.ScrollToTop();}
        Button launch=null,pause=null,skip=null,again=null,save=null;
        launch=B("Запустить",Run,true);
        pause=B("Пауза   F8",()=>active?.Cancel(),true);
        skip=B("Пропустить",Skip);
        again=B("К настройкам",Reset);
        save=B("Отчёт",SaveReport);
        var close=B("Закрыть",d.Close);
        // Reserve the controls first. Even a long Chrome error or a wrapped
        // row of actions must leave the controls outside the scrolling area.
        var actions=Row(launch,pause,skip,again,save,close);
        Put(page,actions,Dock.Bottom);
        Put(page,notice,Dock.Bottom);
        Put(page,header);
        Put(page,scroll);
        static void Show(UIElement e,bool yes)=>e.Visibility=yes?Visibility.Visible:Visibility.Collapsed;
        void FitContent(double width,double height){
            bool compact=height<710||width<700;
            bool narrow=width<700;
            bool low=height<500;
            page.Margin=low?new Thickness(10,5,10,6):compact?new Thickness(14,8,14,10):new Thickness(20,14,20,16);
            Grid.SetColumnSpan(monitorField,narrow?2:1);
            Grid.SetRow(speedField,narrow?1:0);
            Grid.SetColumn(speedField,narrow?0:1);
            Grid.SetColumnSpan(speedField,narrow?2:1);
            Show(caption,!low);
            heading.FontSize=compact?20:25;
            current.FontSize=compact?19:23;
            caption.FontSize=totals.FontSize=compact?13:15;
            foreach(TextBlock label in legend.Children)label.FontSize=compact?13:15;
            notice.MaxHeight=low?48:compact?58:72;
            log.Height=low?98:compact?130:172;
            foreach(Button button in actions.Children){
                button.FontSize=compact?14:15;
                button.Padding=compact?new Thickness(11,7,11,7):new Thickness(16,10,16,10);
                button.MinHeight=compact?36:40;
                button.Margin=new Thickness(compact?3:4);
            }
        }
        FitContent(d.Width,d.Height);
        d.SizeChanged+=(_,e)=>FitContent(e.NewSize.Width,e.NewSize.Height);
        static string Label(Cue c)=>c.Screen?"Вручную   ·   "+c.Section:Description(c.Action);
        void Refresh(){
            bool busy=active!=null,started=window!=null,finished=queue.Finished;
            totals.Text=started?$"Проверено  {queue.Verified} / {queue.Total}     ·     Пропуски  {queue.Skipped}     ·     Вручную  {queue.ManualDone} / {queue.ManualTotal}":
                $"Команд  {queue.Total}     ·     Ручных сцен  {queue.ManualTotal}     ·     "+(start==0?"С начала проекта":$"С реплики {start+1}");
            Show(setup,!started);setup.IsEnabled=!busy;Show(running,started);
            Show(pause,busy);Show(launch,!busy&&!finished&&queue.Total>0&&invalid==0);
            launch.Content=!started?"Запустить":waitingManual?"Выполнено, дальше":stopped?"Повторить шаг":"Продолжить";
            Show(again,started&&!busy);Show(save,started&&!busy);Show(skip,started&&!busy&&!finished);
            progress.Maximum=Math.Max(1,queue.Total);progress.Value=queue.Verified+queue.Skipped;
            if(finished){
                current.Text=queue.RequiredSkipped>0?"Обязательные ручные шаги пропущены · "+queue.RequiredSkipped:
                    queue.AllButtons?"Все автоматические команды проверены":"Прогон завершён";
                detail.Text=$"Пропущено команд — {queue.Skipped}, из них заблокировано — {queue.Blocked}. Ручных сцен без проверки — {queue.ManualSkipped}. Позиция чтения сохранена.";
            }else{
                current.Text=(queue.Current.Screen?"Ручная сцена":$"{queue.Number} / {queue.Total}")+"    "+Label(queue.Current);
                detail.Text=$"Реплика {queue.Index+1}    ·    "+queue.Current.Text;
            }
        }
        void Reset(){
            if(active!=null)return;
            if(window!=null)ChromeDemo.ResetForRehearsal();
            window=null;waitingManual=stopped=false;
            runFolder=DateTime.Now.ToString("yyyyMMdd-HHmmss",System.Globalization.CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N",System.Globalization.CultureInfo.InvariantCulture)[..6];
            imageError=false;
            log.Clear();scroll.ScrollToHome();start=fromHere.IsChecked==true?line:0;
            queue=new RehearsalPlan(cues,start);
            Show(manualPause,queue.ManualTotal>0);
            var tags=cues.Skip(start).Select(c=>c.Action).ToArray();
            bool needVocal=tags.Any(TakeTools.Vocal),needMusic=tags.Any(TakeTools.Instrument);
            foreach(var tag in tags.Where(RouteTag).Distinct()){
                try{needVocal|=RouteNeedsTrack(LearnedMap.Current.Lookup(tag,false)?.Trail);}
                catch(IOException){needVocal=true;}
            }
            Show(voiceBox,needVocal);Show(musicBox,needMusic);Show(trackBox,needVocal||needMusic);
            preview.Text=string.Join("\n",queue.Indices.Select(i=>$"{i+1}    {Label(cues[i])}"));
            Notice(invalid>0?diagnostics.Issue:
                queue.Total==0?(start>0?"Дальше нет команд. Сними галочку «С текущей реплики».":"Нет команд. В редакторе добавь строку @ПЕСНИ сразу после реплики «Откроем песни»."):
                "Позиция чтения и отметки дублей останутся на месте.");
            if(invalid==0&&RequiredOpener(cues,start) is {Length:>0} need)Notice(need);
            Refresh();
        }
        void Record(bool ok,string message,string blocker=""){
            var c=queue.Current;
            string number=queue.Id;
            if(blocker!="")queue.Block(blocker);
            else queue.Advance(ok,message);
            string reason=queue.LastReason;
            log.AppendText(number+(ok?"    ✓    ":"    —    ")+Label(c)+"    ·    "+queue.LastStatus+
                (reason==""||reason==queue.LastStatus?"":"    ·    "+reason)+"\r\n");
            log.ScrollToEnd();
            stopped=waitingManual=false;
        }
        void SaveReport(){
            if(active!=null)return;
            try{
                var picker=new SaveFileDialog{Filter="Текстовый отчёт|*.txt",FileName="Автопрогон-"+DateTime.Now.ToString("yyyyMMdd-HHmm",System.Globalization.CultureInfo.InvariantCulture)+".txt"};
                if(picker.ShowDialog(d)==true){
                    AtomicExport.WriteText(picker.FileName,queue.Report(includeText.IsChecked==true));
                    Notice(imageError?"Отчёт сохранён. Некоторые снимки не записались.":
                        capture.IsChecked==true?@"Отчёт сохранён. Доступные снимки ищи в %LOCALAPPDATA%\Songwriter\Sufler543\Проверки\"+runFolder:
                        "Отчёт сохранён.");
                }
            }catch(Exception e){Notice(e.Message);}
        }
        void Skip(){
            if(active!=null||queue.Finished)return;
            Record(false,"Пропущено вручную");
            Notice(queue.Finished?"":"Проверь страницу и нажми «Продолжить».");
            Refresh();
        }
        const int id=0x53F5;
        nint Key(nint h,int msg,nint key,nint flags,ref bool handled){
            if(msg==0x312&&key==id){handled=true;active?.Cancel();}
            return 0;
        }
        async void Run(){
            if(active!=null||queue.Finished||queue.Total==0||invalid!=0||closing)return;
            if(window==null&&RequiredOpener(cues,start) is {Length:>0} need){Notice(need);return;}
            if(screens.SelectedItem is not MiniSkydive.Display display||!MiniSkydive.Displays().Contains(display)){
                Notice("Открой автопрогон заново и выбери монитор Chrome.");return;
            }
            if(!MiniSkydive.Installed){Notice("Не найден MiniSkydive. Повтори установку Суфлёра.");return;}
            var h=new WindowInteropHelper(d).Handle;
            var source=HwndSource.FromHwnd(h);
            if(source==null||!RegisterHotKey(h,id,0x4000,0x77)){Notice("F8 занят. Освободи клавишу остановки и запусти снова.");return;}
            using var cancel=new CancellationTokenSource();
            var token=cancel.Token;
            active=cancel;source.AddHook(Key);
            bool attempting=false;
            try{
                Refresh();
                int dwell=speed.SelectedIndex switch{0=>450,2=>2000,_=>1000};
                if(window==null){
                    Notice("Проверяю проект и окно Chrome…");
                    string v=title.Text.Trim(),i=music.Text.Trim();
                    var rest=cues.Skip(start).ToArray();
                    string missing=await Task.Run(()=>RehearsalRequirements(rest,v,i),token);
                    if(missing!=""){Notice(missing);return;}
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    var connected=await ChromeDemo.ConnectRehearsalAsync(display.Handle,quick||Winter(project)&&start==0,rest.First(c=>c.Action!="").Action,timeout.Token);
                    token.ThrowIfCancellationRequested();
                    window=connected;trackName=v;instrumentName=i;lastDisplay=display.Handle;
                    ChromeDemo.ResetForRehearsal();scroll.ScrollToHome();
                }
                if(waitingManual){
                    queue.Page(await ChromeDemo.RehearsalPageAsync(window,token));
                    token.ThrowIfCancellationRequested();
                    Record(true,"Выполнено вручную");
                }
                if(queue.Finished){Notice("Прогон завершён.");return;}
                stopped=false;
                Notice("Отпусти мышь. F8 остановит прогон даже в Chrome.");
                Refresh();
                ChromeDemo.ForgetMenu();
                using var sight=RehearsalSight.Begin(dwell);
                using var lease=PresenterControl.Begin(h);
                long settled=PresenterControl.Revision;
                bool reassess=false;
                while(!queue.Finished){
                    token.ThrowIfCancellationRequested();
                    var c=queue.Current;
                    queue.BeginStep();
                    Refresh();
                    string blocker=queue.Blocker();
                    if(c.Screen||blocker!=""){
                        queue.Page(await ChromeDemo.RehearsalPageAsync(window,token));
                        token.ThrowIfCancellationRequested();
                        if(blocker!=""){
                            Record(false,"",blocker);continue;
                        }
                        if(queue.ManualRequired||manualPause.IsChecked==true){
                            waitingManual=true;
                            Notice(queue.Manual+". Проверь текущий экран. Можно пропустить сцену.");
                            return;
                        }
                        Record(false,"Ручная сцена");continue;
                    }
                    attempting=true;
                    var selected=TakeTools.Instrument(c.Action)?instrumentName:trackName;
                    if(settled!=PresenterControl.Revision||!PresenterControl.Ready){
                        // Wait for hardware quiet, without queuing any commands.
                        // Reconciliation below is read-only and bound to this cue.
                        sight.DropAnchor();
                        queue.Intervention();
                        log.AppendText(queue.Id+"    Ручное управление\r\n");
                        log.ScrollToEnd();
                        Notice("Ручное управление. Суфлёр проверит экран, когда ты закончишь.");
                        do{
                            settled=PresenterControl.Revision;
                            if(!PresenterControl.Ready)await Task.Delay(60,token);
                        }while(settled!=PresenterControl.Revision||!PresenterControl.Ready);
                        reassess=true;
                    }
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(TimeSpan.FromSeconds(RouteTag(c.Action)?360:60));
                    using var watch=PresenterControl.Watch(limit);
                    try{
                        limit.Token.ThrowIfCancellationRequested();
                        if(reassess||queue.Clicked){
                            Notice("Проверка состояния");
                            var decision=await ChromeDemo.ResumeCheckAsync(c.Action,selected,window,queue.Clicked,limit.Token);
                            queue.Page(await ChromeDemo.RehearsalPageAsync(window,limit.Token));
                            limit.Token.ThrowIfCancellationRequested();
                            if(decision=="done"){
                                bool byPresenter=!queue.Clicked;
                                queue.Recovered(byPresenter);
                                if(!byPresenter)queue.ConfirmClick();
                                RehearsalSight.Confirmed(c.Action,selected);
                                reassess=false;attempting=false;
                                Record(true,"Уже выполнено");
                                Notice("Цель достигнута. Повтор не нужен.");
                                continue;
                            }
                            if(decision!="ready"){
                                // A presenter typing into Chrome or currently choosing a file
                                // may pause longer than the idle interval. Never click at idle.
                                if(decision.Contains("Заверши ввод",StringComparison.OrdinalIgnoreCase)){
                                    Notice("Ручное управление. Заверши ввод и нажми за пределами поля. F8 — пауза.");
                                    while(settled==PresenterControl.Revision)await Task.Delay(100,token);
                                    continue;
                                }
                                throw new IOException(decision);
                            }
                            queue.Recovered(false);reassess=false;
                            log.AppendText(queue.Id+"    Состояние проверено. Продолжаю с текущего шага.\r\n");
                            Notice("Готов к продолжению");
                        }
                        int before=sight.Points+sight.Clicks;
                        var obs=new RehearsalObservation{Capture=capture.IsChecked==true};
                        string result;
                        try{
                            result=await ChromeDemo.RunStationAsync(c.Action,selected,window,obs,limit.Token);
                        }finally{
                            queue.Observe(obs);
                            SaveImage(obs);
                        }
                        limit.Token.ThrowIfCancellationRequested();
                        if(result==null){
                            Record(false,"Элемент недоступен");
                        }else{
                            bool moved=sight.Points+sight.Clicks>before;
                            var spec=ChromeDemo.RehearsalSpec(c.Action);
                            if(obs.Evidence==""||!obs.Already&&(!moved||spec.Type=="Клик"&&!obs.Clicked))
                                throw new IOException("Результат не подтверждён. Проверь текущий шаг.");
                            Record(true,result);
                        }
                        attempting=false;
                    }catch(Exception)when(!token.IsCancellationRequested&&settled!=PresenterControl.Revision){
                        // A new hardware event invalidated this exact attempt.
                        // The loop must re-read the page before considering a retry.
                        continue;
                    }catch(IOException issue)when(!token.IsCancellationRequested&&c.Action=="@МОИ_РАБОТЫ"&&
                        (issue.Message.StartsWith("Элемент недоступен. «Выбрать из моих работ»",StringComparison.Ordinal)||
                         issue.Message.StartsWith("Элемент недоступен. Проверь приём работ",StringComparison.Ordinal))){
                        Record(false,"Элемент недоступен");
                        attempting=false;
                    }
                }
                Notice(queue.AllButtons?"Проверка кнопок завершена. Проверь пропущенные ручные сцены.":"Открой «Отчёт» и проверь причины пропусков до записи.");

            }catch(Exception ex){
                string issue=token.IsCancellationRequested?"Остановлено вручную.":ex is OperationCanceledException?"Вышло время ожидания.":ex.Message;
                if(window!=null&&!queue.Finished){
                    stopped=attempting;
                    if(attempting||token.IsCancellationRequested||ex is OperationCanceledException)queue.Problem(issue);
                    log.AppendText("Пауза    ·    "+issue+"\r\n");log.ScrollToEnd();
                    if(RehearsalSight.NeedsSelection(queue.Current.Action)){
                        issue+=" Закрой меню в Chrome и запусти с выбора трека. Для этого выбери реплику в окне чтения.";
                    }else if(attempting&&queue.Current.Action=="@СТУДИЯ_МУЗЫКА"){
                        issue+=" Закрой сравнение, проверь фильтр «Минуса» и исходный инструментал. Если пропустишь шаг, зависимые команды будут заблокированы.";
                    }else if(attempting)issue+=" Проверь Chrome. Если клик уже прошёл, проверь результат перед повтором.";
                }
                Notice(issue);
            }finally{
                UnregisterHotKey(h,id);source.RemoveHook(Key);active=null;
                Refresh();
                if(closing)_=Dispatcher.InvokeAsync(d.Close);
            }
        }
        fromHere.Checked+=(_,_)=>Reset();fromHere.Unchecked+=(_,_)=>Reset();
        d.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=System.Windows.Input.Key.Escape)return;
            e.Handled=true;if(active!=null)active.Cancel();else d.Close();
        };
        d.Closing+=(_,e)=>{if(active!=null){e.Cancel=true;closing=true;active.Cancel();}};
        d.Closed+=(_,_)=>{if(window!=null)ChromeDemo.ResetForRehearsal();};
        Reset();
        if(layoutCheck!=null&&smoke&&(quick||sample!=null)){
            // Run the real controls through WPF layout without invoking Run or
            // connecting to Chrome. Check the entire action strip, not just
            // the window rectangle. Exercise the longest resume caption too.
            d.Show();
            void Verify(string stage,int expected){
                Refresh();d.UpdateLayout();
                var visible=actions.Children.OfType<Button>().Where(b=>b.IsVisible).ToList();
                bool Fits(Button b){
                    var at=b.TranslatePoint(new Point(0,0),page);
                    var label=new TextBlock{Text=(string)b.Content,FontFamily=b.FontFamily,FontSize=b.FontSize,FontWeight=b.FontWeight};
                    label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    return at.X>=-1&&at.Y>=-1&&at.X+b.ActualWidth<=page.ActualWidth+1&&at.Y+b.ActualHeight<=page.ActualHeight+1
                        &&b.ActualWidth>=label.DesiredSize.Width&&b.ActualHeight>=label.DesiredSize.Height;
                }
                layoutCheck(visible.Count==expected&&visible.All(Fits)&&scroll.ActualHeight>30,
                    $"rehearsal footer {stage} {d.Width:0}x{d.Height:0} buttons={visible.Count}");
            }
            foreach(var (w,h) in new[]{(792,640),(500,420)}){
                d.Width=w;d.Height=h;
                Reset();Verify("ready",2);
                if(!quick){
                    title.Text=new string('Ж',160);music.Text=new string('Я',160);
                    Verify("both tracks",2);
                    layoutCheck(voiceBox.IsVisible&&musicBox.IsVisible&&manualPause.IsVisible,"both song names and manual scenes");
                }
                window=new ChromeDemo.Binding(0,0,0);
                using var fake=new CancellationTokenSource();
                active=fake;Verify("running",2);active=null;
                Notice(new string('Я',700));
                stopped=true;Verify("interrupted",5);
                waitingManual=true;Verify("manual",5);
                while(!queue.Finished)Record(true,"Проверено");
                Verify("complete",3);
                window=null;
            }
        }
        return d;
    }
    void CheckRehearsal(Action<bool,string> check){
        int oldLine=line,oldCount=confirmed;
        var d=BuildRehearsal();
        d.Show();d.UpdateLayout();d.Close();
        check(oldLine==line&&oldCount==confirmed&&voice==null&&plan==null&&move==null,"rehearsal never arms speech or moves reading position");
        var rehearsed=Parse("Открываю.\n@СТУДИЯ_МУЗЫКА\nСлушаем.\nПокажи.\n@ВЫДЕЛИТЬ_МАСТЕРИНГ");
        check(RequiredOpener(rehearsed,0)==""&&RequiredOpener(rehearsed,1).Contains("реплики 1"),
            "rehearsal suggests exact studio opener before starting in the middle");
        static string Issue(params string[] tags)=>RequiredOpener(tags.Select(t=>new Cue{Action=t}).ToList(),0);
        check(Issue("@ГЛАВНАЯ","@ПЕСНИ","@ПОДЕЛИТЬСЯ").Contains("@ТРЕК")&&
            Issue("@ПЕСНИ","@ТРЕК","@СТОРИС").Contains("@ПОДЕЛИТЬСЯ")&&
            Issue("@ПЕСНИ","@ТРЕК","@ПОДЕЛИТЬСЯ","@СТОРИС")=="",
            "late track and format commands require their complete sequence before recording");
        check(Issue("@ТРЕК","@ЗАКРЫТЬ_МЕНЮ","@ПОДЕЛИТЬСЯ").Contains("@ТРЕК")&&
            Issue("@ТРЕК","@ПОДЕЛИТЬСЯ","@СКАЧАТЬ_НАВЕСТИ").Contains("перед @ПОДЕЛИТЬСЯ")&&
            Issue("@ТРЕК","@ПОДЕЛИТЬСЯ","@НАВЕСТИ","@СТОРИС","@ПОДАРОК").Contains("@ТРЕК"),
            "closed and replaced menus do not satisfy later commands");
        check(Issue("@ПЕСНИ","@СТУДИЯ_МУЗЫКА","@ВЫДЕЛИТЬ_ВОКАЛ").Contains("инструментала")&&
            Issue("@СТУДИЯ_ВОКАЛ","@ЗАКРЫТЬ_СТУДИЮ","@ВЫДЕЛИТЬ_БАС").Contains("@СТУДИЯ_ВОКАЛ")&&
            Issue("@СТУДИЯ_ВОКАЛ","@ВЫДЕЛИТЬ_ВОКАЛ","@ЗАКРЫТЬ_СТУДИЮ","@СТУДИЯ_МУЗЫКА","@ВЫДЕЛИТЬ_БАЛАНС")=="",
            "studio preflight honors the active song type and close");
        var original=project;
        var draft=quickText;
        var sample=BuildRehearsal(true,check);sample.Close();
        var full=BuildRehearsal(false,check,new Project{Title="Две песни",Script=
            "Открываю песню.\n@СТУДИЯ_ВОКАЛ\n## ЭКРАН | [обязательно] Сравнение\nПрослушай.\n## ГОЛОС | Продолжение\nБез вокала.\n@СТУДИЯ_МУЗЫКА"});
        full.Close();
        check(project==original&&draft==quickText&&line==oldLine&&
            Parse(CursorScript).Select(x=>x.Action).SequenceEqual(["@БЫСТРЫЙ_ДОСТУП","@ПЕСНИ","@ГЛАВНАЯ"]),"standalone cursor check preserves draft and project");
        check(RouteNeedsTrack("@ПЕСНИ>@ТРЕК>D|data")&&!RouteNeedsTrack("D|@ТРЕКИ")&&
            RehearsalRequirements([new Cue{Action="@ПЕСНИ"}],"","")=="","route prerequisites and track-free rehearsal");
    }
}
