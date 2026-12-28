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
Здесь находится моя артист-страница.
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
    Window BuildRehearsal(bool quick=false){
        // The short built-in test must never overwrite an unsaved script,
        // create a project, or move the current project's reading position.
        var project=quick?new Project{Title="Проверка курсора   ·   Одно наведение и два клика",Script=CursorScript}:this.project;
        var cues=quick?Parse(CursorScript):this.cues;
        var line=quick?0:this.line;
        var d=Dialog("Автопрогон   /   Суфлёр 5.1",792,794);
        d.Background=Twilight;
        var page=new DockPanel{Margin=new Thickness(20,14,20,16)};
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
        var setup=Stack(Card(Stack(T("Экран с Chrome",16,Paper,true),screens,
            T("Открой Сонграйтер в Chrome на экране, который обычно записывает FocuSee. Суфлёр оставь на другом. Запись включать не нужно.",14,Muted),
            T("Пауза на цели",16,Paper,true),speed,Row(fromHere,manualPause),trackBox),13),
            Card(Stack(T("Сохрани черновики и отпусти мышь",16,Gold,true),
            T(quick?"Открой главную страницу Сонграйтера. Сначала курсор укажет на «Моя артист-страница». Затем он нажмёт «Песни» и «Главная».":"Суфлёр действительно нажимает кнопки в Chrome. При выходе из редактора несохранённые изменения могут пропасть. Для полного обзора начни с главной.",14,Muted),details),13));
        var running=Stack(Card(Stack(current,detail,progress),16),T("Ход проверки",15,Muted,true),log);
        var scroll=new ScrollViewer{Content=Stack(setup,running),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Put(page,Stack(Row(T("Автопрогон",25,Paper,true),T("БЕЗ МИКРОФОНА",12,Green,true)),
            T(project.Title,15,Muted),Row(T("◯   Наведение",15,Paint("#45E3CA"),true),T("◯   Перед нажатием",15,Paint("#FFBD53"),true),T("F8   Пауза",15,Paper,true)),totals));
        int invalid=TakeTools.InvalidTags(project.Script,cues);
        int start=0;
        RehearsalPlan queue=null;
        ChromeDemo.Binding window=null;
        CancellationTokenSource active=null;
        bool closing=false,waitingManual=false,stopped=false;
        Button launch=null,pause=null,skip=null,again=null,save=null;
        launch=B("Запустить",Run,true);
        pause=B("Пауза   F8",()=>active?.Cancel(),true);
        skip=B("Пропустить",Skip);
        again=B("К настройкам",Reset);
        save=B("Отчёт",SaveReport);
        var close=B("Закрыть",d.Close);
        Put(page,Stack(info,Row(launch,pause,skip,again,save,close)),Dock.Bottom);
        Put(page,scroll);
        static void Show(UIElement e,bool yes)=>e.Visibility=yes?Visibility.Visible:Visibility.Collapsed;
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
            var tags=cues.Skip(start).Select(c=>c.Action).ToArray();
            bool needVocal=tags.Any(TakeTools.Vocal),needMusic=tags.Any(TakeTools.Instrument);
            foreach(var tag in tags.Where(RouteTag).Distinct()){
                try{needVocal|=RouteNeedsTrack(LearnedMap.Current.Lookup(tag,false)?.Trail);}
                catch(IOException){needVocal=true;}
            }
            Show(voiceBox,needVocal);Show(musicBox,needMusic);Show(trackBox,needVocal||needMusic);
            preview.Text=string.Join("\n",queue.Indices.Select(i=>$"{i+1}    {Label(cues[i])}"));
            info.Text=invalid>0?$"Проверь строки с @ в редакторе. Не удалось привязать меток — {invalid}.":
                queue.Total==0?(start>0?"Дальше нет команд. Сними галочку «С текущей реплики».":"Нет команд. В редакторе добавь строку @ПЕСНИ сразу после реплики «Откроем песни»."):
                "Позиция чтения и отметки дублей останутся на месте.";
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
            }catch(Exception e){info.Text=e.Message;}
        }
        void Skip(){
            if(active!=null||queue.Finished)return;
            Record(false,"Пропущено вручную");
            info.Text=queue.Finished?"":"Проверь страницу и нажми «Продолжить».";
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
                info.Text="Открой автопрогон заново и выбери монитор Chrome.";return;
            }
            if(!MiniSkydive.Installed){info.Text="Не найден MiniSkydive. Повтори установку Суфлёра.";return;}
            var h=new WindowInteropHelper(d).Handle;
            var source=HwndSource.FromHwnd(h);
            if(source==null||!RegisterHotKey(h,id,0x4000,0x77)){info.Text="F8 занят. Освободи клавишу остановки и запусти снова.";return;}
            using var cancel=new CancellationTokenSource();
            var token=cancel.Token;
            active=cancel;source.AddHook(Key);
            bool attempting=false;
            try{
                Refresh();
                int dwell=speed.SelectedIndex switch{0=>450,2=>2000,_=>1000};
                if(window==null){
                    info.Text="Проверяю проект и окно Chrome…";
                    string v=title.Text.Trim(),i=music.Text.Trim();
                    var rest=cues.Skip(start).ToArray();
                    string missing=await Task.Run(()=>RehearsalRequirements(rest,v,i),token);
                    if(missing!=""){info.Text=missing;return;}
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(12));
                    var connected=await ChromeDemo.ConnectRehearsalAsync(display.Handle,quick||Winter(project)&&start==0,rest.First(c=>c.Action!="").Action,timeout.Token);
                    token.ThrowIfCancellationRequested();
                    window=connected;trackName=v;instrumentName=i;lastDisplay=display.Handle;
                    ChromeDemo.ResetForRehearsal();scroll.ScrollToHome();
                }
                if(waitingManual)Record(true,"Выполнено вручную");
                if(queue.Finished){info.Text="Прогон завершён.";return;}
                stopped=false;
                info.Text="Отпусти мышь. F8 остановит прогон даже в Chrome.";
                Refresh();
                await ChromeDemo.QuietDelay(420,window,token);
                using var sight=RehearsalSight.Begin(dwell);
                while(!queue.Finished){
                    token.ThrowIfCancellationRequested();
                    var c=queue.Current;
                    Refresh();
                    if(c.Screen){
                        if(manualPause.IsChecked==true){
                            waitingManual=true;info.Text="Выполни действие вручную или пропусти сцену.";return;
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
                info.Text="Можно закрыть окно и начать чтение. Для нового прогона вернись к настройкам.";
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
                info.Text=issue;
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
        return d;
    }
    void CheckRehearsal(Action<bool,string> check){
        int oldLine=line,oldCount=confirmed;
        var d=BuildRehearsal();
        d.Show();d.UpdateLayout();d.Close();
        check(oldLine==line&&oldCount==confirmed&&voice==null&&plan==null&&move==null,"rehearsal never arms speech or moves reading position");
        var original=project;
        var draft=quickText;
        var sample=BuildRehearsal(true);sample.Show();sample.UpdateLayout();sample.Close();
        check(project==original&&draft==quickText&&line==oldLine&&
            Parse(CursorScript).Select(x=>x.Action).SequenceEqual(["@БЫСТРЫЙ_ДОСТУП","@ПЕСНИ","@ГЛАВНАЯ"]),"standalone cursor check preserves draft and project");
        check(RouteNeedsTrack("@ПЕСНИ>@ТРЕК>D|data")&&!RouteNeedsTrack("D|@ТРЕКИ")&&
            RehearsalRequirements([new Cue{Action="@ПЕСНИ"}],"","")=="","route prerequisites and track-free rehearsal");
    }
}
