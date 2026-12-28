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
        var learned=new LearnedMap(Library.Folder);
        var disk=new Dictionary<MapKey,Seen>();
        bool mapError=false;
        try{
            foreach(var row in learned.Load())disk[MapId(row)]=row;
            foreach(var pair in disk)siteMemory.TryAdd(pair.Key,pair.Value);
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
        var help=T("Открой главную easysong.ru/webapp в отдельной вкладке. «Изучить сайт» само пройдёт по доступным разделам. Для редакторов можно указать одну песню.",14,Muted);
        var walkTrack=Input("");
        walkTrack.FontSize=14;walkTrack.MinHeight=34;walkTrack.Padding=new Thickness(8,5,8,5);
        walkTrack.ToolTip="Необязательно. Точное название своей песни для просмотра меню и вкладок оформления.";
        AutomationProperties.SetName(walkTrack,"Песня для просмотра редакторов");
        var progress=new ProgressBar{Minimum=0,Maximum=1,Height=4,Foreground=Gold,Background=Soft,Visibility=Visibility.Collapsed,Margin=new Thickness(4)};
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
        CancellationTokenSource walk=null;
        Button start=null,stop=null,aim=null,copy=null,clear=null,explore=null,export=null,saveMap=null;
        var savedInfo=T("",13,Green,true);Trim(savedInfo);
        string missing="";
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
            label.Text=row==null?"Выбери элемент в списке":tag==""?"Для этого элемента нет метки":tag;
            detail.Text=tag.StartsWith("@ПОКАЗАТЬ ",StringComparison.Ordinal)
                ?"Метка содержит подпись элемента. Проверь её перед вставкой в сценарий."
                :row==null?"Ctrl + F — поиск. Ctrl + C — скопировать метку. Esc — закрыть карту."
                :tag!=""?ChromeDemo.Describe(tag)+"   ·   Вставь под репликой.":"Можно навести указатель на доступный элемент в Chrome.";
            copy.IsEnabled=tag!=""&&walk==null;
            screen.IsEnabled=walk==null;walkTrack.IsEnabled=walk==null;
            explore.IsEnabled=walk==null&&point==null&&screen.SelectedIndex>=0&&!mapError;
            export.IsEnabled=walk==null;
            saveMap.IsEnabled=walk==null&&!mapError&&siteMemory.Count>0;
            aim.IsEnabled=target?.Enabled==true&&point==null;
            ToolTipService.SetShowOnDisabled(aim,true);
            aim.ToolTip=mode==2?"Чтобы навести, считай окно Chrome и выбери элемент в нём."
                :mode==1&&row!=null&&multiplicity.GetValueOrDefault(row.Key)>1?"Есть несколько совпадений. Выбери конкретную строку в «Окно Chrome»."
                :target==null?"Элемент должен быть в последнем просмотре Chrome.":"Указатель переместится без нажатия. Если нужно, Chrome прокрутит страницу.";
            start.IsEnabled=screen.SelectedIndex>=0&&session==null&&point==null&&walk==null;
            stop.IsEnabled=session!=null||point!=null||walk!=null;
            clear.IsEnabled=walk==null&&(mapError||siteMemory.Count>0||session!=null);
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
                        state=disk.ContainsKey(key)?"Сохранено":"В памяти";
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
        void Persist(IEnumerable<Seen> items){
            if(mapError)throw new IOException("Сначала проверь прежний файл карты.");
            var union=new Dictionary<MapKey,Seen>(disk);
            foreach(var item in items)union[MapId(item)]=item;
            learned.Save(union.Values);
            disk.Clear();
            foreach(var item in learned.Load())disk[MapId(item)]=item;
            Saved();
        }
        void SaveNow(){
            try{
                Persist(siteMemory.Values);Refresh();
                Info($"Сохранено на этом ПК — {disk.Count}. Поля ввода и чувствительные подписи отфильтрованы.",Green);
            }catch(Exception e){Info(e.Message,Gold);}
        }
        void Guide(){
            try{
                var dialog=new SaveFileDialog{FileName="Songwriter-GPT.txt",Filter="Файл для GPT|*.txt",Title="Сохранить команды и публичные подписи для помощника"};
                if(dialog.ShowDialog(window)!=true)return;
                File.WriteAllText(dialog.FileName,ChromeDemo.BuildGuide(disk.Values,catalogue.Values),new UTF8Encoding(true));
                Info("Готово. Добавь этот файл в базу знаний своего GPT. Автоматической отправки нет.",Green);
            }catch(Exception e){Info(e.Message,Gold);}
        }
        async void Walk(){
            if(walk!=null||point!=null||closed||screen.SelectedIndex<0||mapError)return;
            var chosen=screens[screen.SelectedIndex];
            string track=walkTrack.Text.Trim();
            string text="Сохрани черновики и открой главную Сонграйтера в отдельной вкладке Chrome. Останови запись FocuSee.\n\n"+
                "Суфлёр будет нажимать кнопки навигации на мониторе "+chosen.Name+" и увидит доступные тебе разделы, включая песни и медиа. Не двигай мышь. Сайт может показывать личные данные."+
                (track==""?" Редакторы трека будут пропущены.":" Будут открыты меню и редакторы выбранной песни без сохранения.")+
                "\n\nПодписи элементов могут содержать названия треков. Карта шифруется для этой учётной записи Windows и остаётся на этом ПК. F8 остановит обход. Начать?";
            if(MessageBox.Show(window,text,"Изучение Сонграйтера",MessageBoxButton.YesNo,MessageBoxImage.Information)!=MessageBoxResult.Yes)return;
            var handle=new WindowInteropHelper(window).Handle;
            var sourceHook=HwndSource.FromHwnd(handle);
            const int stopId=0x53F6;
            if(sourceHook==null||!RegisterHotKey(handle,stopId,0x4000,0x77)){
                Info("F8 занята другой программой. Освободи её для остановки обхода.",Gold);return;
            }
            using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(14));
            nint OnKey(nint w,int msg,nint id,nint arg,ref bool handled){
                if(msg==0x0312&&id==stopId){cancel.Cancel();handled=true;}return 0;
            }
            sourceHook.AddHook(OnKey);
            Halt();walk=cancel;lastDisplay=chosen.Handle;
            missing="";source.SelectedIndex=1;search.Clear();savedSection[1]=savedKind[1]=null;
            progress.Visibility=Visibility.Visible;progress.Value=0;
            Refresh(true);Info("Подключаюсь к главной странице. F8 — остановить.",Green);
            string last="Подключение";
            int before=disk.Count;
            void Show(ChromeDemo.Discovery d){
                void Apply(){
                    if(closed||walk!=cancel||cancel.IsCancellationRequested)return;
                    last=d.Title;
                    progress.Maximum=d.Total;progress.Value=d.Index;
                    if(d.Controls!=null){
                        RememberMap(d.Controls);
                        Persist(d.Controls);
                        Refresh(true);
                    }
                    Info($"{d.Index} / {d.Total}   ·   {last}   ·   {d.Status}   ·   F8 стоп",Gold);
                }
                if(window.Dispatcher.CheckAccess())Apply();
                else window.Dispatcher.Invoke(Apply);
            }
            try{
                var binding=await ChromeDemo.ConnectAsync(chosen.Handle,true,cancel.Token);
                var summary=await ChromeDemo.ExploreAsync(binding,track,Show,cancel.Token);
                if(closed)return;
                missing=string.Join("\n",summary.Missed);
                string note=$"Открыто {summary.Opened} из {summary.Total}. Новых записей — {Math.Max(0,disk.Count-before)}. Пропущено — {summary.Missed.Count}.";
                Info(note,Green);
                MessageBox.Show(window,note+"\nСохранено на этом ПК — "+disk.Count+". Для новых сценариев нажми «Для GPT»."+
                    (missing==""?"":"\n\nПропущены или недоступны\n"+missing)+
                    (track==""?"\n\nРедакторы трека пропущены без названия песни.":""),
                    "Изучение завершено",MessageBoxButton.OK,MessageBoxImage.Information);
            }catch(OperationCanceledException){if(!closed)Info("Остановлено. Уже изученные экраны сохранены.",Gold);}
            catch(Exception e){if(!closed)Info(last+"  ·  "+e.Message,Gold);}
            finally{
                UnregisterHotKey(handle,stopId);
                if(!sourceHook.IsDisposed)sourceHook.RemoveHook(OnKey);
                walk=null;
                if(!closed){progress.Visibility=Visibility.Collapsed;Refresh(true);}
            }
        }
        void Clear(){
            if(walk!=null)return;
            if(MessageBox.Show(window,"Удалить сохранённую карту и очистить память просмотра? Проекты и справочник останутся.","Карта приложения",
                MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            try{learned.Clear();disk.Clear();mapError=false;Saved();}
            catch(IOException e){Info(e.Message,Gold);return;}
            Halt();siteMemory.Clear();history[0]=history[1]=null;
            savedSection[0]=savedSection[1]=savedKind[0]=savedKind[1]=null;
            Refresh(true);Info("Память карты очищена. Справочник сохранён.");
        }
        explore=Command("Изучить сайт",Walk,true,"Автоматически открыть разделы и сохранить карту");
        export=Command("Для GPT",Guide,false,"Сохранить список команд без личных подписей");
        saveMap=Command("Запомнить",SaveNow,false,"Сохранить элементы текущего сеанса на этом ПК");
        start=Command("Считать окно Chrome",Begin,false);
        stop=Command("Остановить",()=>{
            if(walk!=null){walk.Cancel();return;}
            if(mode==0&&table.SelectedItem is MapRow selected){
                history[1]=MapId(selected.Item);
                savedSection[1]=savedSection[0];savedKind[1]=savedKind[0];
            }
            Halt();
            if(mode==0&&siteMemory.Count>0)source.SelectedIndex=1;
            else Refresh(true);
            Info("Просмотр остановлен. Нажми «Запомнить», чтобы сохранить находки на этом ПК.");
        });
        aim=Command("Навести",Point,true);
        copy=Command("Копировать метку",Copy,false,"Ctrl + C");
        clear=Command("Очистить",Clear,false,"Остановить просмотр и очистить данные из памяти");
        var reset=Command("Сбросить",()=>{
            savedSection[mode]=savedKind[mode]=null;search.Clear();Refresh(true);
        },false,"Сбросить фильтры и поиск");
        var close=Command("Закрыть",window.Close,false,"Esc");
        var top=new DockPanel();
        Put(top,close,Dock.Right);Put(top,export,Dock.Right);Put(top,heading);Put(root,top);
        var toolbar=new DockPanel();
        Put(toolbar,stop,Dock.Right);Put(toolbar,explore,Dock.Right);Put(toolbar,start,Dock.Right);Put(toolbar,screen);
        var titleRow=new DockPanel();
        Put(titleRow,T("Песня для редакторов",13,Muted),Dock.Left);
        Put(titleRow,savedInfo,Dock.Right);Put(titleRow,walkTrack);
        var find=new DockPanel();
        Put(find,reset,Dock.Right);Put(find,T("Поиск",14,Gold,true),Dock.Left);Put(find,search);
        var filters=Columns((source,1),(section,1.24),(kind,.87));
        var panel=Card(Stack(toolbar,titleRow,help,progress),10);Put(root,panel);
        Put(root,filters);Put(root,find);Put(root,count);
        var actions=new DockPanel();
        Put(actions,clear,Dock.Right);Put(actions,saveMap,Dock.Right);Put(actions,aim,Dock.Left);Put(actions,copy,Dock.Left);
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
            savedInfo.Visibility=small?Visibility.Collapsed:Visibility.Visible;
            foreach(var b in new[]{start,stop,aim,copy,clear,reset,close,export,explore,saveMap}){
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
            if(e.Key==Key.Escape){e.Handled=true;if(walk!=null)walk.Cancel();else window.Close();return;}
            if(walk!=null)return;
            if(Keyboard.Modifiers!=ModifierKeys.Control)return;
            if(e.Key==Key.F){e.Handled=true;search.Focus();search.SelectAll();}
            if(e.Key==Key.C&&tag!=""&&(!search.IsKeyboardFocusWithin||search.SelectionLength==0)){e.Handled=true;Copy();}
        };
        window.Closing+=(_,_)=>{closed=true;walk?.Cancel();Halt();};
        Refresh(true);
        Info(warning!=""?warning:"Справочник доступен без Chrome. При просмотре не перекрывай нужную кнопку окном карты.",warning!=""?Gold:Muted);
        window.ShowDialog();
    }
}
