using System.IO;
using Microsoft.Win32;
using System.Text;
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
    static int MapDepth(string path)=>path switch{null=>int.MaxValue,""=>0,_=>1+path.Count(c=>c=='>')};
    static void MergeMap(Dictionary<MapKey,Seen> into,Seen item){
        var id=MapId(item);
        // A manual reading knows about the live element only. Keep a learned
        // route in the catalogue, never transfer UIA identity to a copy.
        if(into.TryGetValue(id,out var old)){
            if(item.Trail==null&&old.Trail!=null)item=item with{Trail=old.Trail};
            // A newer observation does not prove the path was followed end-to-end.
            if(old.ObservedUtc.HasValue&&item.ObservedUtc<old.ObservedUtc)return;
        }
        if(!ChromeDemo.VerifiedPath(item))item=item with{ReplayedUtc=null};
        into[id]=item;
    }
    void RememberMap(IEnumerable<Seen> items){
        foreach(var item in items)MergeMap(siteMemory,item);
    }
    sealed record MapRow(MapKey Key,Seen Item,string Section,string Status){
        public string Name=>Item.Label;
        public string Detail=>Section+"    ·    "+Item.Path;
        public string Role=>Item.Kind;
        public string Hint=>Name+"\n"+Detail+(Item.Id==""?"":"\n"+Item.Id)+
            (Item.Trail==null?"":"\n"+ChromeDemo.TrailTitle(Item));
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
        window.MinWidth=510;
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
        var learned=LearnedMap.Current;
        var disk=new Dictionary<MapKey,Seen>();
        bool mapError=false;
        try{
            foreach(var row in learned.Load())MergeMap(disk,row);
            foreach(var (key,item) in disk)
                if(!siteMemory.TryGetValue(key,out var local)||local.ObservedUtc==null||item.ObservedUtc>=local.ObservedUtc)
                    siteMemory[key]=item;
        }catch(IOException e){mapError=true;warning=e.Message;}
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
        var help=T("Открой главную easysong.ru/webapp в Chrome и нажми «Изучить сайт». Затем выбери «Вся карта», найди цель и нажми «Пройти путь».",14,Muted);
        var walkTrack=Input("");
        walkTrack.FontSize=14;walkTrack.MinHeight=34;walkTrack.Padding=new Thickness(8,5,8,5);
        walkTrack.ToolTip="Необязательно. Введи точное название своей песни для просмотра меню и оформления. Студию звука можно включить отдельно.";
        AutomationProperties.SetName(walkTrack,"Песня для просмотра редакторов и студии");
        const string studioNotice="Студия подготовит бесплатный фрагмент. Воспроизведение и заказ обработки не запускаются.";
        var studio=new CheckBox{Content="Студия звука",Foreground=Paper,VerticalAlignment=VerticalAlignment.Center,
            VerticalContentAlignment=VerticalAlignment.Center,FontSize=14,Margin=new Thickness(8,4,8,4),
            IsChecked=false,IsEnabled=false,ToolTip="Введи название песни и включи, чтобы изучить студию. "+studioNotice};
        ToolTipService.SetShowOnDisabled(studio,true);
        var progress=new ProgressBar{Minimum=0,Maximum=1,Height=4,Foreground=Gold,Background=Soft,Visibility=Visibility.Collapsed,Margin=new Thickness(4)};
        var table=MapList();
        AutomationProperties.SetName(table,"Элементы Сонграйтера");
        var empty=T("",15,Muted,true);empty.TextAlignment=TextAlignment.Center;
        empty.Margin=new Thickness(24);empty.IsHitTestVisible=false;
        var label=T("",14,Green,true);Trim(label);
        var detail=T("",13,Muted);Trim(detail);
        var routeTitle=T("",14,Gold,true);Trim(routeTitle);
        routeTitle.LineHeight=20;routeTitle.MaxHeight=40;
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
        string tag="",marker="";
        CancellationTokenSource walk=null;
        Button start=null,stop=null,aim=null,copy=null,clear=null,explore=null,export=null,saveMap=null,replay=null,copyRoute=null;
        DockPanel routePanel=null;
        var savedInfo=T("",13,Green,true);Trim(savedInfo);
        void Saved(){
            savedInfo.Text=mapError?"Карту не удалось открыть":disk.Count>0?$"На этом ПК  ·  {disk.Count} элементов":"Сохранённой карты пока нет";
        }
        Saved();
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
            var route=mode==1?row?.Item:null;
            string path=route?.Trail==null?"":ChromeDemo.TrailTitle(route);
            string candidate=path==""?"":ChromeDemo.TrailTag(route);
            marker=candidate!=""&&disk.TryGetValue(row.Key,out var persisted)&&
                candidate==ChromeDemo.TrailTag(persisted)&&ChromeDemo.VerifiedPath(persisted)&&ChromeDemo.VerifiedPath(route)&&!mapError?candidate:"";
            routePanel.Visibility=mode==1?Visibility.Visible:Visibility.Collapsed;
            routeTitle.Text=route==null?"Выбери цель для перехода с главной":
                path==""?"Путь пока неизвестен. Нажми «Изучить сайт».":path+" → "+route.Label;
            replay.IsEnabled=walk==null&&point==null&&screen.SelectedIndex>=0&&candidate!="";
            copyRoute.IsEnabled=walk==null&&marker!="";
            replay.ToolTip=candidate==""?"Для этой цели нет доступного маршрута.":routeTitle.Text+"\nС главной до цели, без нажатия на неё.";
            copyRoute.ToolTip=marker!=""?marker+"\nCtrl + Shift + C   ·   Наведение по голосу с главной":
                candidate==""?"Для этого элемента нет метки маршрута.":
                "Сначала проверь цель кнопкой «Пройти путь».";
            label.Text=row==null?"Выбери элемент в списке":tag==""?"Для этого элемента нет метки":tag;
            detail.Text=tag.StartsWith("@ПОКАЗАТЬ ",StringComparison.Ordinal)
                ?"Метка содержит подпись элемента. Проверь её перед вставкой в сценарий."
                :row==null?"Ctrl + F — поиск. Ctrl + C — скопировать метку. Esc — закрыть карту."
                :tag!=""?ChromeDemo.Describe(tag)+"   ·   Вставь под репликой.":"Можно навести указатель на доступный элемент в Chrome.";
            label.ToolTip=label.Text+"\n"+detail.Text;
            copy.IsEnabled=tag!=""&&walk==null;
            screen.IsEnabled=walk==null;walkTrack.IsEnabled=walk==null;
            studio.IsEnabled=walk==null&&!string.IsNullOrWhiteSpace(walkTrack.Text);
            explore.IsEnabled=walk==null&&point==null&&screen.SelectedIndex>=0&&!mapError;
            export.IsEnabled=walk==null;
            saveMap.IsEnabled=walk==null&&!mapError&&siteMemory.Count>0;
            aim.IsEnabled=walk==null&&target?.Enabled==true&&point==null;
            ToolTipService.SetShowOnDisabled(aim,true);
            aim.ToolTip=mode==2?"Чтобы навести, считай окно Chrome и выбери элемент в нём."
                :mode==1&&row!=null&&multiplicity.GetValueOrDefault(row.Key)>1?"Есть несколько совпадений. Выбери конкретную строку в «Окно Chrome»."
                :target==null?"Элемент должен быть в последнем просмотре Chrome.":"Указатель переместится без нажатия. Если нужно, Chrome прокрутит страницу.";
            start.IsEnabled=screen.SelectedIndex>=0&&session==null&&point==null&&walk==null;
            stop.IsEnabled=session!=null||point!=null||walk!=null;
            clear.IsEnabled=walk==null&&point==null&&(mapError||siteMemory.Count>0||session!=null);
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
                        state=disk.TryGetValue(key,out var stored)?
                            stored.Trail!=null&&stored.Trail==item.Trail?(ChromeDemo.VerifiedPath(stored)&&ChromeDemo.VerifiedPath(item)?"Путь проверен":!stored.Enabled?"Перепроверить":"Есть путь"):"Сохранено":"В памяти";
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
                    mode==1?"Нажми «Изучить сайт», чтобы собрать карту.":"Справочник не найден.";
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
                var observed=DateTimeOffset.UtcNow;
                RememberMap(ChromeDemo.HomeObservations(items).Select(e=>e with{ObservedUtc=observed}).ToList());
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
        void Copy(bool route){
            string value=route?marker:tag;
            if(walk!=null||value=="")return;
            try{
                Clipboard.SetText(value);
                Info(route?"Маршрут скопирован. Вставь под репликой. Начало на главной, в конце только наведение.":"Метка скопирована. Вставь её после реплики.",Green);
            }
            catch(System.Runtime.InteropServices.ExternalException){Info("Буфер обмена занят. Попробуй ещё раз.",Gold);}
        }
        // Treat the published dictionary as immutable. A walk builds its next
        // snapshot on a worker so filtering and DPAPI never block F8.
        Dictionary<MapKey,Seen> Persist(Dictionary<MapKey,Seen> previous,IEnumerable<Seen> items,CancellationToken token=default){
            var union=new Dictionary<MapKey,Seen>(previous);
            foreach(var item in items)MergeMap(union,item);
            var saved=learned.Save(union.Values,token);
            var result=new Dictionary<MapKey,Seen>(saved.Count);
            foreach(var item in saved)MergeMap(result,item);
            return result;
        }
        void SaveNow(){
            try{
                if(mapError)throw new IOException("Сначала проверь прежний файл карты.");
                disk=Persist(disk,siteMemory.Values);Saved();Refresh();
                Info($"Сохранено на этом ПК — {disk.Count}. Поля ввода и чувствительные подписи отфильтрованы.",Green);
            }catch(Exception e){Info(e.Message,Gold);}
        }
        void Guide(){
            try{
                var dialog=new SaveFileDialog{FileName="Songwriter-GPT.txt",Filter="Файл для GPT|*.txt",Title="Сохранить команды и публичные подписи для помощника"};
                if(dialog.ShowDialog(window)!=true)return;
                string bundle=ChromeDemo.WriteGuide(dialog.FileName,disk.Values,catalogue.Values);
                Info("Файл для GPT сохранён. Карта, пути и отчёт рядом в папке «"+Path.GetFileName(bundle)+"».",Green);
            }catch(Exception e){Info(e.Message,Gold);}
        }
        void CancelNavigation(){
            if(walk==null||walk.IsCancellationRequested)return;
            Info("Останавливаю переходы в Chrome…",Gold);
            walk.Cancel();
        }
        // Walking and replaying share one exclusive controller. Never move
        // the cursor if the stop key could not be registered.
        async Task WithStopKey(MiniSkydive.Display chosen,bool exploring,Func<CancellationToken,Task> run){
            if(closed||walk!=null||point!=null)return;
            var handle=new WindowInteropHelper(window).Handle;
            var sourceHook=HwndSource.FromHwnd(handle);
            const int stopId=0x53F6;
            if(sourceHook==null||!RegisterHotKey(handle,stopId,0x4000,0x77)){
                Info("F8 занята другой программой. Освободи её для экстренной остановки.",Gold);return;
            }
            using var cancel=new CancellationTokenSource();
            nint OnKey(nint w,int msg,nint id,nint arg,ref bool handled){
                if(msg==0x0312&&id==stopId){CancelNavigation();handled=true;}return 0;
            }
            try{
                sourceHook.AddHook(OnKey);
                Halt();walk=cancel;lastDisplay=chosen.Handle;
                progress.Value=0;progress.IsIndeterminate=true;progress.Visibility=Visibility.Visible;
                Refresh(true);
                if(!MiniSkydive.Displays().Contains(chosen)){
                    Info("Список мониторов изменился. Закрой карту и открой её заново.",Gold);return;
                }
                using var input=PresenterControl.Begin(handle);
                using var watch=PresenterControl.Watch(cancel);
                await run(cancel.Token);
            }catch(OperationCanceledException){
                if(!closed)Info(exploring?"Изучение остановлено. В разделе «Вся карта» остались сохранённые шаги.":
                    "Переход остановлен. Для повтора открой главную в Chrome.",Gold);
            }catch(Exception e){
                if(!closed)Info(e.Message,Gold);
            }finally{
                UnregisterHotKey(handle,stopId);
                if(!sourceHook.IsDisposed)sourceHook.RemoveHook(OnKey);
                walk=null;
                if(!closed){progress.Visibility=Visibility.Collapsed;progress.IsIndeterminate=false;Refresh(true);}
            }
        }
        async void Replay(){
            if(closed||walk!=null||point!=null||mode!=1||screen.SelectedIndex<0||table.SelectedItem is not MapRow row)return;
            var item=row.Item;
            string path=ChromeDemo.TrailTitle(item);
            if(path==""||ChromeDemo.TrailTag(item)=="")return;
            var chosen=screens[screen.SelectedIndex];
            string track=walkTrack.Text.Trim();
            bool withStudio=item.Trail?.Contains("@СТУДИЯ_ВОКАЛ",StringComparison.Ordinal)==true;
            if(withStudio&&track==""){Info("Для перехода в студию укажи точное название песни.",Gold);walkTrack.Focus();return;}
            string text=$"На мониторе {chosen.Name} открой главную Сонграйтера в Chrome. Сохрани черновики и не перекрывай окно.\n\n"+
                path+" → "+item.Label+"\n\nСуфлёр нажмёт кнопки переходов по этому пути. На конечную цель он только наведёт курсор. "+
                "На экране могут появиться личные данные. Мышь, прокрутка, клавиатура или F8 остановят переход."+
                (withStudio?"\n\n"+studioNotice:"")+"\n\nПройти путь?";
            if(MessageBox.Show(window,text,"Переход к элементу",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            await WithStopKey(chosen,false,async token=>{
                Info("F8 — остановить   ·   Иду к цели «"+item.Label+"» по изученному пути…",Green);
                // Explicit verification may retry an obsolete candidate. ReplayTarget
                // still requires the real current button to be uniquely enabled.
                string result=await ChromeDemo.ReplayAsync(chosen.Handle,item with{Enabled=true},track,token);
                token.ThrowIfCancellationRequested();
                if(closed)return;
                var now=DateTimeOffset.UtcNow;
                var verified=item with{ReplayedUtc=now,ObservedUtc=now,Enabled=true};
                if(!mapError){
                    disk=Persist(disk,[verified],token);
                    if(disk.TryGetValue(row.Key,out var saved)&&saved.ReplayedUtc==now){
                        MergeMap(siteMemory,saved);Saved();Refresh();
                        Info("Путь проверен и сохранён. "+result,Green);return;
                    }
                }
                Info("Указатель на цели. Путь не сохранён, проверь фильтр карты.",Gold);
            });
        }
        async void Walk(){
            if(walk!=null||point!=null||closed||screen.SelectedIndex<0||mapError)return;
            var chosen=screens[screen.SelectedIndex];
            string track=walkTrack.Text.Trim();
            bool includeStudio=track!=""&&studio.IsChecked==true;
            string text="Сохрани черновики и открой главную Сонграйтера в отдельной вкладке Chrome. Останови запись FocuSee.\n\n"+
                "Суфлёр будет нажимать кнопки навигации на мониторе "+chosen.Name+", раскрывать меню и вкладки. Список экранов может увеличиваться по мере изучения. Не двигай мышь. Сайт может показывать личные данные."+
                (track==""?" Редакторы трека будут пропущены.":" Будут открыты меню и редакторы выбранной песни без сохранения.")+
                (includeStudio?"\n\n"+studioNotice:"")+
                "\n\nПодписи могут содержать названия треков. Суфлёр сохраняет карту по мере изучения и шифрует её для этой учётной записи Windows. Остановка — F8. Начать?";
            if(MessageBox.Show(window,text,"Изучение Сонграйтера",MessageBoxButton.YesNo,MessageBoxImage.Information,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            ChromeDemo.WalkSummary summary=null;
            await WithStopKey(chosen,true,async token=>{
                source.SelectedIndex=1;search.Clear();savedSection[1]=savedKind[1]=null;
                Refresh(true);Info("F8 — остановить   ·   Подключаюсь к главной странице…",Green);
                var visited=new Dictionary<MapKey,int>();
                string last="Подключение";
                var snapshot=disk;
                void Show(ChromeDemo.Discovery d){
                    token.ThrowIfCancellationRequested();
                    var updates=new List<Seen>();
                    if(d.Controls is {Count:>0}){
                        // Prefer the first fresh route, then the shortest one.
                        foreach(var item in d.Controls){
                            var key=MapId(item);
                            int depth=MapDepth(item.Trail);
                            if(visited.TryGetValue(key,out int prior)&&prior<=depth)continue;
                            visited[key]=depth;
                            updates.Add(item with{ObservedUtc=DateTimeOffset.UtcNow});
                        }
                        if(updates.Count>0)snapshot=Persist(snapshot,updates,token);
                    }
                    // A committed snapshot must be published even if F8 arrived during the write.
                    window.Dispatcher.Invoke(()=>{
                        if(closed)return;
                        if(updates.Count>0){
                            disk=snapshot;RememberMap(updates);Saved();Refresh(true);
                        }
                        if(token.IsCancellationRequested)return;
                        last=d.Title;
                        progress.IsIndeterminate=d.Total<=0;
                        progress.Maximum=Math.Max(1,Math.Max(d.Total,d.Index));
                        progress.Value=Math.Max(0,d.Index);
                        Info($"F8 — стоп   ·   Экран {d.Index} из {d.Total} известных   ·   {last}   ·   {d.Status}",Gold);
                    },DispatcherPriority.Background,CancellationToken.None);
                }
                try{
                    var binding=await ChromeDemo.ConnectAsync(chosen.Handle,true,token);
                    var done=await Task.Run(()=>ChromeDemo.ExploreAsync(binding,track,Show,token,includeStudio),token);
                    token.ThrowIfCancellationRequested();
                    // Invalidate obsolete confirmations only on screens actually examined.
                    // Preserve the path as a candidate for explicit replay, including after a partial scan.
                    var screensRead=visited.Keys.Select(k=>(k.Path,k.State)).ToHashSet();
                    var missing=snapshot.Where(kv=>screensRead.Contains((kv.Key.Path,kv.Key.State))&&
                        !visited.ContainsKey(kv.Key)&&kv.Value.Enabled)
                        .Select(kv=>kv.Value with{Enabled=false,ReplayedUtc=null}).ToArray();
                    if(missing.Length>0){
                        var committed=await Task.Run(()=>Persist(snapshot,missing,token),token);
                        if(closed)return;
                        disk=committed;RememberMap(missing);Saved();Refresh(true);
                    }
                    summary=done;
                }catch(OperationCanceledException){throw;}
                catch(Exception e){
                    if(!closed)Info("Изучение прервано   ·   "+e.Message+"   ·   "+last,Gold);
                }
            });
            if(closed||summary==null)return;
            string note=$"Прочитано экранов {summary.Opened} из {summary.Total} известных. Пропущено путей — {summary.Missed.Count}.";
            bool partial=summary.Missed.Count!=0||summary.Opened<summary.Total;
            Info(note,partial?Gold:Green);
            string message=note+"\nСохранено элементов на этом ПК — "+disk.Count+". Выбери цель в разделе «Вся карта» или нажми «Для GPT»."+
                (track==""?"\nРедакторы трека пропущены без названия песни.":"");
            if(partial){
                var dialog=Dialog("Результаты изучения",640,470);
                dialog.Owner=window;dialog.Background=Twilight;
                var layout=new DockPanel{Margin=new Thickness(18)};
                dialog.Content=layout;
                Put(layout,T(message,15,Paper,true));
                Put(layout,T("Недоступные пути. Проверь вход в Chrome и доступ к разделам.",14,Gold));
                Put(layout,Command("Закрыть",dialog.Close),Dock.Bottom);
                Put(layout,new ScrollViewer{Content=T(string.Join("\n",summary.Missed),14),VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                dialog.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;dialog.Close();}};
                dialog.ShowDialog();
            }else MessageBox.Show(window,message,"Изучение завершено",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        void Clear(){
            if(walk!=null)return;
            if(MessageBox.Show(window,"Удалить сохранённую карту и очистить память просмотра? Метки @МАРШРУТ перестанут работать без карты. Проекты и справочник останутся.","Карта приложения",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{learned.Clear();disk.Clear();mapError=false;Saved();}
            catch(IOException e){Info(e.Message,Gold);return;}
            Halt();siteMemory.Clear();history[0]=history[1]=null;
            savedSection[0]=savedSection[1]=savedKind[0]=savedKind[1]=null;
            Refresh(true);Info("Память карты очищена. Справочник сохранён.");
        }
        explore=Command("Изучить сайт",Walk,true,"Автоматически открыть разделы и сохранить карту");
        export=Command("Для GPT",Guide,false,"Сохранить инструкцию, карту, проверенные маршруты и отчёт без личных подписей");
        saveMap=Command("Запомнить",SaveNow,false,"Сохранить элементы текущего сеанса на этом ПК");
        start=Command("Считать окно Chrome",Begin,false);
        stop=Command("Остановить",()=>{
            if(walk!=null){CancelNavigation();return;}
            if(mode==0&&table.SelectedItem is MapRow selected){
                history[1]=MapId(selected.Item);
                savedSection[1]=savedSection[0];savedKind[1]=savedKind[0];
            }
            Halt();
            if(mode==0&&siteMemory.Count>0)source.SelectedIndex=1;
            else Refresh(true);
            Info("Просмотр остановлен. Нажми «Запомнить», чтобы сохранить находки на этом ПК.");
        });
        aim=Command("Навести",Point);
        copy=Command("Копировать метку",()=>Copy(false),false,"Ctrl + C   ·   Действие под репликой");
        replay=Command("Пройти путь",Replay,true);
        copyRoute=Command("Копировать маршрут",()=>Copy(true));
        ToolTipService.SetShowOnDisabled(replay,true);
        ToolTipService.SetShowOnDisabled(copyRoute,true);
        clear=Command("Очистить",Clear,false,"Остановить просмотр и удалить карту с этого ПК");
        var reset=Command("Сбросить",()=>{
            savedSection[mode]=savedKind[mode]=null;search.Clear();Refresh(true);
        },false,"Сбросить фильтры и поиск");
        var close=Command("Закрыть",window.Close,false,"Esc");
        var top=new DockPanel();
        Put(top,close,Dock.Right);Put(top,export,Dock.Right);Put(top,savedInfo,Dock.Right);Put(top,heading);Put(root,top);
        var toolbar=new DockPanel();
        Put(toolbar,stop,Dock.Right);Put(toolbar,explore,Dock.Right);Put(toolbar,start,Dock.Right);Put(toolbar,screen);
        var titleRow=new DockPanel();
        var songLabel=T("Песня для редакторов",13,Muted);
        Put(titleRow,songLabel,Dock.Left);
        Put(titleRow,studio,Dock.Right);Put(titleRow,walkTrack);
        var find=new DockPanel();
        Put(find,reset,Dock.Right);Put(find,T("Поиск",14,Gold,true),Dock.Left);Put(find,search);
        var filters=Columns((source,1),(section,1.24),(kind,.87));
        var panel=Card(Stack(toolbar,titleRow,help,progress),10);Put(root,panel);
        Put(root,filters);Put(root,find);Put(root,count);
        routePanel=new DockPanel();
        Put(routePanel,copyRoute,Dock.Right);Put(routePanel,replay,Dock.Right);Put(routePanel,routeTitle);
        var actions=new DockPanel{LastChildFill=false};
        Put(actions,clear,Dock.Right);Put(actions,saveMap,Dock.Right);Put(actions,aim,Dock.Left);Put(actions,copy,Dock.Left);
        var footer=Stack(routePanel,label,detail,actions,report);
        Put(root,footer,Dock.Bottom);
        var center=new Grid();center.Children.Add(table);center.Children.Add(empty);
        Put(root,center);
        void Compact(){
            bool small=window.ActualHeight<680||window.ActualWidth<740;
            bool shortWindow=window.ActualHeight<515;
            help.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            routeTitle.TextWrapping=shortWindow?TextWrapping.NoWrap:TextWrapping.Wrap;
            detail.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            count.Visibility=shortWindow?Visibility.Collapsed:Visibility.Visible;
            heading.FontSize=small?18:24;
            foreach(var t in new[]{routeTitle,report,label})
                t.Margin=small?new Thickness(4,2,4,2):new Thickness(4,5,6,5);
            panel.Padding=new Thickness(small?3:10);
            root.Margin=new Thickness(small?5:14,small?2:10,small?5:14,small?2:10);
            savedInfo.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            songLabel.Text=small?"Название песни":"Песня для редакторов";
            studio.FontSize=small?12:14;
            foreach(var b in new[]{start,stop,aim,copy,clear,reset,close,export,explore,saveMap,replay,copyRoute}){
                b.Padding=small?new Thickness(8,4,8,4):new Thickness(12,7,12,7);
                b.FontSize=small?12:14;b.MinHeight=small?29:35;
            }
        }
        window.SizeChanged+=(_,_)=>Compact();
        window.Loaded+=(_,_)=>{Compact();search.Focus();};
        timer.Tick+=async(_,_)=>await Scan();
        screen.SelectionChanged+=(_,_)=>{Halt();Refresh(true);Info("Выбран другой монитор. Нажми «Считать окно Chrome».");};
        walkTrack.TextChanged+=(_,_)=>{
            studio.IsChecked=false;
            studio.IsEnabled=walk==null&&!string.IsNullOrWhiteSpace(walkTrack.Text);
        };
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
            if(e.Key==Key.Escape){e.Handled=true;if(walk!=null)CancelNavigation();else window.Close();return;}
            if(walk!=null)return;
            if(e.Key==Key.C&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&marker!=""){
                e.Handled=true;Copy(true);return;
            }
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.F){e.Handled=true;search.Focus();search.SelectAll();}
            if(e.Key==Key.C&&tag!=""&&(!search.IsKeyboardFocusWithin||search.SelectionLength==0)
                &&(!walkTrack.IsKeyboardFocusWithin||walkTrack.SelectionLength==0)){e.Handled=true;Copy(false);}
        };
        window.Closing+=(_,_)=>{closed=true;walk?.Cancel();Halt();};
        Refresh(true);
        Info(warning!=""?warning:"Справочник доступен без Chrome. При просмотре не перекрывай нужную кнопку окном карты.",warning!=""?Gold:Muted);
        window.ShowDialog();
    }
}
