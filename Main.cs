using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using System.IO;
using System.Text.Json;
using System.Text;
using Microsoft.Win32;
using W=System.Windows;
using static Studio.TextTools;
using System.Linq;
namespace Studio;
sealed partial class AppWindow:Window,IDisposable {
    static readonly string[] MarkModes=["Скрывать","Закрашивать","Зачёркивать"];
    static readonly string[] FadeSpeeds=["Быстро","Плавно","Медленно"];
    bool disposed;
    public void Dispose(){
        if(disposed)return;
        VerifyAccess();
        disposed=true;
        saveDelay.Stop();
        draftDelay.Stop();
        // Dispose must also run when Application.Run exits exceptionally.
        try{Disarm();}
        finally{
            try{Stop();}
            finally{EndReader();}
        }
    }
    static readonly SolidColorBrush Ink=Paint("#101116"),Panel=Paint("#1a1d24"),Muted=Paint("#AEB5C5"),Gold=Paint("#F3CA87"),Paper=Paint("#f5f4f0"),Soft=Paint("#282C35"),Green=Paint("#94dbb3");
    static SolidColorBrush Paint(string color){
        var b=(SolidColorBrush)new BrushConverter().ConvertFromString(color);b.Freeze();return b;
    }
    readonly Library db;
    readonly bool smoke;
    Project project;
    List<Cue> cues=new();
    readonly List<TextBlock> words=new();
    string[] tokens=Array.Empty<string>();
    int line,basis,confirmed,pending,stable;
    Voice voice;
    bool full,mirror,ready,complete,probe,editing;
    WindowState saved;
    TextBlock status,tip,index,header,feedback;
    ProgressBar meter;
    Button go,done;
    DockPanel root;
    FrameworkElement nav,scriptHead;
    ListBox list;
    TextBox nameField,scriptField,query;
    ComboBox devices;
    readonly DispatcherTimer saveDelay=new(){Interval=TimeSpan.FromMilliseconds(400)};
    static FontFamily StudioFont=>new(new Uri("pack://application:,,,/"),"./Fonts/#Manrope");
    static TextBlock T(string s,double size=15,Brush brush=null,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=brush??Paper,FontWeight=bold?FontWeights.Bold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,5,6,5)};
    }
    static Button B(string title,Action act,bool primary=false,string hint=null){
        var b=new Button{Content=title,HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(16,10,16,10),Margin=new Thickness(4),MinHeight=40,Background=primary?ActionSurface:ButtonSurface,Foreground=primary?Ink:Paper,BorderThickness=new Thickness(0),FontWeight=FontWeights.Bold,Cursor=Cursors.Hand,FontSize=15,ToolTip=hint};
        var bd=new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.CornerRadiusProperty,new CornerRadius(15));
        bd.SetValue(Border.BorderBrushProperty,Rim);
        bd.SetValue(Border.BorderThicknessProperty,new Thickness(1));
        bd.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var ct=new FrameworkElementFactory(typeof(ContentPresenter));
        ct.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        ct.SetValue(FrameworkElement.HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        bd.AppendChild(ct);
        b.Template=new ControlTemplate(typeof(Button)){VisualTree=bd};
        if(!string.IsNullOrWhiteSpace(title))
            AutomationProperties.SetName(b,title is "•••" or "‹" or "›" or "↻" or "⛶"?hint??title:title);
        ButtonMotion(b,primary);
        b.Click+=(_,_)=>act();
        return b;
    }
    static TControl Named<TControl>(TControl control,string caption) where TControl:FrameworkElement{
        AutomationProperties.SetName(control,caption);
        return control;
    }
    // Materialize cards only when a row enters the viewport. Recycling must also
    // release button handlers that point at the previous project.
    sealed class ProjectList(Func<Project,FrameworkElement> card):ListBox {
        protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
            base.PrepareContainerForItemOverride(element,item);
            if(element is ListBoxItem row&&item is Project p){
                row.Background=Brushes.Transparent;row.BorderThickness=new Thickness(0);
                row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                row.Padding=new Thickness(0);row.Content=card(p);row.Focusable=false;
                AutomationProperties.SetName(row,p.Title);
            }
        }
        protected override void ClearContainerForItemOverride(DependencyObject element,object item){
            if(element is ListBoxItem row)row.ClearValue(ContentControl.ContentProperty);
            base.ClearContainerForItemOverride(element,item);
        }
    }
    static TextBox Input(string text,bool multi=false){
        return new TextBox{Text=text,AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,Background=Ink,Foreground=Paper,CaretBrush=Gold,BorderBrush=Soft,SelectionBrush=Paint("#a97340"),Padding=new Thickness(14,11,14,11),FontSize=multi?18:16,Margin=new Thickness(4),MaxLength=multi?150000:160};
    }
    static StackPanel Stack(params UIElement[] items){var p=new StackPanel();foreach(var c in items)p.Children.Add(c);return p;}
    static WrapPanel Row(params UIElement[] items){var p=new WrapPanel();foreach(var c in items)p.Children.Add(c);return p;}
    static Border Card(UIElement e,double padding=18)=>new Border{BorderThickness=new Thickness(1),BorderBrush=Rim,Background=Frost,CornerRadius=new CornerRadius(24),Padding=new Thickness(padding),Child=e,Margin=new Thickness(5)};
    static void Put(DockPanel p,UIElement el,Dock dock=Dock.Top){DockPanel.SetDock(el,dock);p.Children.Add(el);}
    static DockPanel Bar(string title,params UIElement[] children){
        var bar=new DockPanel{Margin=new Thickness(0,0,0,16)};
        var label=T(title,21,Gold,true);label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;
        Put(bar,Row(children),Dock.Right);Put(bar,label);return bar;
    }
    void Note(string s)=>MessageBox.Show(this,s,"Суфлёр",MessageBoxButton.OK,MessageBoxImage.Information);
    bool Ask(string s)=>MessageBox.Show(this,s,"Суфлёр",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    AppWindow(Library data,bool test=false){
        db=data;smoke=test;PresenterControl.QuietMs=data.PresenterQuietMs;Title="Суфлёр   /   Сонграйтер     ·     5.4.1";Width=1220;Height=845;
        MinWidth=850;MinHeight=570;Background=Ink;Foreground=Paper;FontFamily=StudioFont;UseLayoutRounding=true;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        WindowFit.Attach(this);
        try{MatchRu.Configure(db.Pronunciation);}catch(ArgumentException){MatchRu.Configure("");Loaded+=(_,_)=>Note("Проверь словарь произношения в настройках.");}
        if(!smoke)quickText=Library.LoadQuick();
        draftDelay.Tick+=(_,_)=>Draft();
        saveDelay.Tick+=async (_,_)=>{
            saveDelay.Stop();
            var active=project;
            if(smoke||active==null)return;
            try{await db.SaveProgress(active);}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){
                if(active==project&&feedback!=null)feedback.Text="Не удалось сохранить позицию. Проверь свободное место на диске.";
            }
        };
        Closing+=(_,e)=>{EndReader();Disarm();Stop();if((!Draft()||!Save())&&!Ask("Закрыть без сохранения последних изменений?"))e.Cancel=true;};
        Closed+=(_,_)=>Dispose();
        PreviewKeyDown+=KeyDownApp;
        Home();
    }
    bool Save(){
        saveDelay.Stop();
        if(smoke)return true;
        try{db.Save();return true;}catch(Exception e){Note("Не удалось сохранить библиотеку. Скачай копию в JSON.\n"+e.Message);return false;}
    }
    void Delay(){if(!saveDelay.IsEnabled)saveDelay.Start();}
    readonly DispatcherTimer draftDelay=new(){Interval=TimeSpan.FromMilliseconds(500)};
    string quickText="";
    bool dirtyDraft,fromDraft;
    void QueueDraft(){
        if(smoke)return;
        dirtyDraft=true;
        if(!draftDelay.IsEnabled)draftDelay.Start();
    }
    bool Draft(){
        draftDelay.Stop();
        if(smoke||!dirtyDraft)return true;
        try{
            if(editing){
                var d=new Project{Title=nameField.Text,Script=scriptField.Text};
                if(!fromDraft&&Library.LoadDraft() is Project prev&&(prev.Title!=d.Title||prev.Script!=d.Script)){
                    if(prev.Title!=""||prev.Script!=""){
                        prev.Title=Unique(string.IsNullOrWhiteSpace(prev.Title)?"Черновик":prev.Title+" · черновик",null);
                        db.Projects.Add(prev);
                        if(!Save()){db.Projects.Remove(prev);return false;}
                    }
                }
                fromDraft=true;
                Library.SaveDraft(d);
            }else if(project==null)Library.SaveQuick(quickText);
            dirtyDraft=false;return true;
        }catch(Exception e){Note("Не удалось сохранить черновик.\n"+e.Message);return false;}
    }
    void Home(){
        EndReader();Disarm();Stop();if(full)ToggleFocus();Background=Twilight;
        if(project!=null)Save();
        project=null;editing=false;
        root=new DockPanel{Margin=new Thickness(30,22,30,19)};
        var brand=Stack(T("СОНГРАЙТЕР   /   СУФЛЁР",18,Gold,true),T("СТУДИЯ     5.4.1",11,Muted,true));
        var top=new DockPanel{Margin=new Thickness(3,0,3,16)};
        Put(top,Row(B("＋ Новый проект",()=>Edit(null),true),B("Микрофон",()=>Settings(true)),B("Настройки",()=>Settings(false))),Dock.Right);
        Put(top,brand);Put(root,top);
        var center=new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.04,GridUnitType.Star)});
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var left=new DockPanel();
        Put(left,T("Быстрый старт",26,Paper,true));
        var box=Named(Input(quickText,true),"Сценарий для быстрого старта");box.FontSize=19;
        box.ToolTip="Вставь текст помощника или открой файл со сценарием";
        var draft=smoke?null:Library.LoadDraft();
        if(draft!=null&&(!string.IsNullOrWhiteSpace(draft.Script)||!string.IsNullOrWhiteSpace(draft.Title)))
            Put(left,B("Продолжить несохранённый текст",()=>Edit(null,draft.Script,draft.Title,true)));
        Put(left,T("Вставь текст от GPT или открой файл со сценарием.",14,Muted));
        box.TextChanged+=(_,_)=>{quickText=box.Text;QueueDraft();};
        Put(left,Stack(Row(B("Вставить",()=>box.Paste()),B("Файл",()=>LoadText(box)),B("Пример",()=>{if(box.Text==""||Ask("Заменить введённый текст примером?"))box.Text=Example;})),
            Row(B("Создать и читать",()=>{if(string.IsNullOrWhiteSpace(box.Text)){Edit(null);return;}Create(null,TextTools.Title(box.Text),box.Text,true);},true),B("Инструкция для GPT",ShowPrompt))),Dock.Bottom);
        Put(left,box);
        var right=new DockPanel();
        var head=new DockPanel();Put(head,T(db.Projects.Count.ToString("00",System.Globalization.CultureInfo.InvariantCulture),18,Gold,true),Dock.Right);
        Put(head,T("Мои проекты",26,Paper,true));Put(right,head);Put(right,LivePanel());
        query=Named(Input(""),"Поиск проектов по названию");query.ToolTip="Поиск по названию";
        if(db.Projects.Count>=4){Put(right,T("Поиск по названию",13,Muted));Put(right,query);}
        Put(right,Row(B("Скачать архив",Backup,false,"Сохранённые проекты, позиции и снятые разделы. Карта, настройки и несохранённый текст не входят."),
            B("Импорт JSON",Restore,false,"Добавить копии из JSON или ZIP")),Dock.Bottom);
        FrameworkElement ProjectCard(Project p){
                var lineRow=new DockPanel{Margin=new Thickness(0,5,0,6)};
                Put(lineRow,Row(B("•••",()=>Manage(p),false,"Действия с проектом")),Dock.Right);
                var open=B("",()=>Read(p));
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                var name=T(p.Title,17,Paper,true);name.MaxHeight=50;name.TextTrimming=TextTrimming.CharacterEllipsis;
                string progress=string.IsNullOrWhiteSpace(p.Script)?"Черновик":$"Реплика {p.At+1}   ·   Слово {p.Word+1}";
                var label=Stack(name,T(progress+"     /     "+p.Changed.ToString("dd.MM.yy",System.Globalization.CultureInfo.InvariantCulture),13,Muted));
                if(p.Done.Count>0)label.Children.Add(T("Снято разделов   "+p.Done.Count,12,Green,true));
                open.Content=label;open.ToolTip=p.Title;AutomationProperties.SetName(open,p.Title+"  "+progress);
                Put(lineRow,open);return lineRow;
        }
        var cards=Named(new ProjectList(ProjectCard){Background=Brushes.Transparent,BorderThickness=new Thickness(0)},"Сохранённые проекты");
        VirtualizingPanel.SetIsVirtualizing(cards,true);
        VirtualizingPanel.SetVirtualizationMode(cards,VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(cards,ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(cards,true);
        ScrollViewer.SetHorizontalScrollBarVisibility(cards,ScrollBarVisibility.Disabled);
        var emptyTitle=T("",21,Gold,true);var hint=T("",16,Muted);
        var empty=Stack(emptyTitle,hint,B("Открыть пример",()=>Edit(null,Example,"Проверяем звук")));
        var host=new Grid();host.Children.Add(cards);host.Children.Add(empty);Put(right,host);
        var ordered=db.Projects.OrderByDescending(x=>x.Changed).ToArray();
        var field=query;
        var filter=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(130)};
        void Refresh(){
            filter.Stop();
            var matches=ordered.Where(p=>p.Title.Contains(field.Text,StringComparison.CurrentCultureIgnoreCase)).ToArray();
            cards.ItemsSource=matches;
            cards.Visibility=matches.Length==0?Visibility.Collapsed:Visibility.Visible;
            empty.Visibility=matches.Length==0?Visibility.Visible:Visibility.Collapsed;
            emptyTitle.Text=field.Text.Length>0?"Нет совпадений":"Первый сценарий";
            hint.Text=field.Text.Length>0?"Попробуй другую часть названия.":"Открой пример, нажми «По голосу» и прочитай приветствие.";
        }
        filter.Tick+=(_,_)=>Refresh();
        field.TextChanged+=(_,_)=>{filter.Stop();filter.Start();};
        field.Unloaded+=(_,_)=>filter.Stop();Refresh();
        var leftCard=Card(left);var rightCard=Card(right);
        center.Children.Add(leftCard);center.Children.Add(rightCard);Grid.SetColumn(rightCard,1);
        center.RowDefinitions.Add(new RowDefinition());center.RowDefinitions.Add(new RowDefinition{Height=new GridLength(0)});
        // Stack the two panels on small work areas. Scroll the page as a whole,
        // retaining a bounded viewport for the virtualized project list.
        var viewportHome=new ScrollViewer{Content=center,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        void ArrangeHome(){
            bool stack=viewportHome.ActualWidth<890;
            center.ColumnDefinitions[1].Width=stack?new GridLength(0):new GridLength(1,GridUnitType.Star);
            center.RowDefinitions[1].Height=stack?new GridLength(1.24,GridUnitType.Star):new GridLength(0);
            Grid.SetColumn(rightCard,stack?0:1);Grid.SetRow(rightCard,stack?1:0);
            center.Height=Math.Max(stack?1130:595,viewportHome.ActualHeight-1);
        }
        viewportHome.SizeChanged+=(_,_)=>ArrangeHome();ArrangeHome();
        Put(root,T(string.IsNullOrEmpty(Library.Notice)?"Микрофон работает локально    ·    Запись видео запускай в FocuSee":Library.Notice,13,Muted),Dock.Bottom);
        Put(root,viewportHome);Content=root;
    }
    void ShowPrompt(){
        var d=Dialog("Инструкция для GPT",700,540);
        var body=new DockPanel{Margin=new Thickness(24)};
        var box=Named(Input(Prompt+"\n\n"+Example,true),"Инструкция и пример для помощника");box.IsReadOnly=true;
        Put(body,T("Добавь эти правила в инструкции помощника",20,Gold,true));
        Put(body,Row(B("Скопировать",()=>{box.SelectAll();box.Copy();d.Close();},true),B("Закрыть",d.Close)),Dock.Bottom);
        Put(body,box);d.Content=body;d.ShowDialog();
    }
    Window Dialog(string caption,double width,double height){
        var d=new Window{Owner=this,Title=caption,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=width,Height=height,Background=Ink,Foreground=Paper,FontFamily=FontFamily,
            MinWidth=500,MinHeight=420,UseLayoutRounding=true};
        WindowFit.Attach(d);
        return d;
    }
    void LoadText(TextBox box){
        var file=new OpenFileDialog{Filter="Текст сценария|*.txt;*.md"};
        if(file.ShowDialog()==true){
            if(box.Text.Length>0&&!Ask("Заменить текст в этом поле содержимым файла?"))return;
            string s;
            try{
                if(new FileInfo(file.FileName).Length>600_004){Note("Раздели текст на части до 150 000 знаков.");return;}
                s=File.ReadAllText(file.FileName,new UTF8Encoding(false,true));
            }catch(DecoderFallbackException){Note("Сохрани сценарий в кодировке UTF-8 и открой ещё раз.");return;}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException){Note("Не удалось открыть текст.\n"+e.Message);return;}
            if(s.Length>150000){Note("Раздели текст на части до 150 000 знаков.");return;}
            box.Text=s;box.ScrollToHome();
        }
    }
    void ExportFile(string path,string body){
        try{AtomicExport.WriteText(path,body);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or EncoderFallbackException){
            Note("Не удалось сохранить файл.\n"+e.Message);
        }
    }
    // Keep the old project objects (including the reader position and markers)
    // available until the replacement list has actually reached disk.
    static bool CommitProjects(Library data,Action change,Func<bool> save){
        var previous=data.Projects;
        data.Projects=new(previous);
        bool committed=false;
        try{
            change();
            committed=save();
            return committed;
        }finally{if(!committed)data.Projects=previous;}
    }
    void Manage(Project p){
        var d=Dialog("Мои проекты",560,440);
        d.Content=Card(Stack(T(p.Title,22,Gold,true),T("При изменении сценария отметки съёмки и позиция сбросятся. Можно создать отдельную версию.",15,Muted),
            Row(B("Править",()=>{d.Close();Edit(p);},true),B("Создать копию",()=>{d.Close();Edit(null,p.Script,p.Title+" · копия");})),
            Row(B("Сохранить текст",()=>{
                var file=new SaveFileDialog{Filter="Текст|*.txt",FileName="Сценарий.txt"};
                if(file.ShowDialog(d)==true)ExportFile(file.FileName,p.Script);
            }),B("Удалить",()=>{if(!Ask("Удалить из библиотеки «"+p.Title+"»?\nВ резервной копии .bak может остаться предыдущая версия. При восстановлении она может появиться снова. Архивы и исходная библиотека останутся на месте."))return;if(!CommitProjects(db,()=>db.Projects.Remove(p),Save))return;d.Close();Home();})),B("Готово",d.Close)));
        d.ShowDialog();
    }
    async Task<TValue> StoreWork<TValue>(Func<TValue> work){
        var previous=Cursor;
        IsEnabled=false;Cursor=Cursors.Wait;
        try{return await Task.Run(work);}
        finally{Cursor=previous;IsEnabled=true;}
    }
    async void Backup(){
        if(db.Projects.Count==0){Note("Нет сохранённых проектов. Открой черновик и сохрани его в «Мои проекты».");return;}
        if(!Ask("Сохранить все проекты, позиции чтения и отметки съёмки? Проектов — "+db.Projects.Count+
            ".\nАрхив содержит открытый текст. В него не входят настройки, карта Chrome и несохранённые черновики."))return;
        try{
            var projects=db.Projects.ToList();
            var parts=await StoreWork(()=>ProjectArchive.Prepare(projects));
            bool multi=parts.Count>1;
            string ext=multi?".zip":".json";
            var file=new SaveFileDialog{Filter=multi?"Архив с частями JSON|*.zip":"Проекты|*.json",DefaultExt=ext,
                FileName="Суфлёр "+DateTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture)+ext};
            if(file.ShowDialog(this)!=true)return;
            if(!string.Equals(Path.GetExtension(file.FileName),ext,StringComparison.OrdinalIgnoreCase)){
                Note("Для этого архива выбери расширение "+ext);return;
            }
            await StoreWork(()=>{ProjectArchive.Save(file.FileName,parts,projects);return true;});
            Note($"Архив проверен. Проектов — {projects.Count}."+(multi
                ?ProjectArchive.Separate(parts,projects.Count)?" Для переноса распакуй ZIP и загрузи все JSON по очереди.":
                    " Для переноса выбери весь ZIP в «Импорт JSON» или распакуй его и добавь части по очереди.":""));
        }catch(Exception e){Note("Не удалось сохранить архив.\n"+e.Message);}
    }
    async void Restore(){
        var file=new OpenFileDialog{Filter="Проекты Суфлёра|*.json;*.zip|Архив JSON|*.json|Архив ZIP|*.zip"};
        if(file.ShowDialog(this)!=true)return;
        try{
            var ps=await StoreWork(()=>ProjectArchive.Load(file.FileName));
            if(!Ask("Добавить копии проектов? Количество — "+ps.Count))return;
            if(!CommitProjects(db,()=>{
                var titles=db.Projects.Select(p=>p.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach(var p in ps){
                    var original=p.Title;
                    for(int n=2;!titles.Add(p.Title);n++)
                        p.Title=original[..Math.Min(original.Length,145)]+" · "+n;
                }
                db.Projects.InsertRange(0,ps);
            },Save))return;
            Home();
        }catch(Exception e){Note("Не удалось открыть архив.\n"+e.Message);}
    }
    string Unique(string title,Project current){
        string t=title.Trim();if(t.Length>145)t=t[..145];string chosen=t;int n=2;
        while(db.Projects.Any(p=>p!=current&&string.Equals(p.Title,chosen,StringComparison.OrdinalIgnoreCase)))chosen=t+" · "+n++;
        return chosen;
    }
    void Edit(Project p,string script="",string title="",bool recovered=false){
        if(!Draft())return;fromDraft=recovered;
        EndReader();Disarm();Stop();if(full)ToggleFocus();Background=Twilight;
        editing=true;
        var layout=new DockPanel{Margin=new Thickness(38,28,38,28)};
        nameField=Named(Input(p?.Title??title),"Название проекта");
        scriptField=Named(Input(p?.Script??script,true),"Сценарий");
        var info=T("",15,Muted);
        void Refresh(){
            var diagnostics=new TextTools.Diagnostics();
            var lines=Parse(scriptField.Text,diagnostics);
            info.Foreground=diagnostics.Invalid>0?Gold:Muted;
            info.Text=diagnostics.Invalid>0?diagnostics.Issue:
                lines.Count==0?"Укажи название, чтобы оставить черновик.":
                $"Реплик — {lines.Count}    /    Команд — {lines.Count(c=>c.Action!="")}    /    {scriptField.Text.Length} знаков"+
                (diagnostics.Fences>0?"    ·    Включён весь текст между блоками и за их пределами.":"");
        }
        scriptField.TextChanged+=(_,_)=>{Refresh();QueueDraft();};nameField.TextChanged+=(_,_)=>QueueDraft();Refresh();
        void Leave(){if(!Draft())return;editing=false;Home();}
        Put(layout,Bar(p==null?"Новый проект":"Изменить проект",B("К проектам",Leave),B("Карта приложения",ShowSiteMap),B("Инструкция для GPT",ShowPrompt)));
        Put(layout,T("Название проекта",16,Gold,true));Put(layout,nameField);
        Put(layout,T("Сценарий    /    Одна реплика на строку. Знак > перед строкой добавляет подсказку.",15,Muted));
        Put(layout,Stack(Row(B("Вставить",scriptField.Paste),B("Открыть файл",()=>LoadText(scriptField)),B("Вставить пример",()=>{if(scriptField.Text==""||Ask("Заменить текущий текст примером?"))scriptField.Text=Example;})),info,
            Row(B("Сохранить в проекты",()=>Create(p,nameField.Text,scriptField.Text,false)),B("Создать и читать",()=>Create(p,nameField.Text,scriptField.Text,true),true))),Dock.Bottom);
        Put(layout,scriptField);Content=layout;nameField.Focus();
    }
    void Create(Project old,string title,string s,bool read){
        if(string.IsNullOrWhiteSpace(title))title=TextTools.Title(s);
        if(string.IsNullOrWhiteSpace(title)){Note("Укажи название или вставь готовый сценарий.");return;}
        if(s.Length>150000){Note("Раздели сценарий на части до 150 000 знаков.");return;}
        var diagnostics=new TextTools.Diagnostics();
        var parsed=Parse(s,diagnostics);
        if(read&&parsed.Count==0){Note("Нужна хотя бы одна реплика. Для черновика нажми «Сохранить в проекты».");return;}
        if(read&&diagnostics.Invalid>0){
            Note(diagnostics.Issue+" Исправь метки или сохрани проект как черновик.");
            if(!editing)Edit(old,s,title);
            return;
        }
        var p=new Project{Title=Unique(title,old),Script=s};
        if(old!=null){
            p.Id=old.Id;
            if(old.Script==s){p.At=old.At;p.Word=old.Word;p.Done=new(old.Done);}
        }
        if(!CommitProjects(db,()=>{
            if(old==null)db.Projects.Insert(0,p);
            else db.Projects[db.Projects.IndexOf(old)]=p;
        },Save)){QueueDraft();return;}
        draftDelay.Stop();dirtyDraft=false;
        if(!smoke)try{
            if(editing&&fromDraft)Library.ClearDraft();
            if(!editing){Library.SaveQuick("");quickText="";}
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            Note("Проект сохранён. Не удалось очистить черновик.\n"+e.Message);
        }
        editing=false;
        if(read)Read(p);else Home();
    }
    void Read(Project p){
        if(!Draft())return;
        var diagnostics=new TextTools.Diagnostics();
        var parsed=Parse(p.Script,diagnostics);
        if(parsed.Count==0){Edit(p);return;}
        if(!smoke&&diagnostics.Fences>0&&
           !Ask($"В чтение войдёт весь текст, включая пояснения вне блоков GPT. Реплик — {parsed.Count}. Команд — {parsed.Count(c=>c.Action!="")}.\n"+
               $"Начало — {parsed[0].Text}\nКонец — {parsed[^1].Text}\nЧитать весь текст? Нажми «Нет», чтобы изменить сценарий.")){
            Edit(p);return;
        }
        if(!smoke&&diagnostics.Invalid>0&&!Ask(diagnostics.Issue+" Показ по меткам заблокирован. Открыть для чтения без показа?")){
            Edit(p);return;
        }
        Disarm();Stop();Background=Twilight;project=p;BeginTake();editing=false;cues=parsed;p.Changed=DateTime.Now;
        root=new DockPanel{Margin=new Thickness(25,16,25,18)};
        director=B("Показ в Chrome",Demonstration,true);
        manual=B("Выполнить шаг",()=>RunStep(false));
        stateLabel=T("",14,Green,true);
        stateLabel.HorizontalAlignment=HorizontalAlignment.Center;
        nav=Bar(p.Title,B("← Проекты",Home),director,B("Автопрогон",Rehearse,false,"Проверить наведения и переходы без микрофона"),B("Микрофон",()=>Settings(true)),B("Настройки",()=>Settings(false)),B("Экран  F",ToggleFocus));
        Put(root,nav);
        list=new ListBox{Background=Panel,BorderThickness=new Thickness(0),Foreground=Paper,Padding=new Thickness(6),Width=218,FontSize=14};
        AutomationProperties.SetName(list,"Разделы сценария. Стрелки выбирают раздел, Enter открывает его");
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        list.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Enter&&!e.IsRepeat&&list.SelectedItem is ListBoxItem{Tag:int at}){
                e.Handled=true;Jump(at);
            }
        };
        foreach(var grp in cues.Select((c,i)=>(c,i)).GroupBy(x=>x.c.Block)){
            int start=grp.First().i;
            var li=new ListBoxItem{Content=T(grp.First().c.Section.Replace(" | ","\n"),14,Paper,true),Tag=start,Padding=new Thickness(9),Margin=new Thickness(1,4,1,4),Cursor=Cursors.Hand};
            AutomationProperties.SetName(li,grp.First().c.Section);
            li.PreviewMouseLeftButtonUp+=(_,e)=>{e.Handled=true;Jump(start);};list.Items.Add(li);
        }
        Put(root,list,Dock.Left);
        var body=new DockPanel{Margin=new Thickness(18,0,0,0)};
        header=T("",19,Gold,true);
        done=B("Дубль снят",()=>{
            Stop();int n=cues[line].Block;
            if(!p.Done.Remove(n))p.Done.Add(n);
            Save();Labels();
        });
        var bar=new DockPanel();Put(bar,done,Dock.Right);Put(bar,manual,Dock.Right);Put(bar,header);scriptHead=bar;
        Put(body,scriptHead);
        status=T("",15,Green,true);index=T("",14,Muted);
        meter=new ProgressBar{Width=85,Height=6,Minimum=0,Maximum=1,Background=Soft,Foreground=Green,BorderThickness=new Thickness(0),Margin=new Thickness(8)};
        var info=new DockPanel();infoBar=info;Put(info,index,Dock.Right);Put(info,Row(status,meter));Put(body,info);
        feedback=T("",14,Muted);feedback.HorizontalAlignment=HorizontalAlignment.Center;
        go=B("По голосу",ToggleMic,true);go.MinWidth=162;
        var controls=Row(B("А−",()=>Size(-4)),B("А+",()=>Size(4)),B("‹",()=>Jump(line-1),false,"Предыдущая реплика"),go,
            B("›",()=>Jump(line+1),false,"Следующая реплика"),B("↻",()=>Jump(line),false,"Повторить реплику"),B("Вид",()=>Settings(false)),B("⛶",ToggleFocus,false,"Полноэкранный режим"));
        controls.HorizontalAlignment=HorizontalAlignment.Center;controlBar=controls;
        tip=T("",15,Gold);tip.HorizontalAlignment=HorizontalAlignment.Center;
        stageStatus=T("",14,Gold);stageStatus.HorizontalAlignment=HorizontalAlignment.Center;
        stageStatus.Visibility=Visibility.Collapsed;
        feedback.TextTrimming=TextTrimming.CharacterEllipsis;feedback.TextWrapping=TextWrapping.NoWrap;
        Put(body,Stack(stateLabel,tip,controls,feedback,stageStatus),Dock.Bottom);
        var view=Card(CreateViewport(),16);view.Background=Ink;
        Put(body,view);Put(root,body);Content=root;
        Jump(Math.Clamp(p.At,0,cues.Count-1),p.Word);Save();
    }
    void Labels(){
        var c=cues[line];
        header.Text=c.Section;
        index.Text=$"Реплика {line+1} из {cues.Count}";
        done.Content=project.Done.Contains(c.Block)?"✓  Снято · отменить":"Дубль снят";
        var items=list.Items.Cast<ListBoxItem>().ToList();
        foreach(var li in items){
            var item=cues[(int)li.Tag];
            li.IsSelected=false;
            li.Background=item.Block==c.Block?Paint("#57412e"):Panel;
            ((TextBlock)li.Content).Foreground=project.Done.Contains(item.Block)?Green:item.Block==c.Block?Gold:Paper;
            if(item.Block==c.Block)list.ScrollIntoView(li);
        }
        tip.Text=db.Tips?c.Hint:"";tip.MaxHeight=68;tip.TextTrimming=TextTrimming.CharacterEllipsis;tip.ToolTip=c.Hint;
        tip.Visibility=tip.Text==""?Visibility.Collapsed:Visibility.Visible;
        go.IsEnabled=!c.Screen||ScriptPlan&&AfterScreens(line)<cues.Count;PaintPlan();
    }
    const string TestPhrase="Друзья, всем привет!";
    static string Transcript(string raw){
        var tail=raw.Replace("[unk]","…").Trim();
        return tail.Length>64?"…"+tail[^61..]:tail;
    }
    int first,limit;
    int[] ends;
    void Hear(string raw,bool final){
        if(!ready||voice==null||project==null)return;
        ApplySpeech(raw,final);
    }
    readonly MatchRu.SpeechAligner aligner=new();
    void ApplySpeech(string raw,bool final){
        if(string.IsNullOrWhiteSpace(raw)&&pending==confirmed)return;
        int previous=pending,wasConfirmed=confirmed;
        bool strictEnd=ScriptPlan&&limit>first&&cues[limit-1].Action!="";
        int commandStart=strictEnd&&ends.Length>1?ends[^2]:0;
        pending=aligner.Align(tokens,confirmed,raw,final,strictEnd,commandStart);
        stable=final?pending:Math.Max(confirmed,Math.Min(pending,Math.Max(previous,pending-1)));
        if(!final&&pending>confirmed&&Array.BinarySearch(ends,pending)>=0)stable=Math.Min(stable,pending-1);
        if(final)confirmed=pending;
        int at=final?confirmed:Math.Max(confirmed,pending-1);
        int relative=0;
        int found=Array.BinarySearch(ends,at);
        relative=Math.Min(ends.Length-1,found<0?~found:found+1);
        basis=relative==0?0:ends[relative-1];
        if(line!=relative+first)Draw(relative+first,true);else PaintWords();
        if(final&&confirmed!=wasConfirmed){
            if(confirmed>wasConfirmed)retries=0;
            Remember(line,Math.Clamp(confirmed-basis,0,words.Count-1));
        }
        if(final&&confirmed==tokens.Length){
            if(voice!=null&&EndOfCommand(final)){
                if(Environment.TickCount64<vetoUntil){
                    aligner.Reset();confirmed=commandBoundary;RestoreConfirmed();feedback.Text="Команда отменена.";return;
                }
                RunStep(true);return;
            }
            if(voice!=null&&limit<cues.Count){
                int next=limit;
                AdvanceLive(next);
                return;
            }
            int all=confirmed;
            Stop();pending=stable=confirmed=all;PaintWords(true);complete=true;stageStatus.Text=status.Text="Раздел прочитан";go.Content="Ещё раз";
            feedback.Text=limit<cues.Count?"Нажми › для следующего раздела.":"Сценарий прочитан. Проверь запись.";
            return;
        }
        string heard=Transcript(raw);
        if(pending>=tokens.Length)feedback.Text="Проверяю окончание…";
        else if(strictEnd&&pending>=commandStart&&final&&pending<=wasConfirmed)
            feedback.Text="Chrome ждёт точную реплику. Читай с «"+tokens[pending]+"».";
        else if(raw.Replace("[unk]","").Trim().Length==0)
            feedback.Text="Продолжай читать в своём темпе.";
        else if(final&&pending==wasConfirmed)
            feedback.Text="Распознано «"+heard+"». Продолжай читать, я найду место по следующим словам.";
        else feedback.Text="Распознано «"+heard+"»";
    }
    void RestoreConfirmed(){
        int relative=Array.BinarySearch(ends,confirmed);
        relative=Math.Min(ends.Length-1,relative<0?~relative:relative+1);
        basis=relative==0?0:ends[relative-1];
        pending=stable=confirmed;
        if(line!=first+relative)Draw(first+relative);else PaintWords(true);
        Remember(line,Math.Clamp(pending-basis,0,words.Count-1));
    }
    void Stop(bool keepCarry=false){
        CancelPreview();
        ClearHandoff();
        if(!keepCarry)ReleaseCarry();
        blocked=false;revision++;
        bool interrupted=move!=null;
        CancelMovement();
        readingChrome?.Cancel();readingChrome=null;
        session++;retrying=false;
        bool testing=probe;
        var old=voice;voice=null;ready=false;probe=false;
        old?.Dispose();
        if(go!=null){
            if(interrupted&&project!=null&&!editing){PaintPlan();feedback.Text="Действие остановлено.";stageStatus.Text="Пауза";}
            go.Content="По голосу";meter.Value=0;status.Text="Микрофон выключен";
            if(!testing&&project!=null&&old!=null&&words.Count>0){
                RestoreConfirmed();
                stageStatus.Text="Пауза    ·    пробел, чтобы продолжить";status.Text="Пауза";go.Content="Продолжить";feedback.Text="Остановились на выделенном слове.";
            }
        }
    }
    int DeviceIndex(){
        var inputs=Voice.Devices();
        int index=Voice.ResolveDevice(inputs,db.Device,db.DeviceId);
        if(index<0)throw new InvalidOperationException("Не могу однозначно найти вход. Открой «Микрофон» и подтверди выбор.");
        db.Device=inputs[index].Label;
        db.DeviceId=inputs[index].Id;
        return index-1;
    }
    int session,retries;
    bool retrying;
    void ToggleMic(){
        if(move!=null){Panic();return;}
        if(project==null||cues[line].Screen&&(!ScriptPlan||AfterScreens(line)>=cues.Count))return;
        if(voice!=null||retrying){Stop();stageStatus.Text="Пауза    ·    пробел, чтобы продолжить";feedback.Text="Остановились на выделенном слове.";return;}
        retries=0;
        if(cues[line].Screen){AdvanceLive(line);return;}
        if(complete){
            int a=line;
            while(a>0&&cues[a-1].Block==cues[line].Block)a--;
            Jump(a);
        }
        int offset=Math.Clamp(pending-basis,0,Math.Max(0,words.Count-1));
        BeginWindow(offset);
        if(tokens.Length>0)StartMic(tokens);
    }
    void BeginWindow(int offset){
        aligner.Reset();
        first=limit=line;
        var section=new List<string>();var endOffsets=new List<int>();
        while(limit<cues.Count&&!cues[limit].Screen&&section.Count<2000){
            section.AddRange(MatchRu.Words(cues[limit++].Text));endOffsets.Add(section.Count);
            if(ScriptPlan&&cues[limit-1].Action!="")break;
        }
        ends=endOffsets.ToArray();tokens=section.ToArray();
        basis=0;stable=confirmed=pending=offset;Predict();
    }
    async void StartMic(string[] input,Action<double> calibration=null,Action<string> notify=null,Action<string,bool> sample=null,Action onReady=null,IDisposable lease=null,Action onBlocked=null){
        Voice v=null;
        int ticket=++session;
        async void Error(string s,bool transient){
            if(ticket!=session||v!=voice)return;
            Stop();
            string msg="Не удалось запустить распознавание. "+s;
            if(notify!=null){notify(msg);return;}
            if(transient&&project!=null&&retries<3){
                retrying=true;
                int index=++retries,marker=session;
                status.Text=stageStatus.Text=$"Возвращаю микрофон   {index} / 3";
                feedback.Text="Текст остановлен. Пробел отменяет повторное подключение.";
                go.Content="Отмена";
                await Task.Delay(index*1400);
                if(marker!=session||!retrying||project==null||!IsLoaded)return;
                retrying=false;
                BeginWindow(Math.Clamp(pending-basis,0,words.Count-1));
                StartMic(tokens);return;
            }
            feedback.Text=msg;stageStatus.Text=status.Text="Микрофон недоступен";
        }
        try{
            if(input!=null)WarmReader();
            v=new Voice(DeviceIndex(),db.Room){EndpointId=db.DeviceId,ProtectPlayback=db.Protect,Hints=input!=null?IntentRu.Hints(ArmedTag):null};voice=v;
            ready=false;probe=input==null;
            if(!probe){stageStatus.Text=status.Text=lease==null?"Загружаю словарь…":"Завершаю переход…";feedback.Text="Дождись статуса «Слушаю»";go.Content="Отмена";}
            v.Level+=x=>Dispatcher.InvokeAsync(()=>{if(v==voice&&ready&&!blocked){if(calibration!=null)calibration(x);else meter.Value=x;}});
            byte[] currentPcm=null;
            if(input!=null&&db.Neural)v.Utterance+=pcm=>currentPcm=pcm;
            v.Playback+=active=>{
                if(active)Interlocked.Exchange(ref currentPcm,null);
                if(!active)return; // only LiveReady can end the playback hold
                Dispatcher.InvokeAsync(()=>{
                    if(v!=voice||ticket!=session)return;
                    ready=false;
                    if(probe){blocked=true;onBlocked?.Invoke();}
                    else PlaybackChange(v,true);
                });
            };
            v.CatchUp+=(s,f)=>Dispatcher.InvokeAsync(()=>CatchText(v,s,f));
            v.Heard+=(s,f)=>{
                var pcm=f?Interlocked.Exchange(ref currentPcm,null):null;
                Dispatcher.InvokeAsync(()=>{
                    if(v!=voice||!ready||blocked)return;
                    if(sample!=null)sample(s,f);else ProcessSpeech(v,s,f,pcm);
                });
            };
            v.Failed+=s=>Dispatcher.InvokeAsync(()=>Error(s,true));
            var live=plan;
            bool listen=!probe&&live is {Spoken:true};
            long inputStamp=PresenterControl.Revision;
            v.CommandFeedback+=message=>Dispatcher.InvokeAsync(()=>{
                if(v==voice&&ticket==session&&ready&&!blocked&&!probe&&screenFrom<0)feedback.Text=message;
            });
            v.LiveReady+=generation=>Dispatcher.InvokeAsync(()=>{
                if(v!=voice||ticket!=session||!v.LiveEpoch(generation))return;
                if(listen&&(!PresenterControl.Ready||inputStamp!=PresenterControl.Revision)){
                    if(PresenterControl.Ready)RefreshSpokenScreen();
                    return;
                }
                ready=true;
                if(probe){blocked=false;onReady?.Invoke();return;}
                if(blocked)PlaybackChange(v,false);
                stageStatus.Text=status.Text="Слушаю";go.Content="Пауза";
                feedback.Text=listen?"Для управления сделай паузу и скажи «Нажми» или «Наведи на» и название.":"Читай с выделенного слова.";
                ShowHandoff();
            });
            ChromeDemo.ButtonScreen screen=null;
            if(listen){
                try{screen=await PrepareButtons(live);}
                catch(Exception ex){
                    if(v!=voice)return;
                    Panic();
                    feedback.Text=stageStatus.Text=ex is OperationCanceledException?"Chrome долго не отвечает. Проверь вкладку.":ex.Message;
                    return;
                }
                if(v!=voice||live!=plan)return;
                v.Button+=(name,click,phrase)=>Dispatcher.InvokeAsync(()=>{
                    if(v!=voice||live!=plan||ticket!=session)return;
                    if(inputStamp!=PresenterControl.Revision||!PresenterControl.Ready){
                        if(PresenterControl.Ready)RefreshSpokenScreen();
                        return;
                    }
                    if(!ready||blocked||!v.CanDeliverButton){
                        Stop();stageStatus.Text=status.Text="Команда отменена";
                        feedback.Text="Во время команды изменился звук. Нажми пробел, чтобы продолжить.";
                        return;
                    }
                    SpokenAction(live,screen,name,click,phrase);
                });
            }
            await v.Start(input??MatchRu.Words(TestPhrase),screen?.Names,listen&&live.Bare,lease);
        }catch(Exception e){Error(e.Message,e is IOException);}finally{DiscardCarry(lease);}
    }
    void ToggleFocus(){
        if(project==null||editing)return;
        if(!full){saved=WindowState;WindowState=WindowState.Normal;WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;}
        else{WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;WindowState=saved;}
        full=!full;
        nav.Visibility=list.Visibility=scriptHead.Visibility=controlBar.Visibility=feedback.Visibility=infoBar.Visibility=full?Visibility.Collapsed:Visibility.Visible;
        stageStatus.Visibility=full?Visibility.Visible:Visibility.Collapsed;
        root.Margin=full?new Thickness(18,6,18,6):new Thickness(25,16,25,18);
        Reflow();
    }
    void KeyDownApp(object sender,KeyEventArgs e){
        if(project==null||editing||e.IsRepeat||Keyboard.Modifiers!=ModifierKeys.None)return;
        switch(e.Key){
            case Key.F: ToggleFocus();break;
            case Key.Escape: Panic();if(full)ToggleFocus();break;
            case Key.Left: Jump(line-1);break;
            case Key.Right: Jump(line+1);break;
            case Key.R: Jump(line);break;
            case Key.Space:
                if(Keyboard.FocusedElement is ButtonBase||list?.IsKeyboardFocusWithin==true)return;
                ToggleMic();break;
            default:return;
        }
        e.Handled=true;
    }
    void Settings(bool audio){
        Stop();
        var window=Dialog(audio?"Микрофон":"Настройки чтения",610,audio?570:730);
        var body=new StackPanel{Margin=new Thickness(24)};
        window.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        void Add(UIElement el)=>body.Children.Add(el);
        ComboBox Choose(string caption,string[] options,int pos){
            Add(T(caption,14,Muted));
            ComboBox cb=new(){ItemsSource=options,SelectedIndex=Math.Clamp(pos,0,options.Length-1),FontSize=16,Padding=new Thickness(10),Margin=new Thickness(4),Foreground=Brushes.Black};
            Add(cb);return cb;
        }
        CheckBox Check(string caption,bool value){
            var cb=new CheckBox{Content=caption,IsChecked=value,Foreground=Paper,FontSize=16,Margin=new Thickness(6,9,4,8)};
            Add(cb);return cb;
        }
        if(audio){
            Add(T("Проверка микрофона",24,Gold,true));
            var inputs=Voice.Devices();
            int selected=Voice.ResolveDevice(inputs,db.Device,db.DeviceId);
            devices=Choose("Устройство ввода",inputs.Select(d=>d.Label).ToArray(),selected);
            if(selected<0){
                devices.SelectedIndex=-1;
                Add(T("Вход изменился или есть одинаковые названия. Выбери микрофон и проверь звук.",14,Gold));
            }
            var room=Check("Убирать гул и усиливать тихую речь",db.Room);
            var guard=Check("Не слушать команды и текст во время звука Windows",db.Protect);
            Add(T("Для демонстрации песен оставь защиту включённой. Если читаешь в наушниках поверх музыки, её можно отключить.",14,Muted));
            var neuralMode=Check("Уточнять сложные реплики на этом компьютере",db.Neural);
            Add(T("Faster-Whisper и MiniLM проверяют чтение. При высокой нагрузке отключи уточнение. Звук остаётся в памяти.",14,Muted));
            var scale=new ProgressBar{Minimum=0,Maximum=1,Height=11,Background=Soft,Foreground=Green,BorderThickness=new Thickness(0),Margin=new Thickness(5,15,5,12)};
            var report=T("Нажми «Начать пробу» и дождись сигнала «Слушаю».",15,Paper);
            var heardText=T("Распознавание идёт на компьютере. Звук не сохраняется.",15,Muted);
            Add(scale);Add(report);Add(T("Скажи «"+TestPhrase+"»",21,Gold,true));Add(heardText);
            Button test=null;
            bool Set(){
                int i=devices.SelectedIndex;
                if(i<0){report.Text="Выбери устройство ввода.";return false;}
                var chosen=inputs[i];
                if(Voice.ResolveDevice(inputs,chosen.Label,chosen.Id)!=i){
                    report.Text="Вход неоднозначен. Выбери нужный микрофон в Windows и укажи «По умолчанию».";return false;
                }
                db.Device=chosen.Label;db.DeviceId=chosen.Id;
                db.Room=room.IsChecked==true;db.Protect=guard.IsChecked==true;db.Neural=neuralMode.IsChecked==true;if(!db.Neural||neural?.Failed==true)EndReader();Save();return true;
            }
            void End(string message){
                Stop();report.Text=message;heardText.Text="";scale.Value=0;test.Content="Начать пробу";devices.IsEnabled=room.IsEnabled=guard.IsEnabled=neuralMode.IsEnabled=true;
            }
            test=B("Начать пробу",()=>{
                if(voice!=null){End("Проба завершена. Микрофон выключен.");return;}
                if(!Set())return;
                devices.IsEnabled=room.IsEnabled=guard.IsEnabled=neuralMode.IsEnabled=false;test.Content="Завершить пробу";
                double held=0;
                int matched=0;
                var expected=MatchRu.Words(TestPhrase);
                report.Text="Загружаю словарь…";heardText.Text="Дождись готовности микрофона.";heardText.Foreground=Muted;
                StartMic(null,level=>{
                    held=Math.Max(held*.95,level);scale.Value=held;
                    report.Text=held<.1?"Почти не слышно. Проверь вход.":held<.38?"Тихо. Попробуй подойти ближе.":held>.96?"Слишком громко. Отодвинь микрофон.":"Уровень подходит для чтения.";
                },End,(raw,final)=>{
                    if(matched>=expected.Length||string.IsNullOrWhiteSpace(raw))return;
                    int count=MatchRu.Align(expected,matched,raw);
                    if(final)matched=count;
                    bool success=matched==expected.Length;
                    heardText.Foreground=success?Green:Paper;
                    heardText.Text=success?"✓ Фраза распознана полностью. Можно читать.":
                        raw.Replace("[unk]","").Trim()==""?"Звук есть, но речь не разобрана. Повтори фразу.":
                        "Распознано «"+Transcript(raw)+"». Совпало "+count+" из "+expected.Length+".";
                },()=>{matched=0;heardText.Text="Слушаю. Прочитай фразу целиком.";},onBlocked:()=>{
                    report.Text="Звучит аудио Windows. Дождись тишины.";heardText.Text="Проба на паузе, как при записи.";
                    held=0;scale.Value=0;
                });
            },true);
            Add(Row(test,B("Готово",()=>{if(Set())window.Close();})));
        }else{
            Add(T("Настройки чтения",24,Gold,true));
            var mode=Choose("Прочитанные слова",MarkModes,db.Mark);
            var fade=Choose("Скорость исчезновения",FadeSpeeds,db.Fade);
            int[] idle=[500,750,950,1250,1500,2000];
            var quiet=Choose("Пауза после ручного управления",idle.Select(ms=>ms+" мс").ToArray(),Array.IndexOf(idle,PresenterControl.QuietMs));
            Add(T("После паузы проверяется экран. Курсор двигается только по новой реплике.",13,Muted));
            var tips=Check("Показывать подсказки",db.Tips);
            var next=Check("Показывать следующую реплику",db.Next);
            var mir=Check("Зеркальное отражение",mirror);
            Add(T("Словарь произношения",17,Gold,true));
            Add(T("По одному слову в строке, например GPT = джи пи ти",14,Muted));
            var dict=Named(Input(db.Pronunciation,true),"Словарь произношения");dict.Height=115;Add(dict);
            Add(T("После повторяющихся расхождений здесь появятся варианты произношения. Отметь подходящие и нажми «Сохранить».",14,Muted));
            OfferCorrections(body,dict);
            if(retakes.Count>0)Add(T("Повторы с открытия проекта · "+string.Join("  /  ",retakes.TakeLast(5)),14,Muted));
            Add(Row(B("Сохранить",()=>{
                try{MatchRu.Configure(dict.Text);}catch(Exception e){MessageBox.Show(window,e.Message);return;}
                db.Pronunciation=dict.Text;db.Mark=mode.SelectedIndex;db.Fade=fade.SelectedIndex;
                db.PresenterQuietMs=PresenterControl.QuietMs=idle[quiet.SelectedIndex];
                db.Tips=tips.IsChecked==true;db.Next=next.IsChecked==true;mirror=mir.IsChecked==true;Save();
                if(project!=null){Draw(line);Reflow();}
                window.Close();
            },true),B("Отмена",window.Close)));
        }
        window.Closed+=(_,_)=>{if(probe)Stop();};
        window.ShowDialog();
    }
    static void CheckBuild(){
        var path=Path.Combine(Environment.CurrentDirectory,"smoke.txt");
        void Check(bool ok,string what){
            if(!ok)throw new InvalidOperationException("FAILED "+what);
            File.AppendAllText(path,"OK  "+what+Environment.NewLine);
        }
        ChromeDemo.Check(Check);SpeechChecks.Run(Check);StorageChecks.Run(Check);Voice.CheckAudio(Check);TakeTools.Check(Check);IntentRu.Check(Check);
        var parsed=Parse(Example);
        Check(parsed.Count==6&&parsed.Count(c=>c.Screen)==2&&parsed.First().Hint.StartsWith("Посмотри",StringComparison.Ordinal),"split GPT script / hint / screen");
        var tokens=MatchRu.Words("Сегодня мы проверяем звук");
        Check(MatchRu.Align(tokens,0,"сегодня мы сегодня мы проверяем звук")==4,"repeated phrase");
        Check(MatchRu.Align(tokens,0,"сегодня мы звук")==2,"missing word");
        Check(MatchRu.Align(tokens,0,"")==0,"silence");
        Check(MatchRu.Align(tokens,0,"сегодня мы проверяем")==3,"missing end");
        Check(MatchRu.Align(tokens,2,"сегодня мы проверяем звук")==4,"resume");
        Check(MatchRu.Say("10 000")=="десять тысяч"&&MatchRu.Align(MatchRu.Words("10 000 слов"),0,"десять тысяч слов")==2,"numbers");
        Check(MatchRu.Align(MatchRu.Words("Сонграйтера"),0,"сонг рай сонг рай тера")==1,"compound restart");
        Check(MatchRu.Align(MatchRu.Words("Сонграйтера"),0,"сонг рай сонг рай")==0,"incomplete compound");
        Check(MatchRu.Align(MatchRu.Words("Друзья, всем привет!"),0,"[unk] всем привет")==0,"never skip missing beginning");
        Check(MatchRu.Align(MatchRu.Words("Друзья, всем привет!"),0,"друзья проверка всем привет")==3,"resume after extraneous input");
        using(var recognizer=Voice.Make(Voice.ModelInstance.Value,tokens)){
            var data=new byte[32000];recognizer.AcceptWaveform(data,data.Length);
            using var silence=JsonDocument.Parse(recognizer.FinalResult());
            Check(string.IsNullOrWhiteSpace(silence.RootElement.GetProperty("text").GetString()),"silence produces no words");
        }
        var p=new Project{Title="Проверка",Script=Example};
        var l=new Library();l.Projects.Add(p);
        Check(Library.Import(JsonSerializer.Serialize(l)).Single().Script==Example,"project archive");
        Check(!CommitProjects(l,()=>l.Projects.Remove(p),()=>false)&&l.Projects.Single()==p,"failed delete rolls back");
        Check(!CommitProjects(l,()=>l.Projects.Insert(0,new Project()),()=>false)&&l.Projects.Single()==p,"failed import rolls back");
        Check(!CommitProjects(l,()=>l.Projects[0]=new Project(),()=>false)&&l.Projects.Single()==p,"failed edit rolls back");
        using var screen=new AppWindow(l,true);
        screen.ShowInTaskbar=false;screen.Show();screen.UpdateLayout();screen.Read(p);screen.UpdateLayout();
        Check(Fonts.GetFontFamilies(new Uri("pack://application:,,,/"),"./Fonts/").Any(x=>x.FamilyNames.Values.Contains("Manrope")),"bundled Manrope font");
        screen.BeginWindow(0);
        screen.pending=screen.stable=2;
        screen.PaintWords(true);
        Check(screen.words.Count==3&&screen.words[0].Opacity==0&&screen.words[2].Opacity==1,"fade read words");
        screen.Jump(1);Check(p.At==1,"manual forward");
        screen.Jump(0);Check(p.At==0,"manual back");
        screen.ToggleFocus();
        Check(screen.controlBar.Visibility==Visibility.Collapsed&&screen.list.Visibility==Visibility.Collapsed,"minimal full screen");
        screen.ToggleFocus();
        screen.UpdateLayout();screen.PositionText();
        Check(double.IsFinite(screen.anchor)&&screen.rows.Count==4&&screen.sheet.ActualHeight>0,"position active row plus three preview cues");
        screen.BeginWindow(0);
        Check(screen.limit==4&&screen.ends.Length==4,"camera and voice continue up to silent screen step");
        screen.ApplySpeech("друзья всем",false);
        Check(screen.pending==2&&screen.stable>=1&&screen.line==0,"partial speech highlights without changing line");
        screen.ApplySpeech("",false);
        Check(screen.pending==0&&screen.stable==0&&screen.confirmed==0,"withdrawn partial restores the confirmed cursor");
        screen.ApplySpeech("друзья всем привет",true);
        Check(screen.line==1&&screen.confirmed==3&&screen.basis==3,"final greeting advances line");
        screen.ApplySpeech("",true);
        Check(screen.confirmed==3&&screen.line==1,"pause keeps position");
        screen.ApplySpeech("я говорю другие слова",true);
        Check(screen.line==1&&screen.confirmed==3,"different sentence cannot finish the script");
        screen.ApplySpeech("сегодня покажу как я проверяю звук перед записью",true);
        Check(screen.line==2&&screen.confirmed==11,"second speaking section starts automatically");
        screen.ApplySpeech("сначала я выбираю нужный микрофон затем произношу",false);
        screen.RestoreConfirmed();
        Check(p.At==2&&p.Word==0&&screen.line==2,"interruption rolls back speculative next line");
        screen.ApplySpeech("сначала я выбираю нужный микрофон затем произношу несколько слов и слушаю результат",true);
        Check(screen.complete&&screen.words.All(w=>w.Opacity==0),"end of voice passage hides spoken words");
        screen.Jump(1);screen.BeginWindow(0);
        screen.ApplySpeech("сегодня расскажу как я проверяю звук перед записью",false);
        Check(p.At==1&&p.Word==0&&screen.confirmed==0&&screen.pending==8,"a speculative recovery is not saved");
        screen.ApplySpeech("сегодня расскажу как я проверяю звук перед записью",true);
        Check(p.At==2&&p.Word==0&&screen.line==2,"final paraphrase repositions reader at next cue");
        screen.ApplySpeech("сначала я выбираю нужный микрофон несколько слов и слушаю результат",true);
        Check(screen.complete&&screen.line==3&&screen.words.All(w=>w.Opacity==0),"omission recovery stops at a silent screen step");
        screen.Jump(4);Check(!screen.go.IsEnabled&&screen.cues[4].Screen,"manual screen actions do not capture speech");
        screen.Jump(1,2);screen.BeginWindow(2);
        screen.ApplySpeech("как я",true);
        Check(p.At==1&&p.Word==4,"confirmed word offset inside cue");
        screen.Read(p);
        Check(screen.line==1&&screen.pending==4&&screen.words[4].Foreground==Gold,"saved project reopens on correct word");
        string fixture=Environment.GetEnvironmentVariable("SUFLER_SPEECH_TEST");
        if(!string.IsNullOrEmpty(fixture)){
            ChromeDemo.CheckCommandAudio(Path.GetDirectoryName(fixture),Check);
            var pcm=File.ReadAllBytes(fixture);
            Check(pcm.Length>16000 && pcm.Length%2==0,"synthetic Russian PCM, 16 kHz");
            foreach(bool improve in new[]{true,false}){
                screen.Jump(0);
                screen.BeginWindow(0);
                bool moved=false;
                double peak=0;
                using var decoder=Voice.Make(Voice.ModelInstance.Value,screen.tokens);
                Voice.Decode(decoder,pcm.Chunk(Voice.PacketBytes),improve,()=>false,x=>peak=Math.Max(peak,x),(raw,final)=>{
                    if(!string.IsNullOrWhiteSpace(raw))File.AppendAllText(path,(final?"final ":"partial ")+raw+Environment.NewLine);
                    screen.ApplySpeech(raw,final);
                    moved|=screen.pending>0;
                });
                Check(peak>.1&&moved,"sound meter and words react, filtering "+improve);
                Check(screen.line==1&&screen.confirmed==3&&screen.basis==3,"Russian audio advances from greeting to second cue");
            }
        }
        var longProject=new Project{Title="Длинный сценарий",
            Script=string.Join("\n",Enumerable.Repeat("Сегодня я проверяю микрофон перед записью.",450))};
        screen.Read(longProject);
        int steps=0;
        while(true){
            screen.BeginWindow(0);
            int firstCue=screen.first, endCue=screen.limit;
            for(int i=firstCue;i<endCue;i++){
                screen.ApplySpeech("сегодня я проверяю микрофон перед записью",true);
                if(screen.rows.Count>5)throw new InvalidOperationException("unbounded visible rows");
                steps++;
            }
            if(endCue==screen.cues.Count)break;
            screen.Jump(endCue);
        }
        Check(steps==450&&screen.line==449&&screen.complete,"2700 words through bounded UI and recognizer windows");
        screen.CheckDirector(Check);screen.CheckSession(Check);screen.CheckPresenter(Check);
        RehearsalSight.Check(Check);RehearsalPlan.Check(Check);screen.CheckRehearsal(Check);WindowFit.Check(screen,Check);
        screen.Home();screen.Edit(p);screen.UpdateLayout();
        screen.voice=new Voice(-1,true);
        screen.neural=new NeuralReader();
        screen.preview=new CancellationTokenSource();
        var signal=screen.preview.Token;
        screen.Close();
        screen.Dispose();
        Check(screen.disposed&&screen.voice==null&&screen.neural==null&&screen.preview==null&&signal.IsCancellationRequested,
            "window close releases voice, preview and neural reader, repeated disposal is safe");
        Check(true,"desktop UI and fullscreen");
    }
    [STAThread]
    public static int Main(string[] args){
        bool browser=false;
#if BROWSER_CHECK
        browser=args.Contains("--test-chrome");
#endif
        bool test=args.Contains("--smoke-test")||browser;
        try{
#if BROWSER_CHECK
            if(browser){
                using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(750));
                Voice.CheckRestarts(Environment.GetEnvironmentVariable("SUFLER_SPEECH_TEST"),100,limit.Token).GetAwaiter().GetResult();
                File.AppendAllText("smoke.txt","OK  100 simulated capture restarts with real Vosk and synthetic Russian audio"+Environment.NewLine);
                string result=ChromeDemo.TestBrowserAsync(limit.Token).GetAwaiter().GetResult();
                File.AppendAllText("smoke.txt",result);
                return 0;
            }
#endif
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(test){CheckBuild();return 0;}
            using var instance=new System.Threading.Mutex(true,@"Local\Songwriter.Sufler5",out bool isFirst);
            if(!isFirst){MessageBox.Show("Уже запущена одна из версий Суфлёра 5. Закрой её перед переключением, чтобы сохранить проекты и освободить микрофон.","Суфлёр 5");return 0;}
            app.DispatcherUnhandledException+=(_,e)=>{
                MessageBox.Show(e.Exception.Message,"Суфлёр",MessageBoxButton.OK,MessageBoxImage.Warning);e.Handled=true;
            };
            using var window=new AppWindow(Library.Load());
            return app.Run(window);
        }catch(Exception ex){
            if(test)File.AppendAllText(Path.Combine(Environment.CurrentDirectory,"smoke.txt"),ex.ToString());
            else MessageBox.Show("Не удалось открыть суфлёр.\n"+ex.Message+"\nБиблиотека хранится в "+Library.Folder,"Суфлёр");
            return 1;
        }
    }
}
