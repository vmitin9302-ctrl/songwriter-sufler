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
    static string RehearsalRequirements(Cue[] remaining,string vocal,string instrumental){
        var required=remaining.ToList();
        foreach(var tag in remaining.Select(c=>c.Action).Where(RouteTag).Distinct()){
            var route=LearnedMap.Current.Lookup(tag,true);
            if(route==null)return "В карте нет маршрута. Обнови метку "+tag;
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
    Window BuildRehearsal(bool quick=false,Action<bool,string> layoutCheck=null){
        // The short built-in test must never overwrite an unsaved script,
        // create a project, or move the current project's reading position.
        var project=quick?new Project{Title="Проверка курсора   ·   Одно наведение и два клика",Script=CursorScript}:this.project;
        var cues=quick?Parse(CursorScript):this.cues;
        var line=quick?0:this.line;
        var d=Dialog("Автопрогон   /   Суфлёр 5.2",792,794);
        d.Background=Twilight;
        var page=new DockPanel{Margin=new Thickness(20,14,20,16),UseLayoutRounding=true};
        d.Content=page;
        var monitors=MiniSkydive.Displays();
        var here=(long)MiniSkydive.MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        var initial=monitors.Find(m=>m.Handle==lastDisplay)??monitors.Find(m=>m.Handle!=here)??monitors.FirstOrDefault();
        var screens=new ComboBox{ItemsSource=monitors,SelectedItem=initial,Padding=new Thickness(9),FontSize=16,Margin=new Thickness(4)};
        var speed=new ComboBox{ItemsSource=new[]{"Быстро    ·    0,45 с","Обычно    ·    1 с","Подробно    ·    2 с"},SelectedIndex=quick?2:1,FontSize=16,Padding=new Thickness(9),Margin=new Thickness(4)};
        var title=Input(trackName);var music=Input(instrumentName);
        var voiceBox=Stack(T("Песня с вокалом",14,Paper,true),title);
        var musicBox=Stack(T("Инструментал",14,Paper,true),music);
        var trackBox=Stack(T("Точные названия из «Песен»",16,Gold,true),voiceBox,musicBox,
            T("Студия может подготовить бесплатный фрагмент. Прослушивание и заказ обработки остаются за тобой.",13,Muted));
        var manualPause=new CheckBox{Content="Останавливаться на ручных сценах",Foreground=Paper,FontSize=15,Margin=new Thickness(6,10,6,6)};
        var fromHere=new CheckBox{Content=$"С текущей реплики  ·  {line+1}",Foreground=Paper,FontSize=15,Margin=new Thickness(6,10,6,6),Visibility=line>0?Visibility.Visible:Visibility.Collapsed};
        var totals=T("",15,Green,true);
        var info=T("",14,Gold,true);
        var current=T("",23,Paper,true);
        var detail=T("",15,Muted);
        var progress=new ProgressBar{Height=6,Minimum=0,Margin=new Thickness(4,9,4,9),Foreground=Green,Background=Soft,BorderThickness=new Thickness(0)};
        var log=Input("",true);log.IsReadOnly=true;log.FontSize=14;log.Height=172;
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
            Row(fromHere,manualPause),trackBox),13),
            Card(Stack(T("Сохрани черновики и отпусти мышь",16,Gold,true),
            T(quick?"Открой главную страницу Сонграйтера. Сначала курсор укажет на заголовок «Быстрый доступ». Затем он нажмёт «Песни» и «Главная».":"Суфлёр действительно нажимает кнопки в Chrome. При выходе из редактора несохранённые изменения могут пропасть. Для полного обзора начни с главной.",14,Muted),details),13));
        var running=Stack(Card(Stack(current,detail,progress),16),T("Ход проверки",15,Muted,true),log);
        var scroll=new ScrollViewer{Content=Stack(setup,running),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var heading=T("Автопрогон",25,Paper,true);
        var caption=T(project.Title,15,Muted);
        caption.TextWrapping=TextWrapping.NoWrap;caption.TextTrimming=TextTrimming.CharacterEllipsis;caption.ToolTip=project.Title;
        var legend=Row(T("◯   Наведение",15,Paint("#45E3CA"),true),T("◯   Перед нажатием",15,Paint("#FFBD53"),true),T("F8   Пауза",15,Paper,true));
        var header=Stack(Row(heading,T("БЕЗ МИКРОФОНА",12,Green,true)),caption,legend,totals);
        int invalid=TakeTools.InvalidTags(project.Script,cues);
        int start=0;
        RehearsalPlan queue=null;
        ChromeDemo.Binding window=null;
        CancellationTokenSource active=null;
        bool closing=false,waitingManual=false,stopped=false;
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
                current.Text=queue.AllButtons?"Все команды проверены":"Прогон завершён";
                detail.Text=$"Пропущено команд — {queue.Skipped}. Пропущено ручных сцен — {queue.ManualSkipped}. Позиция чтения сохранена.";
            }else{
                current.Text=(queue.Current.Screen?"Ручная сцена":$"{queue.Number} / {queue.Total}")+"    "+Label(queue.Current);
                detail.Text=$"Реплика {queue.Index+1}    ·    "+queue.Current.Text;
            }
        }
        void Reset(){
            if(active!=null)return;
            if(window!=null)ChromeDemo.ResetForRehearsal();
            window=null;waitingManual=stopped=false;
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
            Notice(invalid>0?$"Проверь строки с @ в редакторе. Не удалось привязать меток — {invalid}.":
                queue.Total==0?(start>0?"Дальше нет команд. Сними галочку «С текущей реплики».":"Нет команд. В редакторе добавь строку @ПЕСНИ сразу после реплики «Откроем песни»."):
                "Позиция чтения и отметки дублей останутся на месте.");
            Refresh();
        }
        void Record(bool ok,string message){
            var c=queue.Current;
            log.AppendText((c.Screen?"Р":queue.Number.ToString("000"))+(ok?"    ✓    ":"    —    ")+Label(c)+"    ·    "+message+"\r\n");
            log.ScrollToEnd();queue.Advance(ok,message);
            stopped=waitingManual=false;
        }
        void SaveReport(){
            if(active!=null)return;
            try{
                var picker=new SaveFileDialog{Filter="Текстовый отчёт|*.txt",FileName="Автопрогон-"+DateTime.Now.ToString("yyyyMMdd-HHmm")+".txt"};
                if(picker.ShowDialog(d)==true)File.WriteAllText(picker.FileName,queue.Report(),new UTF8Encoding(true));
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
                if(waitingManual)Record(true,"Выполнено вручную");
                if(queue.Finished){Notice("Прогон завершён.");return;}
                stopped=false;
                Notice("Отпусти мышь. F8 остановит прогон даже в Chrome.");
                Refresh();
                await ChromeDemo.QuietDelay(420,window,token);
                using var sight=RehearsalSight.Begin(dwell);
                while(!queue.Finished){
                    token.ThrowIfCancellationRequested();
                    var c=queue.Current;
                    Refresh();
                    if(c.Screen){
                        if(manualPause.IsChecked==true){
                            waitingManual=true;Notice("Выполни действие вручную или пропусти сцену.");return;
                        }
                        Record(false,"Ручная сцена");continue;
                    }
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(TimeSpan.FromSeconds(RouteTag(c.Action)?360:60));
                    var selected=TakeTools.Instrument(c.Action)?instrumentName:trackName;
                    int before=sight.Points+sight.Clicks;
                    attempting=true;
                    var result=await ChromeDemo.RunStationAsync(c.Action,selected,window,limit.Token);
                    attempting=false;
                    bool moved=sight.Points+sight.Clicks>before;
                    Record(result!=null&&moved,result==null?"Нет элемента в этом аккаунте":moved?"Проверено":result);
                    Refresh();
                    if(!queue.Finished)await ChromeDemo.QuietDelay(350,window,token);
                }
                Notice("Можно закрыть окно и начать чтение. Для нового прогона вернись к настройкам.");
            }catch(Exception ex){
                string issue=token.IsCancellationRequested?"Остановлено вручную.":ex is OperationCanceledException?"Вышло время ожидания.":ex.Message;
                if(window!=null&&!queue.Finished){
                    stopped=attempting;
                    if(attempting)queue.Problem(issue);
                    log.AppendText("Пауза    ·    "+issue+"\r\n");log.ScrollToEnd();
                    if(RehearsalSight.NeedsSelection(queue.Current.Action)){
                        issue+=" Закрой меню в Chrome и запусти с выбора трека. Для этого выбери реплику в окне чтения.";
                    }else if(attempting)issue+=" Проверь Chrome. Если клик уже прошёл, пропусти шаг.";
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
        if(layoutCheck!=null&&smoke&&quick){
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
        var original=project;
        var draft=quickText;
        var sample=BuildRehearsal(true,check);sample.Close();
        check(project==original&&draft==quickText&&line==oldLine&&
            Parse(CursorScript).Select(x=>x.Action).SequenceEqual(["@БЫСТРЫЙ_ДОСТУП","@ПЕСНИ","@ГЛАВНАЯ"]),"standalone cursor check preserves draft and project");
        check(RouteNeedsTrack("@ПЕСНИ>@ТРЕК>D|data")&&!RouteNeedsTrack("D|@ТРЕКИ")&&
            RehearsalRequirements([new Cue{Action="@ПЕСНИ"}],"","")=="","route prerequisites and track-free rehearsal");
    }
}
