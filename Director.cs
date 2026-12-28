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
    sealed record ShowPlan(MiniSkydive.Display Display,bool Local,string Track);
    ShowPlan plan;
    string trackName="";
    long lastDisplay;
    Button director,manual;
    TextBlock stateLabel;
    CancellationTokenSource move;
    HwndSource hook;
    const int HotkeyId=0x53F4;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd,int id);

    static string Description(string action)=>action switch {
        "@ПЕСНИ"=>"Открыть «Песни»",
        "@ТРЕК"=>"Выбрать трек",
        "@ПОДЕЛИТЬСЯ"=>"Открыть меню «Поделиться песней»",
        "@НАВЕСТИ"=>"Навести указатель без нажатия",
        _=>""
    };
    void PaintPlan(){
        if(director==null||project==null||editing||cues.Count==0)return;
        var action=cues[line].Action;
        director.Content=plan==null?"Показ в Chrome":plan.Local?"Репетиция":"Показ включён";
        manual.Visibility=plan!=null&&action!=""&&move==null?Visibility.Visible:Visibility.Collapsed;
        manual.ToolTip=Description(action);
        stateLabel.Visibility=plan==null?Visibility.Collapsed:Visibility.Visible;
        if(plan!=null){
            stateLabel.Text=(plan.Local?"Репетиция":"Показ")+"   ·   экран "+plan.Display.Name+
                (action==""?"":"   /   "+Description(action))+"    ·    F8 стоп";
            stateLabel.Foreground=plan.Local?Green:Gold;
        }
    }
    void CancelMovement(){
        var pendingMove=move;move=null;
        pendingMove?.Cancel();
    }
    void Disarm(){
        CancelMovement();plan=null;
        if(hook!=null){
            UnregisterHotKey(hook.Handle,HotkeyId);
            hook.RemoveHook(StopKey);hook=null;
        }
    }
    void Panic(){
        if(plan==null)return;
        Disarm();
        Stop();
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
        plan=next;lastDisplay=plan.Display.Handle;
        if(!plan.Local)trackName=plan.Track;
        PaintPlan();
        return true;
    }
    static void LaunchPage(MiniSkydive.Display screen){
        if(!File.Exists(MiniSkydive.Page))throw new IOException("Повтори установку. Файл репетиции не найден.");
        var paths=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
            .Select(dir=>Path.Combine(Environment.GetFolderPath(dir),"Google","Chrome","Application","chrome.exe"));
        var exe=paths.FirstOrDefault(File.Exists)??throw new IOException("Установи Google Chrome, чтобы открыть репетицию.");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var a in new[]{"--user-data-dir="+Path.Combine(Library.Folder,"RehearsalChrome"),"--no-first-run","--no-default-browser-check",
            "--disable-background-networking","--disable-sync","--disable-component-update","--force-renderer-accessibility",
            "--window-position="+(screen.X+20)+","+(screen.Y+20),"--start-maximized","--app="+new Uri(MiniSkydive.Page).AbsoluteUri})start.ArgumentList.Add(a);
        using var process=Process.Start(start)??throw new IOException("Не удалось открыть Chrome.");
    }
    void Demonstration(){
        if(project==null||editing)return;
        Stop();Disarm();PaintPlan();
        var marked=cues.Select((c,i)=>(c,i)).Where(x=>x.c.Action!="").ToList();
        var d=Dialog("Показ в Chrome   ·   Суфлёр 4",740,772);
        d.Background=Twilight;
        var layout=new DockPanel{Margin=new Thickness(20,18,20,18)};
        d.Content=layout;
        var area=new StackPanel();
        void Add(UIElement e)=>area.Children.Add(e);
        var screens=MiniSkydive.Displays();
        var here=(long)MiniSkydive.MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        var initial=screens.Find(s=>s.Handle==lastDisplay)??screens.Find(s=>s.Handle!=here)??screens.FirstOrDefault();
        var displays=new ComboBox{ItemsSource=screens,SelectedItem=initial,FontSize=16,Padding=new Thickness(10),Margin=new Thickness(4,4,4,10)};
        var sample=new RadioButton{GroupName="mode",Content="Репетиция",IsChecked=true,Margin=new Thickness(6,8,20,8),FontSize=17,FontWeight=FontWeights.Bold,Foreground=Green};
        var live=new RadioButton{GroupName="mode",Content="Мой Сонграйтер",Margin=new Thickness(6,8,4,8),FontSize=17,FontWeight=FontWeights.Bold,Foreground=Gold};
        var trackBox=Input(trackName);trackBox.MaxLength=100;
        var help=T("",14,Muted);
        var alert=T("",14,Gold,true);
        var real=Stack(T("Название трека в твоём списке",14,Muted),trackBox);
        var local=Stack(T("В Chrome откроется учебная страница с треком «Зимний вечер». Вход в аккаунт и запись экрана не нужны.",15,Muted));
        var fromHere=new CheckBox{Content="Начать с первой реплики показа",IsChecked=marked.Count>0&&cues[line].Action=="",FontSize=15,Foreground=Paper,Margin=new Thickness(5,10,0,5)};
        void CloseOff(){d.Close();}
        void Start(){
            if(displays.SelectedItem is not MiniSkydive.Display chosen||!MiniSkydive.Displays().Contains(chosen)){
                alert.Text="Список экранов изменился. Закрой и снова открой настройки показа.";return;
            }
            if(!MiniSkydive.Installed){alert.Text="Переустанови Суфлёр 4. Модуль MiniSkydive отсутствует.";return;}
            bool practice=sample.IsChecked==true;
            string trackTitle=practice?"Зимний вечер":trackBox.Text.Trim();
            if(trackTitle==""){alert.Text="Укажи точное название трека для показа.";return;}
            if(!practice&&MessageBox.Show(d,$"Разрешить переходы на easysong.ru в Chrome на мониторе {chosen.Name}?\n\nТрек «{trackTitle}».\nКоманд в проекте — {marked.Count}.\n\nF8 отключает показ. Запуск и остановка записи остаются в FocuSee.","Подтвердить показ",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{
                if(!Enable(new ShowPlan(chosen,practice,trackTitle))){alert.Text="F8 занята. Освободи клавишу аварийной остановки и повтори.";return;}
                if(practice)LaunchPage(chosen);
                if(fromHere.IsChecked==true)Jump(marked[0].i);
                else if(cues[line].Action!="")Jump(line);
                feedback.Text="Проверь монитор "+chosen.Name+". Нажми «По голосу» и отпусти мышь.";
                d.DialogResult=true;
            }catch(Exception ex){Disarm();PaintPlan();alert.Text=ex.Message;}
        }
        var run=B("Открыть репетицию",Start,true);
        void Mode(){
            bool isLive=live.IsChecked==true;
            real.Visibility=isLive?Visibility.Visible:Visibility.Collapsed;
            local.Visibility=isLive?Visibility.Collapsed:Visibility.Visible;
            help.Text=isLive?"Открой главную страницу easysong.ru/webapp/ в Chrome. Покажи только нужное окно. Запись запускай отдельно в FocuSee.":"Проверь окно на выбранном мониторе. Если нужно, перенеси его туда сочетанием Win + Shift + ← или →.";
            run.Content=isLive?"Включить показ":"Открыть репетицию";
            alert.Text="";
        }
        sample.Checked+=(_,_)=>Mode();live.Checked+=(_,_)=>Mode();Mode();
        Put(layout,Stack(Capsule("MINISKYDIVE   /   ЛОКАЛЬНО",Green,Paint("#3534988F")),T("Показ по репликам",28,Paper,true)));
        if(marked.Count==0){
            Put(layout,Stack(T("В этом проекте пока нет команд",19,Gold,true),
                T("В редакторе поставь метку отдельной строкой сразу после нужной реплики. В «Инструкции для GPT» есть все четыре метки.",16,Muted),
                Card(Stack(T("Открываю мою музыку.",19,Paper),T("@ПЕСНИ",16,Green,true))),
                Row(B("К чтению",CloseOff),B("Открыть пробный проект",()=>{d.Close();Dispatcher.InvokeAsync(Sample);},true))));
        }else{
            Put(layout,Stack(alert,Row(run,B("Без управления",CloseOff))),Dock.Bottom);
            Add(Card(Stack(Row(sample,live),local,real,T("Экран для Chrome",14,Gold,true),displays,help),13));
            var stepList=new StackPanel();
            foreach(var (cue,i) in marked.Take(40)){
                var item=new DockPanel();
                Put(item,T(Description(cue.Action),14,Gold,true),Dock.Right);
                var label=T($"{i+1}   {cue.Text}",14);label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
                Put(item,label);stepList.Children.Add(item);
            }
            if(marked.Count>40)stepList.Children.Add(T("Остальные метки видны в редакторе проекта.",13,Muted));
            Add(Card(Stack(T("Действия после реплик   /   "+marked.Count,16,Green,true),
                new ScrollViewer{MaxHeight=114,Content=stepList,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},fromHere),13));
            Add(T("После каждой отмеченной фразы дай указателю закончить движение. Читай дальше, когда появится «Слушаю». F8 остановит показ из любого окна.",14,Muted));
            Put(layout,new ScrollViewer{Content=area,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        }
        d.ShowDialog();
    }

    // A manual jump never executes a command. Only a final match at a boundary
    // or the dedicated manual control can start one operation at a time.
    bool EndOfCommand(bool final)=>plan!=null&&final&&limit>first&&confirmed==tokens.Length&&cues[limit-1].Action!="";
    async void RunStep(bool resume){
        if(plan==null||project==null||move!=null||cues[line].Action=="")return;
        int current=line;
        var cue=cues[current];
        var sessionPlan=plan;
        Stop();
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(18));
        move=cts;PaintPlan();
        go.Content="Остановить";
        status.Text=stageStatus.Text="MiniSkydive   ·   "+Description(cue.Action);
        feedback.Text="Отпусти мышь. F8 остановит показ.";
        try{
            if(!MiniSkydive.Displays().Contains(sessionPlan.Display))
                throw new IOException("Изменилось расположение мониторов. Открой «Показ в Chrome» ещё раз.");
            string result=await ChromeDemo.RunAsync(cue.Action,sessionPlan.Track,sessionPlan.Display.Handle,sessionPlan.Local,MiniSkydive.AimAsync,cts.Token);
            if(move!=cts||plan!=sessionPlan)return;
            cts.Token.ThrowIfCancellationRequested();
            move=null;
            if(current+1<cues.Count){
                Jump(current+1);
                if(resume&&!cues[line].Screen)ToggleMic();
                else feedback.Text=result;
            }else{
                Disarm();PaintPlan();complete=true;go.Content="Ещё раз";
                status.Text=stageStatus.Text="Показ завершён";feedback.Text=result;
            }
        }catch(Exception e){
            if(move!=cts||plan!=sessionPlan)return;
            move=null;
            Jump(current);
            var reason=e is OperationCanceledException?"Время ожидания вышло. Проверь окно Chrome.":e.Message;
            status.Text="Показ на паузе";
            feedback.ToolTip=feedback.Text=reason+"  ·  → пропустить";
            stageStatus.Text="Пауза   ·   "+reason;
            if(!full)tip.Text=reason+"   ·   Нажми → после ручного перехода или повтори реплику.";
            tip.Visibility=Visibility.Visible;
        }
    }
    void CheckDirector(Action<bool,string> check){
        Read(new Project{Script=DemoScript,Title="Проверка показа"});
        BeginWindow(0);
        check(limit==3&&!EndOfCommand(true),"automation defaults off even for a marked script");
        plan=new ShowPlan(new MiniSkydive.Display(1,"2",-1920,0,1920,1080,false),true,"Зимний вечер");
        foreach(int i in Enumerable.Range(0,3)){
            Jump(i);BeginWindow(0);
            check(limit==i+1&&tokens.Length==MatchRu.Words(cues[i].Text).Length,"command bounds "+i);
            string phrase=string.Join(' ',tokens.Select(MatchRu.Say));
            ApplySpeech(phrase,false);
            check(!EndOfCommand(false)&&confirmed==0&&move==null,"partial cannot fire command "+i);
            ApplySpeech(phrase,true);
            check(EndOfCommand(true)&&move==null,"complete match at boundary "+i);
        }
        Jump(3);check(move==null&&cues[line].Screen,"manual navigation never clicks");
        Panic();check(plan==null&&move==null,"emergency disarms");
        check(MiniSkydive.Installed&&File.Exists(MiniSkydive.Page),"installed pointer and rehearsal");
    }
}
