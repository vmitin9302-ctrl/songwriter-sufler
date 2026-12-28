using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Seen=Studio.ChromeDemo.Seen;

namespace Studio;
sealed partial class AppWindow {
    // Structural identities for display only. ChromeDemo holds the actual UIA
    // identities on the original instances returned by each scan.
    readonly record struct MapKey(string Path,string State,string Kind,string Label,string Id,int Occurrence=0);
    static MapKey MapId(Seen item,int occurrence=0)=>
        new(item.Path.TrimEnd('/'),item.State,item.Kind,item.Label,item.Id,occurrence);
    readonly Dictionary<MapKey,Seen> siteMemory=new();
    void RememberMap(List<Seen> items){
        foreach(var item in items)siteMemory[MapId(item)]=item;
    }
    sealed record MapRow(MapKey Key,Seen Item,string Section,string Status){
        public string Name=>Item.Label;
        public string Detail=>Section+"    ·    "+Item.Path;
        public string Role=>Item.Kind;
        public string Hint=>Name+"\n"+Detail+(Item.Id==""?"":"\n"+Item.Id);
    }

    // Only realized rows get controls, even when the whole handbook is visible.
    static ListBox MapList(){
        var box=new ListBox{
            Background=Paint("#99101522"),Foreground=Paper,BorderBrush=Rim,BorderThickness=new Thickness(1),
            Margin=new Thickness(4),Padding=new Thickness(3),FontSize=14,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            IsTextSearchEnabled=false
        };
        box.Resources[SystemColors.HighlightBrushKey]=Paint("#3C576F");
        box.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=Paint("#324760");
        box.Resources[SystemColors.InactiveSelectionHighlightTextBrushKey]=Paper;
        VirtualizingPanel.SetIsVirtualizing(box,true);
        VirtualizingPanel.SetVirtualizationMode(box,VirtualizationMode.Recycling);
        ScrollViewer.SetCanContentScroll(box,true);
        ScrollViewer.SetHorizontalScrollBarVisibility(box,ScrollBarVisibility.Disabled);
        FrameworkElementFactory Text(string key,double size,Brush color,bool bold=false){
            var block=new FrameworkElementFactory(typeof(TextBlock));
            block.SetBinding(TextBlock.TextProperty,new Binding(key));
            block.SetValue(TextBlock.FontSizeProperty,size);
            block.SetValue(TextBlock.ForegroundProperty,color);
            block.SetValue(TextBlock.FontWeightProperty,bold?FontWeights.Bold:FontWeights.Normal);
            block.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);
            block.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
            return block;
        }
        var row=new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(FrameworkElement.MarginProperty,new Thickness(7,6,7,6));
        row.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Hint"));
        var state=Text("Status",12,Green);
        state.SetValue(DockPanel.DockProperty,Dock.Right);
        state.SetValue(FrameworkElement.WidthProperty,106d);
        state.SetValue(TextBlock.TextAlignmentProperty,TextAlignment.Right);
        row.AppendChild(state);
        var role=Text("Role",13,Gold);
        role.SetValue(DockPanel.DockProperty,Dock.Right);
        role.SetValue(FrameworkElement.WidthProperty,122d);
        role.SetValue(FrameworkElement.MarginProperty,new Thickness(10,0,0,0));
        row.AppendChild(role);
        var label=new FrameworkElementFactory(typeof(StackPanel));
        label.AppendChild(Text("Name",15,Paper,true));
        label.AppendChild(Text("Detail",12,Muted));
        row.AppendChild(label);
        box.ItemTemplate=new DataTemplate{VisualTree=row};
        return box;
    }
    void ShowSiteMap(){
        if(plan!=null)Panic();else Stop();
        var window=Dialog("Карта Сонграйтера",1020,770);
        window.MinWidth=Math.Min(510,SystemParameters.WorkArea.Width);
        window.MinHeight=Math.Min(420,SystemParameters.WorkArea.Height);
        window.Background=Twilight;window.UseLayoutRounding=true;
        var root=new DockPanel{Margin=new Thickness(14,10,14,10)};
        window.Content=root;
        var screens=MiniSkydive.Displays();
        long here=(long)MiniSkydive.MonitorFromWindow(new WindowInteropHelper(this).Handle,2);
        int initial=screens.FindIndex(s=>s.Handle==lastDisplay);
        if(initial<0)initial=screens.FindIndex(s=>s.Handle!=here);
        if(initial<0&&screens.Count>0)initial=0;

        var catalogue=new Dictionary<MapKey,Seen>();
        var pages=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string warning="";
        try{
            foreach(string raw in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"SiteMap.tsv")).Skip(1)){
                string[] t=raw.Split('\t',StringSplitOptions.TrimEntries);
                if(t.Length!=4||t.Any(string.IsNullOrWhiteSpace)||!t[0].StartsWith("/webapp",StringComparison.Ordinal))continue;
                var item=new Seen(t[0],t[1],t[2],t[3],"",false,true);
                catalogue.TryAdd(MapId(item),item);
                pages.TryAdd(item.Path.TrimEnd('/'),item.State);
            }
            if(catalogue.Count==0)warning="Справочник пуст. Можно считать открытое окно Chrome.";
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            warning="Справочник недоступен. Можно считать открытое окно Chrome.";
        }
        string Section(Seen item)=>item.State!=""?item.State:
            pages.GetValueOrDefault(item.Path.TrimEnd('/'),item.Path);

        ComboBox Selector(string name){
            var input=new ComboBox{FontSize=14,Foreground=Brushes.Black,Padding=new Thickness(8,6,8,6),
                Margin=new Thickness(4),MinHeight=34,MaxDropDownHeight=270,VerticalContentAlignment=VerticalAlignment.Center,ToolTip=name};
            AutomationProperties.SetName(input,name);
            return input;
        }
        Button Command(string title,Action action,bool primary=false,string hint=null){
            var b=B(title,action,primary,hint);
            b.MinHeight=35;b.Padding=new Thickness(12,7,12,7);b.FontSize=14;
            return b;
        }
        static Grid Columns(params (FrameworkElement item,double width)[] cells){
            var grid=new Grid();
            foreach(var (item,width) in cells){
                Grid.SetColumn(item,grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(width,GridUnitType.Star)});
                grid.Children.Add(item);
            }
            return grid;
        }
        static void Trim(TextBlock label){
            label.TextWrapping=TextWrapping.NoWrap;
            label.TextTrimming=TextTrimming.CharacterEllipsis;
            label.SetBinding(FrameworkElement.ToolTipProperty,new Binding("Text"){Source=label});
        }
        var screen=Selector("Монитор с окном Chrome");
        screen.ItemsSource=screens.Select(s=>$"Монитор {s.Name}   ·   {s.Width} × {s.Height}").ToArray();
        screen.SelectedIndex=initial;
        var source=Selector("Источник");
        source.ItemsSource=new[]{"Окно Chrome","Вся карта","Справочник"};
        source.SelectedIndex=siteMemory.Count>0?1:2;
        var section=Selector("Раздел Сонграйтера");
        var kind=Selector("Роль элемента");
        var search=Input("");
        search.FontSize=15;search.Padding=new Thickness(10,6,10,6);search.MinHeight=34;
        search.ToolTip="Поиск по названию, роли, разделу или пути";
        AutomationProperties.SetName(search,"Поиск по карте");
        var count=T("",13,Gold,true);Trim(count);
        var report=T("",13,Muted);Trim(report);
        var heading=T("Карта Сонграйтера",24,Paper,true);Trim(heading);
        var help=T("Открой easysong.ru/webapp в Chrome на выбранном мониторе. Переходи по разделам вручную. Карта обновляется каждые 3 секунды и хранится в памяти до выхода.",14,Muted);
        var table=MapList();
        AutomationProperties.SetName(table,"Элементы Сонграйтера");
        var empty=T("",15,Muted,true);empty.TextAlignment=TextAlignment.Center;
        empty.Margin=new Thickness(24);empty.IsHitTestVisible=false;
        var label=T("",14,Green,true);Trim(label);
        var detail=T("",13,Muted);Trim(detail);
        var history=new MapKey?[3];
        var savedSection=new string[3];
        var savedKind=new string[3];
        var live=new Dictionary<MapKey,Seen>();
        var multiplicity=new Dictionary<MapKey,int>();
        List<MapRow> rows=new();
        int mode=source.SelectedIndex;
        bool closed=false,refreshing=false;
        CancellationTokenSource scanning=null;
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
        CancellationTokenSource session=null,point=null;
        string tag="";
        Button start=null,stop=null,aim=null,copy=null,clear=null;
        void Info(string text,Brush brush=null){report.Text=text;report.Foreground=brush??Muted;}
        Seen Current(MapRow row){
            if(row==null||session==null||mode==2||!live.TryGetValue(row.Key,out var item))return null;
            if(mode==1&&multiplicity.GetValueOrDefault(row.Key)!=1)return null;
            return item;
        }
        void Selection(){
            var row=table.SelectedItem as MapRow;
            var target=Current(row);
            tag=row==null?"":ChromeDemo.TagFor(target??row.Item)??"";
            label.Text=row==null?"Выбери элемент в списке":tag==""?"Для этого элемента нет метки":tag;
            detail.Text=tag.StartsWith("@ПОКАЗАТЬ ",StringComparison.Ordinal)
                ?"Метка содержит подпись элемента. Проверь её перед вставкой в сценарий."
                :row==null?"Ctrl + F — поиск. Ctrl + C — скопировать метку. Esc — закрыть карту."
                :tag!=""?"Вставь метку отдельной строкой сразу после нужной реплики.":"Можно навести указатель на доступный элемент в Chrome.";
            copy.IsEnabled=tag!="";
            aim.IsEnabled=target?.Enabled==true&&point==null;
            ToolTipService.SetShowOnDisabled(aim,true);
            aim.ToolTip=mode==2?"Чтобы навести, считай окно Chrome и выбери элемент в нём."
                :mode==1&&row!=null&&multiplicity.GetValueOrDefault(row.Key)>1?"Есть несколько совпадений. Выбери конкретную строку в «Окно Chrome»."
                :target==null?"Элемент должен быть в последнем просмотре Chrome.":"Указатель переместится без нажатия. Если нужно, Chrome прокрутит страницу.";
            start.IsEnabled=screen.SelectedIndex>=0&&session==null&&point==null;
            stop.IsEnabled=session!=null||point!=null;
            clear.IsEnabled=siteMemory.Count>0||session!=null;
        }
        static void Choices(ComboBox box,string first,IEnumerable<string> options,string selected){
            var names=options.Distinct().OrderBy(s=>s,StringComparer.CurrentCultureIgnoreCase).Prepend(first).ToList();
            if(!string.IsNullOrEmpty(selected)&&!names.Contains(selected))names.Insert(1,selected);
            if(box.ItemsSource is not List<string> previous||!names.SequenceEqual(previous))box.ItemsSource=names;
            box.SelectedItem=selected??first;
        }
        void Refresh(bool menus=false){
            if(closed||refreshing)return;
            refreshing=true;
            try{
                var data=mode==0?live:mode==1?siteMemory:catalogue;
                if(menus){
                    Choices(section,"Все разделы",data.Values.Select(Section),savedSection[mode]);
                    Choices(kind,"Все роли",data.Values.Select(s=>s.Kind),savedKind[mode]);
                }
                var words=search.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                var result=new List<MapRow>();
                foreach(var (key,item) in data){
                    var group=Section(item);
                    if(savedSection[mode]!=null&&savedSection[mode]!=group||savedKind[mode]!=null&&savedKind[mode]!=item.Kind)continue;
                    if(words.Length>0){
                        var full=$"{item.Label} {group} {item.Kind} {item.Path} {item.Id}";
                        if(!words.All(q=>full.Contains(q,StringComparison.CurrentCultureIgnoreCase)))continue;
                    }
                    string state="Справочник";
                    if(mode!=2){
                        state="В памяти";
                        if(live.TryGetValue(key,out var latest))
                            state=mode==1&&multiplicity[key]>1?$"В окне · {multiplicity[key]}":!latest.Enabled?"Недоступно":latest.Shown?"На экране":"Вне экрана";
                    }
                    result.Add(new MapRow(key,item,group,state));
                }
                // A fresh ScanAsync often returns the same labels with new node identities.
                // Keep the ListBox intact in that case. PointAsync always uses live[key].
                if(!rows.SequenceEqual(result)){
                    var view=FindScroll(table);
                    double offset=view?.VerticalOffset??0;
                    int prior=Math.Clamp((int)offset,0,Math.Max(0,rows.Count-1));
                    MapKey? anchor=rows.Count>0?rows[prior].Key:null;
                    rows=result;table.ItemsSource=rows;
                    table.SelectedItem=history[mode] is MapKey keep?rows.Find(r=>r.Key==keep):null;
                    int next=anchor is MapKey prev?rows.FindIndex(r=>r.Key==prev):-1;
                    if(view!=null)view.ScrollToVerticalOffset(next<0?0:next);
                }
                int groups=data.Values.Select(Section).Distinct().Count();
                int buttons=data.Values.Count(x=>x.Kind.StartsWith("Кнопка",StringComparison.Ordinal));
                count.Text=$"Разделов {groups}    ·    Кнопок {buttons}    ·    Показано {result.Count} из {data.Count}";
                empty.Visibility=result.Count==0?Visibility.Visible:Visibility.Collapsed;
                empty.Text=data.Count>0?"Ничего не найдено. Измени запрос или сбрось фильтры.":
                    mode==0?"Нажми «Считать окно Chrome» и открой нужный раздел.":
                    mode==1?"Открой разделы в Chrome во время просмотра, чтобы собрать карту.":"Справочник не найден.";
                Selection();
            }finally{refreshing=false;}
        }
        static ScrollViewer FindScroll(DependencyObject e){
            if(e is ScrollViewer scroll)return scroll;
            for(int n=0;n<VisualTreeHelper.GetChildrenCount(e);n++){
                var found=FindScroll(VisualTreeHelper.GetChild(e,n));
                if(found!=null)return found;
            }
            return null;
        }
        void Halt(){
            timer.Stop();
            var old=session;session=null;old?.Cancel();
            if(old!=scanning)old?.Dispose();
            point?.Cancel();live.Clear();multiplicity.Clear();
        }
        async Task Scan(){
            var active=session;
            if(active==null||scanning==active||closed||screen.SelectedIndex<0)return;
            scanning=active;
            var chosen=screens[screen.SelectedIndex];
            try{
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(active.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                var items=await ChromeDemo.ScanAsync(chosen.Handle,deadline.Token);
                if(session!=active||closed)return;
                deadline.Token.ThrowIfCancellationRequested();
                live.Clear();multiplicity.Clear();
                foreach(var item in items){
                    var key=MapId(item);
                    int number=multiplicity.GetValueOrDefault(key);
                    multiplicity[key]=number+1;
                    live.Add(MapId(item,number),item);
                }
                RememberMap(items);
                Refresh(true);
                if(point==null)Info(items.Count==0?"В Chrome нет доступных элементов. Открой нужный раздел.":
                    $"Обновлено в {DateTime.Now:HH:mm:ss}   ·   Экран {chosen.Name}   ·   В памяти {siteMemory.Count}",Green);
            }catch(Exception ex){
                if(session!=active||closed)return;
                live.Clear();multiplicity.Clear();Refresh(true);
                Info(ex is OperationCanceledException?"Chrome не ответил. Повторю чтение автоматически.":ex.Message,Gold);
            }finally{
                if(scanning==active)scanning=null;
                if(session!=active)active.Dispose();
            }
        }
        async void Begin(){
            if(closed||session!=null||screen.SelectedIndex<0)return;
            lastDisplay=screens[screen.SelectedIndex].Handle;
            session=new();source.SelectedIndex=0;Selection();
            Info("Читаю открытое окно Сонграйтера…",Green);
            timer.Start();await Scan();
        }
        async void Point(){
            if(point!=null||screen.SelectedIndex<0||Current(table.SelectedItem as MapRow) is not Seen item||!item.Enabled)return;
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            point=cts;Selection();Info("Навожу указатель без нажатия. Esc — отменить.",Gold);
            try{
                await ChromeDemo.PointAsync(screens[screen.SelectedIndex].Handle,item,cts.Token);
                if(!closed&&!cts.IsCancellationRequested)Info("Указатель на выбранном элементе. Кнопка не нажата.",Green);
            }catch(Exception ex){
                if(!closed&&session!=null)Info(cts.IsCancellationRequested?"Наведение прервано. Проверь окно Chrome.":ex.Message,Gold);
            }finally{
                point=null;if(!closed)Selection();
            }
        }
        void Copy(){
            if(tag=="")return;
            try{Clipboard.SetText(tag);Info("Метка скопирована. Вставь её после реплики.",Green);}
            catch(System.Runtime.InteropServices.ExternalException){Info("Буфер обмена занят. Попробуй ещё раз.",Gold);}
        }
        void Clear(){
            Halt();siteMemory.Clear();history[0]=history[1]=null;
            savedSection[0]=savedSection[1]=savedKind[0]=savedKind[1]=null;
            Refresh(true);Info("Память карты очищена. Справочник сохранён.");
        }
        start=Command("Считать окно Chrome",Begin,true);
        stop=Command("Остановить",()=>{
            if(mode==0&&table.SelectedItem is MapRow selected){
                history[1]=MapId(selected.Item);
                savedSection[1]=savedSection[0];savedKind[1]=savedKind[0];
            }
            Halt();
            if(mode==0&&siteMemory.Count>0)source.SelectedIndex=1;
            else Refresh(true);
            Info("Просмотр остановлен. Элементы сохранены в памяти до выхода из приложения.");
        });
        aim=Command("Навести",Point,true);
        copy=Command("Копировать метку",Copy,false,"Ctrl + C");
        clear=Command("Очистить память",Clear,false,"Остановить просмотр и очистить данные из памяти");
        var reset=Command("Сбросить",()=>{
            savedSection[mode]=savedKind[mode]=null;search.Clear();Refresh(true);
        },false,"Сбросить фильтры и поиск");
        var close=Command("Закрыть",window.Close,false,"Esc");
        var top=new DockPanel();
        Put(top,close,Dock.Right);Put(top,heading);Put(root,top);
        var toolbar=new DockPanel();
        Put(toolbar,stop,Dock.Right);Put(toolbar,start,Dock.Right);Put(toolbar,screen);
        var find=new DockPanel();
        Put(find,reset,Dock.Right);Put(find,T("Поиск",14,Gold,true),Dock.Left);Put(find,search);
        var filters=Columns((source,1),(section,1.24),(kind,.87));
        var panel=Card(Stack(toolbar,help),10);Put(root,panel);
        Put(root,filters);Put(root,find);Put(root,count);
        var actions=new DockPanel();
        Put(actions,clear,Dock.Right);Put(actions,aim,Dock.Left);Put(actions,copy,Dock.Left);
        var footer=Stack(label,detail,actions,report);
        Put(root,footer,Dock.Bottom);
        var center=new Grid();center.Children.Add(table);center.Children.Add(empty);
        Put(root,center);
        void Compact(){
            bool small=window.ActualHeight<620||window.ActualWidth<670;
            help.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            heading.FontSize=small?18:24;
            panel.Padding=new Thickness(small?3:10);
            root.Margin=new Thickness(small?5:14,small?2:10,small?5:14,small?2:10);
            foreach(var b in new[]{start,stop,aim,copy,clear,reset,close}){
                b.Padding=small?new Thickness(8,4,8,4):new Thickness(12,7,12,7);
                b.FontSize=small?12:14;b.MinHeight=small?29:35;
            }
        }
        window.SizeChanged+=(_,_)=>Compact();
        window.Loaded+=(_,_)=>{Compact();search.Focus();};
        timer.Tick+=async(_,_)=>await Scan();
        screen.SelectionChanged+=(_,_)=>{Halt();Refresh(true);Info("Выбран другой монитор. Нажми «Считать окно Chrome».");};
        source.SelectionChanged+=(_,_)=>{mode=source.SelectedIndex;Refresh(true);};
        section.SelectionChanged+=(_,_)=>{if(!refreshing){savedSection[mode]=section.SelectedIndex>0?(string)section.SelectedItem:null;Refresh();}};
        kind.SelectionChanged+=(_,_)=>{if(!refreshing){savedKind[mode]=kind.SelectedIndex>0?(string)kind.SelectedItem:null;Refresh();}};
        search.TextChanged+=(_,_)=>Refresh();
        table.SelectionChanged+=(_,_)=>{
            if(refreshing)return;
            history[mode]=(table.SelectedItem as MapRow)?.Key;
            Selection();
        };
        window.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;window.Close();return;}
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.F){e.Handled=true;search.Focus();search.SelectAll();}
            if(e.Key==Key.C&&tag!=""&&(!search.IsKeyboardFocusWithin||search.SelectionLength==0)){e.Handled=true;Copy();}
        };
        window.Closing+=(_,_)=>{closed=true;Halt();};
        Refresh(true);
        Info(warning!=""?warning:"Справочник доступен без Chrome. При просмотре не перекрывай нужную кнопку окном карты.",warning!=""?Gold:Muted);
        window.ShowDialog();
    }
}
