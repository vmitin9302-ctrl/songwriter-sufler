using System.Runtime.CompilerServices;
using System.Windows.Automation;
using E=System.Windows.Automation.AutomationElement;

namespace Studio;

static partial class ChromeDemo {
    public sealed record Seen(string Path,string State,string Kind,string Label,string Id,bool Shown,bool Enabled){
        // null is a read-only observation, "" is the verified home screen.
        public string Trail {get;init;}
        // A discoverable path is not proof of replay. Older maps have no dates.
        public DateTimeOffset? ObservedUtc {get;init;}
        public DateTimeOffset? ReplayedUtc {get;init;}
        public double? Minimum {get;init;}
        public double? Maximum {get;init;}
        public double? SmallChange {get;init;}
    }

    // The UI owns the lifetime of the catalogue. Keep no persisted browser
    // state, URL parameters, field values, text excerpts or element handles.
    sealed record ScanKey(IntPtr Window,int Pid,int[] Document,int[] Runtime,ControlType Type,string Name,string Id);
    static readonly ConditionalWeakTable<Seen,ScanKey> ScanKeys=new();
    static readonly Dictionary<ControlType,string> ControlNames=new(){
        [ControlType.Button]="Кнопка", [ControlType.Hyperlink]="Ссылка", [ControlType.Edit]="Поле ввода",
        [ControlType.CheckBox]="Флажок", [ControlType.RadioButton]="Переключатель", [ControlType.ComboBox]="Поле выбора",
        [ControlType.List]="Список", [ControlType.ListItem]="Пункт списка", [ControlType.Menu]="Меню",
        [ControlType.MenuItem]="Пункт меню", [ControlType.MenuBar]="Строка меню", [ControlType.Tab]="Вкладки",
        [ControlType.TabItem]="Вкладка", [ControlType.Tree]="Дерево", [ControlType.TreeItem]="Узел дерева",
        [ControlType.Slider]="Ползунок", [ControlType.Spinner]="Числовое поле", [ControlType.Calendar]="Календарь",
        [ControlType.SplitButton]="Кнопка с меню", [ControlType.ScrollBar]="Прокрутка",
        [ControlType.Thumb]="Бегунок", [ControlType.DataGrid]="Таблица", [ControlType.DataItem]="Строка таблицы",
        [ControlType.ToolBar]="Панель инструментов", [ControlType.HeaderItem]="Заголовок столбца"
    };
    const int ScanLimit=3000;
    static bool ReadCurrent(Page page)=>page!=null&&ReadAllowed(Value(page.Document),out var uri)&&uri==page.Url;

    // One provider round trip for the filtered subtree. ValuePattern is never
    // requested for controls. A document's Value is read only to check its URL.
    static CacheRequest ScanRequest(){
        var types=ControlNames.Keys.Concat(new[]{ControlType.Document,ControlType.Window});
        List<Condition> filters=[..types.Select(type=>By(E.ControlTypeProperty,type))];
        foreach(var p in new[]{E.IsInvokePatternAvailableProperty,E.IsTogglePatternAvailableProperty,
            E.IsExpandCollapsePatternAvailableProperty,E.IsSelectionItemPatternAvailableProperty})
            filters.Add(By(p,true));
        // Preserve frame owners and common overlay ancestors across filtering.
        filters.Add(By(E.NameProperty,EditorCaption));
        // Select public headings only. Never add every StaticText from the page.
        filters.Add(ByNames(PublicHeadings.Value.Keys));
        filters.Add(By(E.AutomationIdProperty,"sm"));
        filters.Add(By(E.AutomationIdProperty,"shareChoiceOverlay"));
        filters.Add(By(E.AutomationIdProperty,"nyDialog"));
        filters.Add(By(E.AutomationIdProperty,"zeroCreditsModal"));
        filters.Add(By(E.AutomationIdProperty,"zeroCreditsWithDemoModal"));
        filters.Add(By(E.AutomationIdProperty,"trackMenuModal"));
        var request=new CacheRequest { TreeScope=TreeScope.Subtree,TreeFilter=new OrCondition(filters.ToArray()) };
        foreach(var p in new[]{E.ControlTypeProperty,E.AutomationIdProperty,E.NameProperty,E.ClassNameProperty,
            E.RuntimeIdProperty,E.IsEnabledProperty,E.IsOffscreenProperty,E.IsPasswordProperty,
            ExpandCollapsePattern.ExpandCollapseStateProperty,SelectionItemPattern.IsSelectedProperty,
            RangeValuePattern.MinimumProperty,RangeValuePattern.MaximumProperty,RangeValuePattern.SmallChangeProperty,
            E.BoundingRectangleProperty,E.IsInvokePatternAvailableProperty,E.IsTogglePatternAvailableProperty,
            E.IsExpandCollapsePatternAvailableProperty,E.IsSelectionItemPatternAvailableProperty})request.Add(p);
        return request;
    }
    static string ScanKind(E e){
        if(ControlNames.TryGetValue(e.Cached.ControlType,out var kind))return kind;
        if(e.GetCachedPropertyValue(E.IsTogglePatternAvailableProperty) is true)return "Переключатель";
        if(e.GetCachedPropertyValue(E.IsExpandCollapsePatternAvailableProperty) is true)return "Раскрывающийся список";
        if(e.GetCachedPropertyValue(E.IsSelectionItemPatternAvailableProperty) is true)return "Вариант";
        if(e.GetCachedPropertyValue(E.IsInvokePatternAvailableProperty) is true)return "Кнопка";
        return "";
    }
    static string ScanEditor(Page page){
        if(page.Url.AbsolutePath.TrimEnd('/')=="/webapp/story-editor")return "Видео для сторис";
        return page.Url.Query.Contains("mode=simple",StringComparison.Ordinal)?"Страница песни":"Песня в подарок";
    }
    static bool ScanVisible(E e){
        var b=e.Cached.BoundingRectangle;
        return !e.Cached.IsOffscreen&&!b.IsEmpty&&b.Width>1&&b.Height>1;
    }
    static List<Seen> Scan(Page page,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(!ReadCurrent(page))return new();
        var root=page.Document.GetUpdatedCache(ScanRequest());
        int[] docId=page.Document.GetRuntimeId();
        var found=new List<(E Element,string Kind,string Section,string Group)>();
        string selected="";
        int inspected=0;
        void Visit(E parent,string section,int depth,bool editor,bool frame,string tabs=""){ 
            if(depth>48||found.Count>=ScanLimit||inspected>=20000)return;
            var children=parent.CachedChildren;
            if(children==null)return;
            foreach(E e in children){
                token.ThrowIfCancellationRequested();
                if(found.Count>=ScanLimit||++inspected>20000)break;
                if(e.Cached.IsPassword)continue;
                var type=e.Cached.ControlType;
                var id=e.Cached.AutomationId;
                var name=CleanLabel(e.Cached.Name);
                string state=section;
                if(type==ControlType.Document){
                    if(!EditorUrl(page.Url)||editor)continue;
                    // A Chrome iframe may expose an outer document control
                    // followed by its inner RootWebArea, or just the root.
                    if((frame||name==EditorCaption)&&Value(e)=="about:srcdoc"){
                        Visit(e,ScanEditor(page),depth+1,true,false);
                    }else if(!frame&&name==EditorCaption&&id!="RootWebArea"){
                        Visit(e,state,depth+1,false,true);
                    }
                    continue;
                }
                if(frame)continue;
                if(id=="sm"&&SongsPage(page.Url.AbsolutePath))state="Студия звука";
                else if(id is "zeroCreditsModal" or "zeroCreditsWithDemoModal")state="Пополнение";
                else if(id=="nyDialog")state="Фотоконкурс";
                else if(id=="shareChoiceOverlay")state="Как поделиться песней";
                else if(id=="trackMenuModal"||type==ControlType.Window&&name==TrackCaption)state=TrackCaption;
                else if(type==ControlType.Window&&state=="")state="Диалог";
                if(!editor&&name==EditorCaption&&EditorUrl(page.Url)){
                    Visit(e,state,depth+1,false,true);continue;
                }
                if(type!=ControlType.Window){
                    var kind=ScanKind(e);
                    if(kind==""&&(type==ControlType.Text||type==ControlType.Group||type==ControlType.Custom||type==ControlType.Pane)
                        &&PublicHeadings.Value.ContainsKey(name))kind="Раздел";
                    if(kind!=""){
                        if(editor&&(e.Cached.ClassName??"").Split(' ').Contains("selected")&&
                            name is "Дизайн" or "Открытие" or "Текст" or "Цвет" or "Фото" or "Шрифт" or "Эффекты" or "Форма" or "Визуализатор")
                            selected=name;
                        found.Add((e,kind,state,tabs));
                    }
                }
                Visit(e,state,depth+1,editor,false,type==ControlType.Tab?
                    "list"+string.Join(".",e.GetCachedPropertyValue(E.RuntimeIdProperty) as int[]??[]):tabs);
            }
        }
        Visit(root,"",0,false,false);
        if(!ReadCurrent(page))return new();
        List<Seen> result=new(found.Count);
        int anonymous=0;
        foreach(var (el,kind,section,group) in found){
            token.ThrowIfCancellationRequested();
            string id=el.Cached.AutomationId??"";
            string raw=el.Cached.Name??"";
            string label=CleanLabel(raw);
            if(EditorUrl(page.Url)&&kind=="Кнопка"&&(el.Cached.ClassName??"").Split(' ').Contains("thumb")){
                label=ThumbnailCaption(section,label);
                if(label=="")continue;
            }
            if(kind=="Раздел"&&PublicHeadings.Value.TryGetValue(label,out var canonical))label=canonical;
            if(label=="")label=id!=""?"#"+id:$"Без подписи №{++anonymous}";
            if(label.Length>160)label=label[..159]+"…";
            string state=section;
            if(selected!=""&&EditorUrl(page.Url)&&state==ScanEditor(page))state+=" · "+selected;
            var entry=new Seen(page.Url.AbsolutePath,state,kind,label,id,ScanVisible(el),el.Cached.IsEnabled);
            if(kind=="Раздел"&&!MatchingTags(entry).Any())continue;
            if(kind=="Ползунок"){
                // Range bounds are metadata. Never read the current value of a user control.
                double? Bound(AutomationProperty p)=>el.GetCachedPropertyValue(p,true) is double x&&double.IsFinite(x)?x:null;
                entry=entry with{Minimum=Bound(RangeValuePattern.MinimumProperty),Maximum=Bound(RangeValuePattern.MaximumProperty),
                    SmallChange=Bound(RangeValuePattern.SmallChangeProperty) is double inc&&inc>0?inc:null};
            }
            if(el.GetCachedPropertyValue(E.RuntimeIdProperty) is int[] runtime&&runtime.Length>0)
                ScanKeys.Add(entry,new ScanKey(page.H,page.Pid,docId,runtime,el.Cached.ControlType,raw,id));
            CacheNavigation(entry,el,group);
            result.Add(entry);
        }
        if(ReadCurrent(page))RegisterHome(page,result);
        return result;
    }
    // Hovering uses the identity of the original node, not the first match
    // for a repeated label. A re-rendered page needs a fresh scan.
    static bool StillSeen(Page page,E element,ScanKey key){
        if(!ReadCurrent(page)||element.Current.IsPassword||element.Current.ControlType!=key.Type||
            element.Current.Name!=key.Name||element.Current.AutomationId!=key.Id||
            !Automation.Compare(element.GetRuntimeId(),key.Runtime))return false;
        return ContextOf(page,element,"",out _);
    }
    static Target FindSeen(Page page,Seen item,long monitor,bool scroll,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(item==null||monitor==0||!ScanKeys.TryGetValue(item,out var key)||!ReadCurrent(page)||
            key.Window!=page.H||key.Pid!=page.Pid||page.Url.AbsolutePath!=item.Path||
            !Automation.Compare(key.Document,page.Document.GetRuntimeId()))return null;
        var filter=new AndCondition(By(E.ControlTypeProperty,key.Type),By(E.IsPasswordProperty,false),
            key.Id!=""?By(E.AutomationIdProperty,key.Id):By(E.NameProperty,key.Name));
        E matched=null;
        foreach(var e in Search(page.Document,filter,token)){
            if(!Automation.Compare(e.GetRuntimeId(),key.Runtime))continue;
            if(matched!=null)return null;
            matched=e;
        }
        if(matched==null||!StillSeen(page,matched,key))return null;
        var initial=Position(page,matched,monitor);
        if(initial!=null&&AtPoint(initial,false))return initial;
        if(!scroll||initial!=null&&GetAncestor(WindowFromPoint(initial.Pt),2)!=page.H||
            !matched.TryGetCurrentPattern(ScrollItemPattern.Pattern,out var pattern))return null;
        token.ThrowIfCancellationRequested();
        if(!StillSeen(page,matched,key))return null;
        GuardInput(page);PresenterControl.Check();token.ThrowIfCancellationRequested();
        ((ScrollItemPattern)pattern).ScrollIntoView();
        for(int i=0;i<5;i++){
            token.WaitHandle.WaitOne(85);token.ThrowIfCancellationRequested();
            var result=Position(page,matched,monitor);
            if(result!=null&&AtPoint(result,false)&&StillSeen(page,matched,key))return result;
        }
        return null;
    }
}
