using System.Windows;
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
sealed class AppWindow:Window {
    static readonly SolidColorBrush Ink=Paint("#111216"),Panel=Paint("#1c1e23"),Muted=Paint("#b1b3bc"),Gold=Paint("#f7ce90"),Paper=Paint("#f5f4f0"),Soft=Paint("#2a2d34"),Green=Paint("#94dbb3");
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
    TextBlock status,tip,upcoming,index,header,feedback;
    ProgressBar meter;
    Button go,done;
    WrapPanel paper;
    ScrollViewer scroller;
    DockPanel root;
    FrameworkElement nav,scriptHead;
    ListBox list;
    TextBox nameField,scriptField,query;
    ComboBox devices;
    readonly DispatcherTimer saveDelay=new(){Interval=TimeSpan.FromMilliseconds(400)};
    readonly string draftPath=Path.Combine(Library.Folder,"unsaved.json");
    static TextBlock T(string s,double size=15,Brush brush=null,bool bold=false){
        return new TextBlock{Text=s,FontSize=size,Foreground=brush??Paper,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,5,6,5)};
    }
    static Button B(string title,Action act,bool primary=false,string hint=null){
        var b=new Button{Content=title,Padding=new Thickness(16,10,16,10),Margin=new Thickness(4),MinHeight=40,Background=primary?Gold:Soft,Foreground=primary?Ink:Paper,BorderThickness=new Thickness(0),FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand,FontSize=15,ToolTip=hint};
        var bd=new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        bd.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        bd.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
        var ct=new FrameworkElementFactory(typeof(ContentPresenter));
        ct.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        ct.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        bd.AppendChild(ct);
        b.Template=new ControlTemplate(typeof(Button)){VisualTree=bd};
        b.MouseEnter+=(_,_)=>b.Opacity=.8;b.MouseLeave+=(_,_)=>b.Opacity=1;
        b.Click+=(_,_)=>act();
        return b;
    }
    static TextBox Input(string text,bool multi=false){
        return new TextBox{Text=text,AcceptsReturn=multi,TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled,Background=Ink,Foreground=Paper,CaretBrush=Gold,BorderBrush=Soft,SelectionBrush=Paint("#a97340"),Padding=new Thickness(14,11,14,11),FontSize=multi?18:16,Margin=new Thickness(4),MaxLength=multi?150000:160};
    }
    static StackPanel Stack(params UIElement[] items){var p=new StackPanel();foreach(var c in items)p.Children.Add(c);return p;}
    static WrapPanel Row(params UIElement[] items){var p=new WrapPanel();foreach(var c in items)p.Children.Add(c);return p;}
    static Border Card(UIElement e,double padding=18)=>new Border{Background=Panel,CornerRadius=new CornerRadius(17),Padding=new Thickness(padding),Child=e,Margin=new Thickness(5)};
    static void Put(DockPanel p,UIElement el,Dock dock=Dock.Top){DockPanel.SetDock(el,dock);p.Children.Add(el);}
    static DockPanel Bar(string title,params UIElement[] children){
        var bar=new DockPanel{Margin=new Thickness(0,0,0,16)};
        Put(bar,Row(children),Dock.Right);Put(bar,T(title,21,Gold,true));return bar;
    }
    void Note(string s)=>MessageBox.Show(this,s,"Суфлёр",MessageBoxButton.OK,MessageBoxImage.Information);
    bool Ask(string s)=>MessageBox.Show(this,s,"Суфлёр",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes;
    AppWindow(Library data,bool test=false){
        db=data;smoke=test;Title="Суфлёр   /   Сонграйтер     ·     2.1.7";Width=1220;Height=845;
        MinWidth=850;MinHeight=570;Background=Ink;Foreground=Paper;FontFamily=new FontFamily("Segoe UI");
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(SystemParameters.WorkArea.Height<Height||SystemParameters.WorkArea.Width<Width)WindowState=WindowState.Maximized;
        MatchRu.Configure(db.Pronunciation);
        saveDelay.Tick+=(_,_)=>{saveDelay.Stop();Save();};
        Closing+=(_,_)=>{Stop();if(editing)Draft();Save();};
        PreviewKeyDown+=KeyDownApp;
        Home();
    }
    void Save(){
        if(smoke)return;
        try{db.Save();}catch(Exception e){Note("Не удалось сохранить библиотеку. Скачай копию в JSON.\n"+e.Message);}
    }
    void Delay(){saveDelay.Stop();saveDelay.Start();}
    void Draft(){
        if(smoke||!editing)return;
        try{
            Directory.CreateDirectory(Library.Folder);
            File.WriteAllText(draftPath,JsonSerializer.Serialize(new Project{Title=nameField.Text,Script=scriptField.Text},Library.Json));
        }catch(Exception e){Note("Сохрани текст отдельно.\n"+e.Message);}
    }
    void Home(){
        Stop();if(full)ToggleFocus();
        if(project!=null)Save();
        project=null;editing=false;
        root=new DockPanel{Margin=new Thickness(32,22,32,24)};
        Put(root,Bar("◖  СУФЛЁР     /     СОНГРАЙТЕР",B("＋ Новый проект",()=>Edit(null),true),B("Микрофон",()=>Settings(true)),B("Настройки",()=>Settings(false))));
        var hero=Stack(T("Что будем читать?",40,Paper,true),T("Вставь текст от GPT или продолжи с сохранённой реплики.",17,Muted));
        hero.Margin=new Thickness(4,8,0,22);Put(root,hero);
        var center=new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.12,GridUnitType.Star)});
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var left=new DockPanel();
        Put(left,T("Быстрый старт",23,Paper,true));
        var box=Input("",true);
        box.ToolTip="Вставь сценарий сюда, чтобы начать без подготовки";
        if(!smoke&&File.Exists(draftPath)){
            try{var draft=JsonSerializer.Deserialize<Project>(File.ReadAllText(draftPath),Library.Json);
                if(draft!=null&&(!string.IsNullOrWhiteSpace(draft.Script)||!string.IsNullOrWhiteSpace(draft.Title)))
                    Put(left,B("Продолжить несохранённый текст",()=>Edit(null,draft.Script,draft.Title)));
            }catch{}
        }
        Put(left,T("Текст сценария",14,Muted));
        Put(left,Stack(Row(B("Вставить",()=>box.Paste()),B("Файл",()=>LoadText(box)),B("Пример",()=>{if(box.Text==""||Ask("Заменить введённый текст примером?"))box.Text=Example;})),
            Row(B("Создать и читать",()=>{if(string.IsNullOrWhiteSpace(box.Text)){Edit(null);return;}Create(null,TextTools.Title(box.Text),box.Text,true);},true),B("Инструкция для GPT",ShowPrompt))),Dock.Bottom);
        Put(left,box);
        var right=new DockPanel();var content=new StackPanel();
        Put(right,T("Мои проекты   /   "+db.Projects.Count,22,Paper,true));
        query=Input("");query.ToolTip="Поиск по названию";
        if(db.Projects.Count>=4){Put(right,T("Поиск",13,Muted));Put(right,query);}
        Put(right,Row(B("Скачать архив",Backup),B("Импорт JSON",Restore)),Dock.Bottom);
        Put(right,new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Refresh(){
            content.Children.Clear();
            foreach(var p in db.Projects.Where(x=>x.Title.Contains(query.Text,StringComparison.CurrentCultureIgnoreCase)).OrderByDescending(x=>x.Changed)){
                var lineRow=new DockPanel{Margin=new Thickness(0,5,0,6)};
                Put(lineRow,Row(B("•••",()=>Manage(p),false,"Действия с проектом")),Dock.Right);
                var open=B("",()=>{if(Parse(p.Script).Count==0)Edit(p);else Read(p);});
                open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                open.Content=Stack(T(p.Title,17,Paper,true),T(string.IsNullOrWhiteSpace(p.Script)?"Черновик":$"Реплика {p.At+1}    /    Снято разделов {p.Done.Count}",13,Gold));
                Put(lineRow,open);content.Children.Add(lineRow);
            }
            if(content.Children.Count==0)content.Children.Add(Stack(T(query.Text.Length>0?"Нет совпадений":"Первый сценарий",21,Gold,true),T("Вверху выбери «Новый проект». Можно сохранить одно название и вернуться к тексту позже.",16,Muted),B("Открыть пример",()=>Edit(null,Example,"Проверяем звук"))));
        }
        query.TextChanged+=(_,_)=>Refresh();Refresh();
        center.Children.Add(Card(left));var rightCard=Card(right);Grid.SetColumn(rightCard,1);center.Children.Add(rightCard);
        Put(root,T("Распознавание работает на этом компьютере. Видео и звук для выпуска записывай отдельно.",13,Muted),Dock.Bottom);
        Put(root,center);Content=root;
    }
    void ShowPrompt(){
        var d=Dialog("Инструкция для GPT",700,540);
        var body=new DockPanel{Margin=new Thickness(24)};
        var box=Input(Prompt+"\n\n"+Example,true);box.IsReadOnly=true;
        Put(body,T("Добавь эти правила в инструкции помощника",20,Gold,true));
        Put(body,Row(B("Скопировать",()=>{box.SelectAll();box.Copy();d.Close();},true),B("Закрыть",d.Close)),Dock.Bottom);
        Put(body,box);d.Content=body;d.ShowDialog();
    }
    Window Dialog(string caption,double width,double height)=>new Window{Owner=this,Title=caption,WindowStartupLocation=WindowStartupLocation.CenterOwner,Width=Math.Min(width,SystemParameters.WorkArea.Width),Height=Math.Min(height,SystemParameters.WorkArea.Height),Background=Ink,Foreground=Paper,FontFamily=FontFamily,MinWidth=500,MinHeight=420};
    void LoadText(TextBox box){
        var file=new OpenFileDialog{Filter="Текст сценария|*.txt;*.md"};
        if(file.ShowDialog()==true){
            if(box.Text.Length>0&&!Ask("Заменить текст в этом поле содержимым файла?"))return;
            string s=File.ReadAllText(file.FileName);
            if(s.Length>150000){Note("Раздели текст на части до 150 000 знаков.");return;}
            box.Text=s;box.ScrollToHome();
        }
    }
    void Manage(Project p){
        var d=Dialog("Мои проекты",560,440);
        d.Content=Card(Stack(T(p.Title,22,Gold,true),T("При изменении сценария отметки съёмки и позиция сбросятся. Можно создать отдельную версию.",15,Muted),
            Row(B("Править",()=>{d.Close();Edit(p);},true),B("Создать копию",()=>{d.Close();Edit(null,p.Script,p.Title+" · копия");})),
            Row(B("Сохранить текст",()=>{
                var file=new SaveFileDialog{Filter="Текст|*.txt",FileName="Сценарий.txt"};
                if(file.ShowDialog(d)==true)File.WriteAllText(file.FileName,p.Script,Encoding.UTF8);
            }),B("Удалить",()=>{if(!Ask("Удалить из библиотеки «"+p.Title+"»?"))return;db.Projects.Remove(p);Save();d.Close();Home();})),B("Готово",d.Close)));
        d.ShowDialog();
    }
    void Backup(){
        var file=new SaveFileDialog{Filter="Проекты|*.json",FileName="Суфлёр "+DateTime.Now.ToString("yyyy-MM-dd")+".json"};
        if(file.ShowDialog(this)==true)File.WriteAllText(file.FileName,JsonSerializer.Serialize(new{Projects=db.Projects},Library.Json),Encoding.UTF8);
    }
    void Restore(){
        var file=new OpenFileDialog{Filter="Проекты|*.json"};
        if(file.ShowDialog(this)!=true)return;
        try{
            if(new FileInfo(file.FileName).Length>50_000_000)throw new InvalidDataException("Выбери файл размером до 50 МБ.");
            var ps=Library.Import(File.ReadAllText(file.FileName));
            if(!Ask("Добавить копии проектов? Количество — "+ps.Count))return;
            foreach(var p in ps){p.Title=Unique(p.Title,null);db.Projects.Insert(0,p);}
            Save();Home();
        }catch(Exception e){Note("Не удалось открыть архив.\n"+e.Message);}
    }
    string Unique(string title,Project current){
        string t=title.Trim();if(t.Length>145)t=t[..145];string chosen=t;int n=2;
        while(db.Projects.Any(p=>p!=current&&string.Equals(p.Title,chosen,StringComparison.CurrentCultureIgnoreCase)))chosen=t+" · "+n++;
        return chosen;
    }
    void Edit(Project p,string script="",string title=""){
        Stop();if(full)ToggleFocus();
        editing=true;
        var layout=new DockPanel{Margin=new Thickness(38,28,38,28)};
        nameField=Input(p?.Title??title);
        scriptField=Input(p?.Script??script,true);
        var info=T("",15,Muted);
        void Refresh(){
            int n=Parse(scriptField.Text).Count;
            info.Text=n==0?"Укажи название, чтобы оставить черновик.":"Реплик и действий — "+n+"     /     "+scriptField.Text.Length+" знаков";
        }
        scriptField.TextChanged+=(_,_)=>Refresh();Refresh();
        void Leave(){Draft();editing=false;Home();}
        Put(layout,Bar(p==null?"Новый проект":"Изменить проект",B("К проектам",Leave),B("Инструкция для GPT",ShowPrompt)));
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
        if(read&&Parse(s).Count==0){Note("Нужна хотя бы одна реплика. Для черновика нажми «Сохранить в проекты».");return;}
        var p=old??new Project();
        p.Title=Unique(title,p);
        if(p.Script!=s){p.At=0;p.Done.Clear();}
        p.Script=s;p.Changed=DateTime.Now;
        if(old==null)db.Projects.Insert(0,p);
        Save();
        if(editing&&!smoke&&File.Exists(draftPath))File.Delete(draftPath);
        editing=false;
        if(read)Read(p);else Home();
    }
    void Read(Project p){
        Stop();project=p;editing=false;cues=Parse(p.Script);p.Changed=DateTime.Now;
        if(cues.Count==0){Edit(p);return;}
        root=new DockPanel{Margin=new Thickness(25,16,25,18)};
        nav=Bar(p.Title,B("← Проекты",Home),B("Микрофон",()=>Settings(true)),B("Настройки",()=>Settings(false)),B("На весь экран  F",ToggleFocus));
        Put(root,nav);
        list=new ListBox{Background=Panel,BorderThickness=new Thickness(0),Foreground=Paper,Padding=new Thickness(6),Width=218,FontSize=14};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        foreach(var grp in cues.Select((c,i)=>(c,i)).GroupBy(x=>x.c.Block)){
            int start=grp.First().i;
            var li=new ListBoxItem{Content=T(grp.First().c.Section.Replace(" | ","\n"),14,Paper,true),Tag=start,Padding=new Thickness(9),Margin=new Thickness(1,4,1,4),Cursor=Cursors.Hand};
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
        var bar=new DockPanel();Put(bar,done,Dock.Right);Put(bar,header);scriptHead=bar;
        Put(body,scriptHead);
        status=T("",15,Green,true);index=T("",14,Muted);
        meter=new ProgressBar{Width=85,Height=6,Minimum=0,Maximum=1,Background=Soft,Foreground=Green,BorderThickness=new Thickness(0),Margin=new Thickness(8)};
        var info=new DockPanel();Put(info,index,Dock.Right);Put(info,Row(status,meter));Put(body,info);
        feedback=T("",14,Muted);feedback.HorizontalAlignment=HorizontalAlignment.Center;
        go=B("По голосу",ToggleMic,true);go.MinWidth=162;
        var controls=Row(B("А−",()=>Size(-4)),B("А+",()=>Size(4)),B("‹",()=>Jump(line-1),false,"Предыдущая реплика"),go,
            B("›",()=>Jump(line+1),false,"Следующая реплика"),B("↻",()=>Jump(line),false,"Повторить реплику"),B("Вид",()=>Settings(false)),B("⛶",ToggleFocus,false,"Полноэкранный режим"));
        controls.HorizontalAlignment=HorizontalAlignment.Center;
        upcoming=T("",17,Muted);tip=T("",16,Gold);
        Put(body,Stack(upcoming,tip,controls,feedback),Dock.Bottom);
        paper=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        scroller=new ScrollViewer{Content=paper,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        Put(body,Card(scroller,23));Put(root,body);Content=root;
        Jump(Math.Clamp(p.At,0,cues.Count-1));Save();
    }
    void Size(double diff){
        db.Font=Math.Clamp(db.Font+diff,24,104);
        foreach(var w in words)w.FontSize=db.Font;
        Delay();ScrollToWord();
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
        tip.Text=db.Tips?c.Hint:"";
        tip.Visibility=tip.Text==""?Visibility.Collapsed:Visibility.Visible;
        upcoming.Text=line+1<cues.Count?"Дальше    "+cues[line+1].Text:"Конец сценария";
        upcoming.TextTrimming=TextTrimming.CharacterEllipsis;upcoming.TextWrapping=TextWrapping.NoWrap;
        upcoming.Visibility=db.Next?Visibility.Visible:Visibility.Collapsed;
        go.IsEnabled=!c.Screen;
    }
    void Draw(int n){
        line=n;project.At=n;Delay();Labels();
        words.Clear();paper.Children.Clear();
        paper.LayoutTransform=mirror?new ScaleTransform(-1,1):Transform.Identity;
        int j=0;
        foreach(string token in MatchRu.Words(cues[n].Text)){
            var w=T(token,db.Font,Paper,true);int pos=j++;
            w.Margin=new Thickness(1,3,Math.Round(db.Font*.23),4);
            if(!cues[n].Screen){
                w.Cursor=Cursors.Hand;w.ToolTip="Читать отсюда";
                w.MouseLeftButtonUp+=(_,_)=>{
                    bool resume=voice!=null;Stop();complete=false;
                    pending=stable=confirmed=basis+pos;PaintWords(true);if(resume)ToggleMic();
                };
            }
            words.Add(w);paper.Children.Add(w);
        }
        scroller.ScrollToTop();
        PaintWords(true);
    }
    void Jump(int n){
        if(n<0||n>=cues.Count)return;
        Stop();complete=false;basis=pending=stable=confirmed=0;
        Draw(n);go.Content="По голосу";
        feedback.Text=cues[n].Screen?"Действие на экране. Листай стрелками вручную.":"Нажми «По голосу» и дождись статуса «Слушаю».";
    }
    void PaintWords(bool reset=false){
        int count=pending-basis,solid=stable-basis;
        for(int i=0;i<words.Count;i++){
            var w=words[i];bool spoken=i<solid,now=i==count&&!cues[line].Screen;
            double opacity=spoken&&db.Mark==0?0:i<count&&i>=solid ? .54 : 1;
            if(reset||w.Tag is not double prev||prev!=opacity){
                var old=w.Opacity;
                w.BeginAnimation(OpacityProperty,null);
                w.Opacity=opacity;w.Tag=opacity;
                if(!reset&&opacity==0){
                    var effect=new DoubleAnimation(old,0,TimeSpan.FromMilliseconds(db.Fade switch{0=>175,2=>910,_=>460})){FillBehavior=FillBehavior.Stop};
                    w.BeginAnimation(OpacityProperty,effect);
                }
            }
            w.Foreground=now?Gold:i<count?Paint("#b99971"):Paper;
            w.TextDecorations=now?TextDecorations.Underline:spoken&&db.Mark==2?TextDecorations.Strikethrough:null;
        }
        ScrollToWord();
    }
    void ScrollToWord(){
        Dispatcher.InvokeAsync(()=>{
            if(project==null||words.Count==0)return;
            var w=words[Math.Clamp(pending-basis,0,words.Count-1)];
            if(!w.IsLoaded)return;
            var y=w.TranslatePoint(new Point(0,0),scroller).Y;
            if(y<0||y+w.ActualHeight>scroller.ViewportHeight)
                scroller.ScrollToVerticalOffset(Math.Max(0,scroller.VerticalOffset+y-scroller.ViewportHeight*.25));
        },DispatcherPriority.Loaded);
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
    void ApplySpeech(string raw,bool final){
        if(string.IsNullOrWhiteSpace(raw)&&(!final||pending==confirmed))return;
        int previous=pending,wasConfirmed=confirmed;
        pending=MatchRu.Align(tokens,confirmed,raw);
        stable=final?pending:Math.Max(confirmed,Math.Min(pending,Math.Max(previous,pending-1)));
        if(!final&&pending>confirmed&&Array.IndexOf(ends,pending)>=0)stable=Math.Min(stable,pending-1);
        if(final)confirmed=pending;
        int at=final?confirmed:Math.Max(confirmed,pending-1);
        int relative=0;
        while(relative+1<ends.Length&&ends[relative]<=at)relative++;
        basis=relative==0?0:ends[relative-1];
        if(line!=relative+first)Draw(relative+first);else PaintWords();
        if(final&&confirmed==tokens.Length){
            int all=confirmed;
            Stop();pending=stable=confirmed=all;PaintWords(true);complete=true;status.Text="Раздел прочитан";go.Content="Ещё раз";
            feedback.Text=limit<cues.Count?"Нажми › для следующего раздела.":"Сценарий прочитан. Проверь запись.";
            return;
        }
        string heard=Transcript(raw);
        if(pending>=tokens.Length)feedback.Text="Проверяю окончание…";
        else if(raw.Replace("[unk]","").Trim().Length==0)
            feedback.Text="Звук есть, слова не разобраны. Повтори с «"+tokens[pending]+"».";
        else if(final&&pending==wasConfirmed)
            feedback.Text="Распознано «"+heard+"». Жду «"+tokens[pending]+"». Можно нажать на нужное слово.";
        else feedback.Text="Распознано «"+heard+"»";
    }
    void Stop(){
        var old=voice;voice=null;ready=false;probe=false;
        old?.Dispose();
        if(go!=null){
            go.Content="По голосу";meter.Value=0;status.Text="Микрофон выключен";
            if(project!=null&&old!=null&&words.Count>0){
                confirmed=stable=pending=Math.Max(basis,Math.Min(pending,basis+words.Count-1));
                PaintWords(true);
                status.Text="Пауза";go.Content="Продолжить";feedback.Text="Остановились на выделенном слове.";
            }
        }
    }
    int DeviceIndex(){
        var ds=Voice.Devices();
        int i=Array.IndexOf(ds,db.Device);
        if(!string.IsNullOrWhiteSpace(db.Device)&&i<0)throw new InvalidOperationException("Выбранный вход недоступен. Открой «Микрофон» и выбери другой.");
        return Math.Max(0,i)-1;
    }
    void ToggleMic(){
        if(project==null||cues[line].Screen)return;
        if(voice!=null){Stop();return;}
        if(complete){
            int a=line;
            while(a>0&&cues[a-1].Block==cues[line].Block)a--;
            Jump(a);
        }
        int offset=Math.Clamp(pending-basis,0,Math.Max(0,words.Count-1));
        first=line;limit=line+1;
        while(limit<cues.Count&&cues[limit].Block==cues[line].Block)limit++;
        var group=cues.Skip(line).Take(limit-line).Select(c=>MatchRu.Words(c.Text)).ToList();
        int sum=0;ends=group.Select(g=>sum+=g.Length).ToArray();
        tokens=group.SelectMany(x=>x).ToArray();
        basis=0;stable=confirmed=pending=offset;
        if(tokens.Length==0)return;
        StartMic(tokens);
    }
    async void StartMic(string[] input,Action<double> calibration=null,Action<string> notify=null,Action<string,bool> sample=null,Action onReady=null){
        Voice v=null;
        void Error(string s){
            if(v!=voice)return;
            Stop();
            string msg="Не удалось запустить распознавание. "+s;
            if(notify!=null)notify(msg);else{feedback.Text=msg;status.Text="Голос выключен";}
        }
        try{
            v=new Voice(DeviceIndex(),db.Room);voice=v;
            probe=input==null;
            if(!probe){status.Text="Загружаю словарь…";feedback.Text="Дождись статуса «Слушаю»";go.Content="Отмена";}
            v.Level+=x=>Dispatcher.InvokeAsync(()=>{if(v==voice){if(calibration!=null)calibration(x);else meter.Value=x;}});
            v.Heard+=(s,f)=>Dispatcher.InvokeAsync(()=>{if(v!=voice)return;if(sample!=null)sample(s,f);else Hear(s,f);});
            v.Failed+=s=>Dispatcher.InvokeAsync(()=>Error(s));
            await v.Start(input??MatchRu.Words(TestPhrase));
            if(v!=voice)return;
            ready=true;onReady?.Invoke();
            if(!probe){status.Text="Слушаю";go.Content="Пауза";feedback.Text="Читай с выделенного слова.";}
        }catch(Exception e){Error(e.Message);}
    }
    void ToggleFocus(){
        if(project==null||editing)return;
        if(!full){saved=WindowState;WindowState=WindowState.Normal;WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;}
        else{WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;WindowState=saved;}
        full=!full;nav.Visibility=list.Visibility=scriptHead.Visibility=full?Visibility.Collapsed:Visibility.Visible;
    }
    void KeyDownApp(object sender,KeyEventArgs e){
        if(project==null||editing||e.IsRepeat||Keyboard.Modifiers!=ModifierKeys.None)return;
        switch(e.Key){
            case Key.F: ToggleFocus();break;
            case Key.Escape: if(full)ToggleFocus();break;
            case Key.Left: Jump(line-1);break;
            case Key.Right: Jump(line+1);break;
            case Key.R: Jump(line);break;
            case Key.Space: ToggleMic();break;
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
            var names=Voice.Devices();
            devices=Choose("Устройство ввода",names,Array.IndexOf(names,db.Device));
            var room=Check("Убирать гул и усиливать тихую речь",db.Room);
            var scale=new ProgressBar{Minimum=0,Maximum=1,Height=11,Background=Soft,Foreground=Green,BorderThickness=new Thickness(0),Margin=new Thickness(5,15,5,12)};
            var report=T("Нажми «Начать пробу» и дождись сигнала «Слушаю».",15,Paper);
            var heardText=T("Распознавание идёт на компьютере. Звук не сохраняется.",15,Muted);
            Add(scale);Add(report);Add(T("Скажи «"+TestPhrase+"»",21,Gold,true));Add(heardText);
            Button test=null;
            void Set(){db.Device=(string)devices.SelectedItem;db.Room=room.IsChecked==true;Save();}
            void End(string message){
                Stop();report.Text=message;heardText.Text="";scale.Value=0;test.Content="Начать пробу";devices.IsEnabled=room.IsEnabled=true;
            }
            test=B("Начать пробу",()=>{
                if(voice!=null){End("Проба завершена. Микрофон выключен.");return;}
                Set();devices.IsEnabled=room.IsEnabled=false;test.Content="Завершить пробу";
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
                },()=>{heardText.Text="Слушаю. Прочитай фразу целиком.";});
            },true);
            Add(Row(test,B("Готово",()=>{Set();window.Close();})));
        }else{
            Add(T("Настройки чтения",24,Gold,true));
            var mode=Choose("Прочитанные слова",new[]{"Скрывать","Закрашивать","Зачёркивать"},db.Mark);
            var fade=Choose("Скорость исчезновения",new[]{"Быстро","Плавно","Медленно"},db.Fade);
            var tips=Check("Показывать подсказки",db.Tips);
            var next=Check("Показывать следующую реплику",db.Next);
            var mir=Check("Зеркальное отражение",mirror);
            Add(T("Словарь произношения",17,Gold,true));
            Add(T("По одному слову в строке, например GPT = джи пи ти",14,Muted));
            var dict=Input(db.Pronunciation,true);dict.Height=115;Add(dict);
            Add(Row(B("Сохранить",()=>{
                try{MatchRu.Configure(dict.Text);}catch(Exception e){MessageBox.Show(window,e.Message);return;}
                db.Pronunciation=dict.Text;db.Mark=mode.SelectedIndex;db.Fade=fade.SelectedIndex;
                db.Tips=tips.IsChecked==true;db.Next=next.IsChecked==true;mirror=mir.IsChecked==true;Save();
                if(project!=null){Labels();paper.LayoutTransform=mirror?new ScaleTransform(-1,1):Transform.Identity;PaintWords(true);}
                window.Close();
            },true),B("Отмена",window.Close)));
        }
        window.Closed+=(_,_)=>{if(probe)Stop();};
        window.ShowDialog();
    }
    static void CheckBuild(){
        var path=Path.Combine(Environment.CurrentDirectory,"smoke.txt");
        void Check(bool ok,string what){
            if(!ok)throw new Exception("FAILED "+what);
            File.AppendAllText(path,"OK  "+what+Environment.NewLine);
        }
        var parsed=Parse(Example);
        Check(parsed.Count==6&&parsed.Count(c=>c.Screen)==2&&parsed.First().Hint.StartsWith("Посмотри"),"split GPT script / hint / screen");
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
        var screen=new AppWindow(l,true);
        screen.ShowInTaskbar=false;screen.Show();screen.UpdateLayout();screen.Read(p);screen.UpdateLayout();
        screen.first=0;screen.limit=2;screen.tokens=MatchRu.Words(screen.cues[0].Text+" "+screen.cues[1].Text);
        screen.ends=new[]{3,screen.tokens.Length};
        screen.pending=screen.stable=2;
        screen.PaintWords(true);
        Check(screen.words.Count==3&&screen.words[0].Opacity==0&&screen.words[2].Opacity==1,"fade read words");
        screen.Jump(1);Check(p.At==1,"manual forward");
        screen.Jump(0);Check(p.At==0,"manual back");
        screen.ToggleFocus();screen.ToggleFocus();
        screen.ApplySpeech("друзья всем",false);
        Check(screen.pending==2&&screen.stable>=1&&screen.line==0,"partial speech highlights without changing line");
        screen.ApplySpeech("друзья всем привет",true);
        Check(screen.line==1&&screen.confirmed==3&&screen.basis==3,"final greeting advances line");
        screen.ApplySpeech("",true);
        Check(screen.confirmed==3&&screen.line==1,"pause keeps position");
        screen.ApplySpeech("я говорю другие слова",true);
        Check(screen.line==1&&screen.confirmed==3,"different sentence cannot finish the script");
        screen.ApplySpeech("сегодня покажу как я проверяю звук перед записью",true);
        Check(screen.complete&&screen.words.All(w=>w.Opacity==0),"end of section hides spoken words");
        string fixture=Environment.GetEnvironmentVariable("SUFLER_SPEECH_TEST");
        if(!string.IsNullOrEmpty(fixture)){
            var pcm=File.ReadAllBytes(fixture);
            Check(pcm.Length>16000 && pcm.Length%2==0,"synthetic Russian PCM, 16 kHz");
            foreach(bool improve in new[]{true,false}){
                screen.Jump(0);
                screen.first=0;screen.limit=2;
                bool moved=false;
                double peak=0;
                using var decoder=Voice.Make(Voice.ModelInstance.Value,screen.tokens);
                Voice.Decode(decoder,pcm.Chunk(2048),improve,()=>false,x=>peak=Math.Max(peak,x),(raw,final)=>{
                    if(!string.IsNullOrWhiteSpace(raw))File.AppendAllText(path,(final?"final ":"partial ")+raw+Environment.NewLine);
                    screen.ApplySpeech(raw,final);
                    moved|=screen.pending>0;
                });
                Check(peak>.1&&moved,"sound meter and words react, filtering "+improve);
                Check(screen.line==1&&screen.confirmed==3&&screen.basis==3,"Russian audio advances from greeting to second cue");
            }
        }
        screen.Home();screen.Edit(p);screen.UpdateLayout();screen.Close();
        Check(true,"desktop UI and fullscreen");
    }
    [STAThread]
    public static int Main(string[] args){
        bool test=args.Contains("--smoke-test");
        try{
            var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
            if(test){CheckBuild();return 0;}
            app.DispatcherUnhandledException+=(_,e)=>{
                MessageBox.Show(e.Exception.Message,"Суфлёр",MessageBoxButton.OK,MessageBoxImage.Warning);e.Handled=true;
            };
            return app.Run(new AppWindow(Library.Load()));
        }catch(Exception ex){
            if(test)File.AppendAllText(Path.Combine(Environment.CurrentDirectory,"smoke.txt"),ex.ToString());
            else MessageBox.Show("Не удалось открыть суфлёр.\n"+ex.Message+"\nБиблиотека хранится в "+Library.Folder,"Суфлёр");
            return 1;
        }
    }
}