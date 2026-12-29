using System.IO;
using System.Windows.Automation;
using System.Runtime.CompilerServices;
using E=System.Windows.Automation.AutomationElement;
namespace Studio;

static partial class ChromeDemo {
    // These capabilities only live for the duration of one UIA snapshot.
    // The persisted route is just a hint. A new scan must grant each step.
    sealed record Panel(string Key,string Group,bool Open,string Destination="",bool CanReadState=false);
    static readonly ConditionalWeakTable<Seen,Panel> Navigation=new();
#if BROWSER_CHECK
    static readonly HashSet<string> TracePanels=new();
#endif
    static Panel Capability(Seen item)=>item!=null&&Navigation.TryGetValue(item,out var p)?p:null;
    static void CacheNavigation(Seen row,E el,string group=""){
        if(!row.Enabled||row.State!=""||row.Id=="toolsToggleBtn"||!LearnedMap.SafeCaption(row.Label)||
            row.Id!=""&&(!LearnedMap.SafeCaption(row.Id)||row.Id!="createFab"&&Risk.IsMatch(row.Id))||row.Label.EndsWith('…'))return;
        string css=CleanLabel(el.Cached.ClassName);
        string type=ReviewedPanel(row.Path,row.Kind,row.Label,row.Id,css);
        string label=row.Label;
        if(row.Kind=="Ссылка"){
            if(!NavName(label)||!NavCaptions.Contains(label)&&!Topic(row.Path))return;
            string href;
            try{href=Value(el);}catch(ElementNotAvailableException){return;}
            if(!ReadAllowed(href,out var u)||!StudyRoute(u)||!Topic(u.AbsolutePath)||u.Query!=""||
                u.AbsolutePath.TrimEnd('/')==row.Path.TrimEnd('/'))return;
            Navigation.Add(row,new Panel("L|"+u.AbsolutePath+"|"+label,"link",false,u.AbsolutePath));
            return;
        }
        if(row.Id=="createFab"&&row.Path=="/webapp/songs"&&label=="Создать"&&
            row.Kind is "Кнопка" or "Кнопка с меню"&&css is "" or "create-fab")type="toggle";
        var state=el.GetCachedPropertyValue(ExpandCollapsePattern.ExpandCollapseStateProperty,true);
        bool expanded=state is ExpandCollapseState.Expanded or ExpandCollapseState.PartiallyExpanded;
        bool selected=el.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty,true) is true;
#if BROWSER_CHECK
        if(testRoot!=null&&row.Id is "sectionsButton" or "overviewTab" or "hintsTab" or "detailsButton" or "createFab"&&
            !TracePanels.Contains(row.Id+expanded+selected)){
            TracePanels.Add(row.Id+expanded+selected);
            File.AppendAllText("smoke.txt",$"PANEL {row.Id} {row.Kind} {group} [{css}] state={state} selected={selected}\n");
        }
#endif
        if(type==""){
            if(!NavName(label)||Risk.IsMatch(css)||row.Id=="fineToggle"||label.Length>68)return;
            // Only structural tabs inside a tab list, or identified disclosure
            // controls with a navigation caption. Never infer actions from text.
            if(row.Kind=="Вкладка"&&group!=""&&NavCaptions.Contains(label)&&el.Cached.ControlType==ControlType.TabItem&&
                el.GetCachedPropertyValue(E.IsSelectionItemPatternAvailableProperty) is true)type="tab:"+group;
            else if(row.Kind is "Кнопка" or "Кнопка с меню" or "Раскрывающийся список"&&
                row.Id!=""&&NavCaptions.Contains(label)&&
                el.GetCachedPropertyValue(E.IsExpandCollapsePatternAvailableProperty) is true&&
                state is ExpandCollapseState.Expanded or ExpandCollapseState.Collapsed)type="toggle";
            else return;
        }
        bool tab=type.StartsWith("tab:",StringComparison.Ordinal);
        string key=(tab?"T":"D")+"|"+row.Id+"|"+label;
        if(!ValidEdge(key))return;
        bool open=tab?selected||ReviewedSelected(css):expanded||label is "Свернуть" or "Скрыть все жанры";
        Navigation.Add(row,new(key,type,open,CanReadState:tab||state is ExpandCollapseState.Collapsed or ExpandCollapseState.Expanded||row.Id is "genreAllToggle" or "moreChip"));
    }
    static bool SameExposure(List<Seen> a,List<Seen> b)=>a.SequenceEqual(b)&&
        a.Select(Capability).SequenceEqual(b.Select(Capability));
    static string Signature(IEnumerable<Seen> controls)=>string.Join("\n",controls.Select(e=>
        string.Join("|",e.Kind,e.Id,e.Label,e.State,e.Enabled,Capability(e)?.Open)).Order(StringComparer.Ordinal));
    static Seen FindPanel(List<Seen> rows,string key,bool closing=false){
        var parts=key.Split('|');
        var options=rows.Where(e=>Capability(e)?.Key==key||
            closing&&parts.Length==3&&parts[0]=="D"&&parts[1] is "moreChip" or "genreAllToggle"&&
            e.Id==parts[1]&&Capability(e)?.Group=="toggle").Take(2).ToArray();
        return options.Length==1?options[0]:null;
    }
    static bool SameEdge(Seen item,string key,string group,bool closing){
        var p=Capability(item);
        return p!=null&&p.Group==group&&(p.Key==key||closing&&p.Group=="toggle"&&item.Id is "moreChip" or "genreAllToggle"&&key.Split('|')[1]==item.Id);
    }
    static bool ActiveTab(List<Seen> rows,string group,string expected){
        var active=rows.Select(Capability).Where(p=>p is {Open:true}&&p.Group==group).Take(2).ToArray();
        return active.Length==1&&active[0].Key==expected;
    }
    // Resolve twice using independent snapshots. A DOM replacement, duplicate
    // caption, different Chrome window, changed URL or moved cursor cancels input.
    static async Task<bool> ClickPanel(Binding b,string path,string key,string group,bool closing,CancellationToken token,string expectedTab=null){
        if(!await Busy.WaitAsync(0,token).ConfigureAwait(false))throw new IOException("Указатель занят.");
        try{
            var anchor=MouseAnchor();
            var foreground=GetForegroundWindow();
            var origin=await Inspect(()=>MustStay(b,path),token).ConfigureAwait(false);
            string reason="";
            (Target target,Panel panel) Locate(bool scroll,bool cursor){
                token.ThrowIfCancellationRequested();
                if(!cursor)KeepMouse(anchor);
                var page=MustStay(b,path);
                if(GetForegroundWindow()!=foreground||!SamePage(origin,page))throw new IOException("Окно изменилось. Проверь Chrome.");
                var rows=Scan(page,token);
                GuardDialogs(rows);
                if(expectedTab!=null&&!ActiveTab(rows,group,expectedTab))
                    throw new IOException("Активная вкладка сменилась во время обхода.");
                var row=FindPanel(rows,key,closing);
                if(!SameEdge(row,key,group,closing)){reason="edge";return (null,null);}
                if(!cursor)KeepMouse(anchor);
                var t=FindSeen(page,row,b.Monitor,scroll,token);
                if(t==null){reason="target";return (null,null);}
                if(!t.Item.Current.IsEnabled||!AtPoint(t,cursor)){reason="hit";return (null,null);}
                if(group=="link"&&(!ReadAllowed(Value(t.Item),out var dest)||!ScreenMatch(dest,Capability(row).Destination)))
                    throw new IOException("Адрес ссылки изменился. Проверь Chrome.");
                return (t,Capability(row));
            }
            // Chromium can expose a newly mounted node in a scan before its
            // physical hit test is ready. Retry discovery only, never input.
            var clock=System.Diagnostics.Stopwatch.StartNew();
            (Target target,Panel panel) before=default;
            for(int attempt=1;;attempt++){
                try{before=await Inspect(()=>Locate(attempt==1,false),token).ConfigureAwait(false);}
                catch(Exception ex) when(Transient(ex)){reason=ex.GetType().Name;}
                KeepMouse(anchor);
                if(GetForegroundWindow()!=foreground||!FocusOk(b.H))return false;
                if(before.target!=null)break;
#if BROWSER_CHECK
                if(testRoot!=null)File.AppendAllText("smoke.txt",$"PANEL WAIT {key} attempt={attempt} reason={reason} ms={clock.ElapsedMilliseconds}\n");
#endif
                if(reason=="edge"&&closing||clock.ElapsedMilliseconds>=930)return false;
                await Task.Delay(95,token).ConfigureAwait(false);
            }
            if(before.panel.Open&&(!closing||group.StartsWith("tab:",StringComparison.Ordinal)))return false;
            if(closing&&group=="toggle"&&before.panel.CanReadState&&!before.panel.Open)return false;
            RehearsalSight.Before(anchor.X,anchor.Y);
            await MiniSkydive.AimFromAsync(anchor.X,anchor.Y,before.target.Pt.X,before.target.Pt.Y,token).ConfigureAwait(false);
            await ShowLanding(before.target,true,token).ConfigureAwait(false);
            await Task.Delay(110,token).ConfigureAwait(false);
            await Inspect(()=>{
                var after=Locate(false,true);
                if(after.target==null||after.panel!=before.panel||!SamePage(before.target.Page,after.target.Page)||
                    !Same(before.target.Item,after.target.Item)||before.target.Name!=after.target.Name||!ReadCurrent(after.target.Page))
                    throw new IOException("Меню или указатель изменились. Нажатие отменено.");
                Click(after.target,token);
                return true;
            },token).ConfigureAwait(false);
            if(group=="link")await WaitDestination(b,path,before.panel.Destination,token);
            return true;
        }finally{Busy.Release();}
    }
    static async Task WaitDestination(Binding b,string path,string destination,CancellationToken token){
        for(int i=0;i<30;i++){
            await Task.Delay(205,token).ConfigureAwait(false);
            try{
                if(await Inspect(()=>{
                    var p=Current(b);
                    if(p==null||!FocusOk(b.H))return false;
                    if(ScreenMatch(p.Url,destination))return true;
                    if(!ScreenMatch(p.Url,path))throw new IOException("Открылся другой раздел. Проверь Chrome.");
                    return false;
                },token).ConfigureAwait(false))return;
            }catch(ElementNotAvailableException){}
        }
        throw new IOException("Chrome не подтвердил переход. Проверь вкладку.");
    }
}
