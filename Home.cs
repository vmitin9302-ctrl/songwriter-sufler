using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;
using static Studio.TextTools;

namespace Studio;

sealed partial class AppWindow {
    // Use the actual client size in DIPs. A change of monitor, scaling, or
    // taskbar position invalidates measure without rebuilding the text editor.
    sealed class HomeFrame : Grid {
        public Action<double,double> Resize {get;init;}
        int previous=-1;
        protected override Size MeasureOverride(Size available){
            int next=(available.Width<780?1:0)|(available.Height<420?2:0)|
                (available.Width<1090?4:0)|(available.Height<700?8:0)|
                (available.Height<535?16:0)|(available.Width<920?32:0);
            if(next!=previous){
                previous=next;
                Resize(available.Width,available.Height);
            }
            return base.MeasureOverride(available);
        }
    }

    HomeFrame BuildHome(Project draft,string notice,Action<FrameworkElement,List<Button>,TextBox,Grid,ScrollViewer,Action<string>> inspect=null){
        var buttons=new List<Button>();
        Button ActionButton(string title,Action act,bool primary=false,string tooltip=null){
            var item=B(title,act,primary,tooltip);
            buttons.Add(item);
            return item;
        }
        var home=new DockPanel();
        var studio=T("СОНГРАЙТЕР   /   СУФЛЁР",18,Gold,true);
        studio.TextWrapping=TextWrapping.NoWrap;studio.TextTrimming=TextTrimming.CharacterEllipsis;
        var version=T("СТУДИЯ     5.4.3",11,Muted,true);
        var top=new DockPanel();
        Put(top,Row(ActionButton("＋ Новый проект",()=>Edit(null),true),
            ActionButton("Микрофон",()=>Settings(true)),ActionButton("Настройки",()=>Settings(false))),Dock.Right);
        Put(top,Stack(studio,version));Put(home,top);
        var center=new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.04,GridUnitType.Star)});
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var left=new DockPanel();
        var leftTitle=T("Быстрый старт",25,Paper,true);Put(left,leftTitle);
        var box=ScriptInput(quickText,"Сценарий для быстрого старта");box.FontSize=19;
        box.ToolTip="Вставь текст помощника или открой файл со сценарием";
        if(draft!=null&&(!string.IsNullOrWhiteSpace(draft.Script)||!string.IsNullOrWhiteSpace(draft.Title)))
            Put(left,ActionButton("Продолжить несохранённый текст",()=>Edit(null,draft.Script,draft.Title,true)));
        var guide=T("Вставь текст от GPT или открой файл со сценарием.",14,Muted);Put(left,guide);
        box.TextChanged+=(_,_)=>{quickText=box.Text;QueueDraft();};
        Put(left,Stack(Row(ActionButton("Вставить",()=>box.Paste()),ActionButton("Файл",()=>LoadText(box)),ActionButton("Пример",()=>{if(box.Text==""||Ask("Заменить введённый текст примером?"))box.Text=Example;})),
            Row(ActionButton("Создать и читать",()=>{if(string.IsNullOrWhiteSpace(box.Text)){Edit(null);return;}Create(null,TextTools.Title(box.Text),box.Text,true);},true),ActionButton("Инструкция для GPT",ShowPrompt))),Dock.Bottom);
        Put(left,box);
        var right=new DockPanel();
        var head=new DockPanel();Put(head,T(db.Projects.Count.ToString("00",System.Globalization.CultureInfo.InvariantCulture),18,Gold,true),Dock.Right);
        var rightTitle=T("Мои проекты",25,Paper,true);Put(head,rightTitle);
        Put(right,head);
        var chrome=LivePanel(ActionButton,out var chromeTitle,out var chromeProject);Put(right,chrome);
        var field=Named(Input(""),"Поиск проектов по названию");field.ToolTip="Поиск по названию";
        if(db.Projects.Count>=4){
            var search=new DockPanel();Put(search,T("Поиск",14,Muted,true),Dock.Left);Put(search,field);Put(right,search);
        }
        Put(right,Row(ActionButton("Скачать архив",Backup,false,"Сохранённые проекты, позиции и снятые разделы. Карта, настройки и несохранённый текст не входят."),
            ActionButton("Импорт JSON",Restore,false,"Добавить копии из JSON или ZIP")),Dock.Bottom);
        FrameworkElement ProjectCard(Project p){
            var lineRow=new DockPanel{Margin=new Thickness(0,2,0,2)};
            var menu=B("•••",()=>Manage(p),false,"Действия с проектом");
            menu.VerticalAlignment=VerticalAlignment.Top;menu.Padding=new Thickness(10,6,10,6);
            Put(lineRow,menu,Dock.Right);
            var open=B("",()=>Read(p));
            open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            open.Padding=new Thickness(9,6,9,6);
            var name=T(p.Title,17,Paper,true);name.MaxHeight=48;name.Margin=new Thickness(3,1,3,2);name.TextTrimming=TextTrimming.CharacterEllipsis;
            string progress=string.IsNullOrWhiteSpace(p.Script)?"Черновик":$"Реплика {p.At+1}   ·   Слово {p.Word+1}";
            var subtitle=T(progress+"   /   "+p.Changed.ToString("dd.MM.yy",System.Globalization.CultureInfo.InvariantCulture),13,Muted);
            subtitle.Margin=new Thickness(3,2,3,2);
            var label=Stack(name,subtitle);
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
        var showExample=ActionButton("Открыть пример",()=>Edit(null,Example,"Проверяем звук"));
        var empty=Stack(emptyTitle,hint,showExample);
        var host=new Grid();host.Children.Add(cards);host.Children.Add(empty);Put(right,host);
        var ordered=db.Projects.OrderByDescending(x=>x.Changed).ToArray();
        var filter=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(130)};
        void Refresh(){
            filter.Stop();
            string filterText=field.Text.Trim();
            var matches=filterText.Length==0?ordered:ordered.Where(p=>p.Title.Contains(filterText,StringComparison.CurrentCultureIgnoreCase)).ToArray();
            cards.ItemsSource=matches;
            cards.Visibility=matches.Length==0?Visibility.Collapsed:Visibility.Visible;
            empty.Visibility=matches.Length==0?Visibility.Visible:Visibility.Collapsed;
            showExample.Visibility=filterText.Length==0?Visibility.Visible:Visibility.Collapsed;
            emptyTitle.Text=filterText.Length>0?"Нет совпадений":"Первый сценарий";
            hint.Text=filterText.Length>0?"Попробуй другую часть названия.":"Открой пример, нажми «По голосу» и прочитай приветствие.";
        }
        filter.Tick+=(_,_)=>Refresh();
        field.TextChanged+=(_,_)=>{filter.Stop();filter.Start();};
        field.Unloaded+=(_,_)=>filter.Stop();Refresh();
        var leftCard=Card(left);var rightCard=Card(right);
        center.Children.Add(leftCard);center.Children.Add(rightCard);Grid.SetColumn(rightCard,1);
        center.RowDefinitions.Add(new RowDefinition());
        center.RowDefinitions.Add(new RowDefinition{Height=new GridLength(0)});
        var description=string.IsNullOrWhiteSpace(notice)
            ?"Микрофон работает локально. Видео и звук для выпуска записывай отдельно.":notice;
        var foot=T(description,13,Muted);
        foot.ToolTip=description;
        foot.TextTrimming=TextTrimming.CharacterEllipsis;
        foot.TextWrapping=TextWrapping.NoWrap;
        var viewport=new ScrollViewer{Content=center,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        Put(home,foot,Dock.Bottom);
        Put(home,viewport);
        static Visibility Show(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
        void Resize(double width,double height){
            bool stack=width<780,shortPage=height<420;
            bool compact=width<1090||height<700;
            bool dense=height<535||width<920;
            // Use a single page for the two cards. Only exceptionally small
            // work areas need an outer scroller. Never set a desktop minimum.
            bool outer=stack||shortPage;
            viewport.VerticalScrollBarVisibility=outer?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            center.MinHeight=stack?940:shortPage?430:0;
            center.ColumnDefinitions[1].Width=stack?new GridLength(0):new GridLength(1,GridUnitType.Star);
            center.RowDefinitions[1].Height=stack?new GridLength(1.24,GridUnitType.Star):new GridLength(0);
            Grid.SetColumn(rightCard,stack?0:1);Grid.SetRow(rightCard,stack?1:0);
            // A finite height keeps the project list virtualized in the fallback.
            center.Height=outer?center.MinHeight:double.NaN;
            home.Margin=dense?new Thickness(8,5,8,5):compact?new Thickness(16,10,16,8):new Thickness(26,18,26,14);
            top.Margin=new Thickness(3,0,3,dense?2:compact?6:12);
            studio.FontSize=dense?15:18;
            version.Visibility=Show(!compact);
            studio.Visibility=Show(!stack);
            var pad=new Thickness(dense?8:compact?12:17);
            leftCard.Padding=rightCard.Padding=pad;
            leftTitle.FontSize=rightTitle.FontSize=dense?20:compact?22:25;
            field.FontSize=compact?14:16;field.Padding=new Thickness(10,compact?5:8,10,compact?5:8);
            guide.Visibility=Show(!dense);
            chrome.Padding=new Thickness(dense?3:compact?6:10);
            chromeTitle.Visibility=Show(!dense);
            chromeProject.Visibility=Show(!dense&&chromeProject.Text.Length!=0);
            box.Padding=compact?new Thickness(9,7,9,7):new Thickness(14,11,14,11);
            foot.Margin=new Thickness(5,dense?1:4,5,1);
            emptyTitle.FontSize=dense?16:20;
            hint.Visibility=Show(!dense);
            foreach(var b in buttons){
                b.Padding=dense?new Thickness(6,4,6,4):compact?new Thickness(9,6,9,6):new Thickness(14,9,14,9);
                b.MinHeight=dense?32:compact?36:40;
                b.Margin=new Thickness(dense?2:compact?3:4);
                b.FontSize=dense?13:compact?14:15;
            }
        }
        var frame=new HomeFrame{Resize=Resize,UseLayoutRounding=true};
        frame.Children.Add(home);
        inspect?.Invoke(frame,buttons,box,host,viewport,value=>{
            field.Text=value;Refresh();
            if(cards.Items.Count!=(value==""?ordered.Length:value=="репетиция"?1:0))
                throw new InvalidOperationException("Search result mismatch");
        });
        return frame;
    }

    // Run the same controls at different client sizes regardless of the CI
    // monitor. Canvas gives its child an independent logical size, even if it
    // extends beyond the desktop. Do not drive Chrome or touch a real library.
    static readonly string[] SearchProbes=["нет совпадений","репетиция",""];
    void CheckHome(Action<bool,string> check){
        var original=db.Projects;
        var previous=Content;
        var hostCanvas=new Canvas();
        Content=hostCanvas;
        try{
            foreach(int count in new[]{0,3,4,128}){
                db.Projects=Enumerable.Range(1,count).Select(i=>new Project{
                    Title=i switch{1=>"Новогодний обзор · 2027",2=>"Репетиция в Chrome",3=>"Обзор студии звука",_=>new string('Ш',150)+i},
                    Changed=new DateTime(2026,12,28,0,0,0,DateTimeKind.Local).AddDays(1-i),
                    Script=i==1?"Конкурс.\n@ФОТОКОНКУРС\nАртист.\n@АРТИСТ\nСтраница.\n@СТРАНИЦА_ПЕСНИ":"Сценарий."
                }).ToList();
                var draft=count==0?null:new Project{Title="Черновик",Script="Текст"};
                BuildHome(draft,count==3?"":"Данные скопированы. "+new string('Ш',300),(frame,buttons,box,host,viewport,search)=>{
                    hostCanvas.Children.Add(frame);
                    var text="Друзья, всем привет!\nСегодня покажу, как открыть раздел с песнями.\n@ПЕСНИ";
                    box.Text=text;
                    box.Select(2,5);
                    foreach(var (w,h) in new[]{(1280,649),(960,487),(840,510),(1092,535),(1366,700),
                        (1024,564),(800,430),(1536,780),(720,520),(1280,649)}){
                        frame.Width=w;frame.Height=h;hostCanvas.UpdateLayout();
                        bool Fits(Button b){
                            var point=b.TranslatePoint(new Point(0,0),frame);
                            var label=new TextBlock{Text=(string)b.Content,FontFamily=b.FontFamily,FontSize=b.FontSize,FontWeight=b.FontWeight};
                            label.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                            return point.X>=-1&&point.Y>=-1&&point.X+b.ActualWidth<=w+1&&point.Y+b.ActualHeight<=h+1
                                &&b.ActualWidth+1>=label.DesiredSize.Width+b.Padding.Left+b.Padding.Right&&b.ActualHeight+1>=label.DesiredSize.Height;
                        }
                        if(count==3&&w==1280&&Environment.GetEnvironmentVariable("SUFLER_TEST_LAYOUT")=="1"){
                            var bitmap=new RenderTargetBitmap(w*3/2,(h*3+1)/2,144,144,PixelFormats.Pbgra32);
                            bitmap.Render(frame);
                            var png=new PngBitmapEncoder();
                            png.Frames.Add(BitmapFrame.Create(bitmap));
                            using var output=System.IO.File.Create("home-150.png");
                            png.Save(output);
                        }
                        bool normal=w>=780;
                        var visible=buttons.Where(b=>b.IsVisible).ToList();
                        bool fit=normal?viewport.ComputedVerticalScrollBarVisibility!=Visibility.Visible&&
                            visible.Count>=14&&visible.All(Fits)&&box.ActualHeight>=65&&host.ActualHeight>=54:
                            viewport.ScrollableHeight>0;
                        check(fit&&box.Text==text&&box.SelectionStart==2&&box.SelectionLength==5,
                            $"home layout {w}x{h} projects={count} controls={visible.Count} text={box.ActualHeight:0} list={host.ActualHeight:0} "+
                            string.Join(",",visible.Where(b=>normal&&!Fits(b)).Select(b=>b.Content)));
                    }
                    if(count>=4){
                        frame.Width=1092;frame.Height=535;
                        foreach(string value in SearchProbes){
                            search(value);hostCanvas.UpdateLayout();
                            check(host.ActualHeight>=80&&box.Text==text&&box.SelectionLength==5,
                                $"home filter {value.Length} projects={count} list={host.ActualHeight:0}");
                        }
                    }
                    hostCanvas.Children.Clear();
                });
            }
        }finally{
            db.Projects=original;quickText="";Content=previous;UpdateLayout();
        }
    }
}
