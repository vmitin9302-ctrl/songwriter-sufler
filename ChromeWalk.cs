using System.IO;
using System.Windows.Automation;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Diagnostics;
using E=System.Windows.Automation.AutomationElement;
namespace Studio;

static partial class ChromeDemo {
    public sealed record Discovery(int Index,int Total,string Title,string Status,List<Seen> Controls=null);
    public sealed record WalkSummary(int Opened,int Total,List<string> Missed);
    sealed record Visit(string Tag,string Title,string Destination);
    static Page compactSource;
    static bool compactViaHub;
    static readonly HashSet<string> CompactScreens=new(StringComparer.Ordinal){"pitch","subtitles","gif","voice","cartoon","greeting","neuroavatar"};
    // Seed navigation is derived from the existing reviewed step definitions.
    // An edge is used only when discovered on the actual page. Nested panels,
    // tabs, hub entries and new reference links extend the work list at runtime.
    static List<Visit> WalkStops()=>Steps.Where(p=>p.Value.Click&&p.Value.Routes.Split(' ').Contains("home")&&
        (p.Value.Result.StartsWith("goto:",StringComparison.Ordinal)||p.Value.Result is "songs" or "artist" or "voice-clone"))
        .Select(p=>new Visit(p.Key,p.Value.Label,p.Value.Result.StartsWith("goto:",StringComparison.Ordinal)?p.Value.Result[5..]:"/webapp/"+p.Value.Result))
        .OrderBy(v=>CompactScreens.Contains(v.Destination.Split('/').Last())?1:0).ToList();
    static bool ScreenMatch(Uri uri,string path)=>SameOriginRoute(uri)&&uri.PathAndQuery.TrimEnd('/')==path.TrimEnd('/');
    // A passive scan proves only what is present on this exact home page.
    // Never infer the user's previous clicks from a URL stripped of its query.
    // Keep the proof on the live list only, not on serialized/copied rows.
    static readonly ConditionalWeakTable<List<Seen>,object> HomeScans=new();
    static void RegisterHome(Page page,List<Seen> rows){
        if(ScreenMatch(page.Url,HomePath)&&rows.Any(e=>e.Id is "toolsToggleBtn" or "createSongBtn")&&
            !HasModal(rows)&&!rows.Any(e=>e.Id=="promptHelpClose"))
            HomeScans.Add(rows,new object());
    }
    public static List<Seen> HomeObservations(List<Seen> rows){
        if(!HomeScans.TryGetValue(rows,out _)||HasModal(rows))return rows;
        var primary=Steps.Where(s=>s.Value.Routes.Split(' ').Contains("home")&&!UnderTools(s.Key)&&
            s.Value.Match.Scope==""&&s.Value.Match.Kind is "link" or "button" or "heading").Select(s=>s.Value.Match).ToArray();
        var counts=rows.CountBy(Identity).ToDictionary();
        return rows.Select(e=>e.Path.TrimEnd('/')=="/webapp"&&e.State==""&&e.Shown&&e.Enabled&&
            counts[Identity(e)]==1&&primary.Any(rule=>e.Kind==(rule.Kind switch{
                "link"=>"Ссылка","heading"=>"Раздел",_=>"Кнопка"})&&OnScreen(e,rule))
            ?e with{Trail=""}:e).ToList();
    }
    static Page MustStay(Binding b,string path){
        var page=Current(b);
        if(page==null||!FocusOk(b.H)||path!=""&&!ScreenMatch(page.Url,path))
            throw new IOException("Окно или адрес изменились. Вернись на главную в том же окне Chrome.");
        return page;
    }
    // A confirmed new page needs time to mount its controls. Poll until two
    // consecutive scans agree, with an upper limit for animated pages.
    static async Task<List<Seen>> StableControls(Binding b,string path,CancellationToken token,Func<List<Seen>,bool> ready=null){
        List<Seen> last=null;
        for(int i=0;i<12;i++){
            await Task.Delay(i==0?360:310,token).ConfigureAwait(false);
            try{
                var rows=await Inspect(()=>{
                    var page=MustStay(b,path);
                    if(Search(page.Document,By(E.IsPasswordProperty,true),token).Any(Visible))
                        throw new IOException("На странице требуется вход. Войди в аккаунт вручную.");
                    return Scan(page,token);
                },token).ConfigureAwait(false);
                if(rows.Count>0&&last!=null&&SameExposure(last,rows)&&(ready==null||ready(rows)))return rows;
                last=rows;
            }catch(ElementNotAvailableException){last=null;}
        }
        throw new IOException(ready==null?"Кнопки на экране продолжают меняться. Дождись загрузки и повтори изучение.":
            "Не удалось подтвердить нужную кнопку или состояние меню. Проверь вкладку и обнови карту.");
    }
    static bool OnScreen(Seen row,Rule r)=>row.Enabled&&(r.Id==""||row.Id==r.Id)
        &&(r.Names.Length==0||r.Names.Any(n=>AcceptedCaption(n,row.Label,r.Prefix)));
    static async Task<bool> Available(Binding b,string path,Rule rule,CancellationToken token,string song="")=>
        await Inspect(()=>OneTarget(MustStay(b,path),rule,song,token)!=null,token).ConfigureAwait(false);

    // Short menus and catalogue links outside the speech command list. Check
    // the same node, origin and physical point again immediately before input.
    static async Task VisitControl(Binding b,string path,Rule rule,string destination,CancellationToken token,string action=null){
        if(!await Busy.WaitAsync(0,token).ConfigureAwait(false))throw new IOException("Другое движение уже выполняется.");
        try{
            var anchor=MouseAnchor();
            var target=await Inspect(()=>{
                var page=MustStay(b,path);
                KeepMouse(anchor);
                GuardDialogs(Scan(page,token),choice:rule.Id=="scCancel");
                var t=Find(page,rule,"",b.Monitor,true,token);
                if(t==null||!AtPoint(t,false)||!t.Item.Current.IsEnabled)throw new IOException("Элемент закрыт или недоступен.");
                return t;
            },token).ConfigureAwait(false);
            KeepMouse(anchor);
            RehearsalSight.Before(anchor.X,anchor.Y);
            await MiniSkydive.AimFromAsync(anchor.X,anchor.Y,target.Pt.X,target.Pt.Y,token).ConfigureAwait(false);
            if(RehearsalSight.Active)await ShowLanding(target,true,token).ConfigureAwait(false);
            await Task.Delay(100,token).ConfigureAwait(false);
            await Inspect(()=>{
                var page=MustStay(b,path);
                GuardDialogs(Scan(page,token),choice:rule.Id=="scCancel");
                KeepMouse(target.Pt);
                var t=Find(page,rule,"",b.Monitor,false,token);
                if(t==null||!SamePage(page,target.Page)||!Same(t.Item,target.Item)||target.Name!=t.Name||
                    !t.Item.Current.IsEnabled||!AtPoint(t,true)||!ReadCurrent(page))throw new IOException("Элемент изменился. Останавливаю изучение.");
                Click(t,token,action);return true;
            },token).ConfigureAwait(false);
            if(destination==""){await Task.Delay(240,token).ConfigureAwait(false);return;}
            await WaitDestination(b,path,destination,token);
        }finally{Busy.Release();}
    }
    static readonly Rule PhotoGallery=new(["Готовые шаблоны Фотосессии, фильмы, сериалы и игры с вами","Готовые шаблоны"],Id:"tplBanner",Css:"tplb");
    static readonly Rule VideoHub=new(["Создать видео Клипы, оживление и поющее фото","Создать видеоКлипы, оживление и поющее фото","Создать видео"],Css:"act");
    static Rule CompactBack(string route)=>new(["Назад"],"compactBack","backBtn","iconbtn");
    static async Task ReturnFromCompact(Binding b,string path,CancellationToken token){
        var name=path.Split('/').Last();
        if(!CompactScreens.Contains(name))throw new IOException("Неизвестный раздел.");
        // Only after a verified transition from home by this instance.
        if(name=="neuroavatar"||name=="subtitles"&&compactViaHub){
            await VisitControl(b,path,CompactBack(name),"/webapp/video-hub",token);
            await RunOne("@ГЛАВНАЯ","",b,token);
        }else await VisitControl(b,path,CompactBack(name),HomePath,token,"@ГЛАВНАЯ");
    }

    public static Task<WalkSummary> ExploreAsync(Binding b,string song,Action<Discovery> update,CancellationToken token,bool studio=false)=>
        Explore(b,song,WalkStops(),update,token,true,studio);

    sealed record WorkItem(string Trail,string Destination,string Title);
    readonly record struct WalkKey(string Kind,string Id,string Label,string State);
    static WalkKey Identity(Seen row)=>new(row.Kind,row.Id,row.Label,row.State);
    static HashSet<WalkKey> Baseline(List<Seen> rows)=>rows.Where(e=>e.Enabled).Select(Identity).ToHashSet();
    // A nested snapshot includes the ancestor page too. Never issue another
    // route for an unchanged control, or a route to the page behind a dialog.
    static List<Seen> MapExposure(List<Seen> rows,string trail,string context,HashSet<WalkKey> parent,
        CancellationToken token,out Dictionary<WalkKey,int> counts){
        counts=new(rows.Count);
        foreach(var e in rows){
            token.ThrowIfCancellationRequested();
            var key=Identity(e);
            counts[key]=counts.GetValueOrDefault(key)+1;
        }
        var mapped=new List<Seen>();
        bool modal=HasModal(rows);
        foreach(var e in rows){
            token.ThrowIfCancellationRequested();
            var key=Identity(e);
            if(parent?.Contains(key)==true||modal&&e.State=="")continue;
            bool unique=counts[key]==1&&!e.Label.EndsWith('…')&&e.Enabled;
            mapped.Add(e with{State=e.State!=""?e.State:context,Trail=unique?trail:null});
        }
        return mapped;
    }
    static async Task<WalkSummary> Explore(Binding b,string song,List<Visit> stops,Action<Discovery> update,CancellationToken token,bool full=false,bool studio=false){
        int pos=0,opened=0,expected=1;
        var missed=new List<string>();
        string title="Главная";
        var pending=new Dictionary<string,WorkItem>();
        var completed=new HashSet<string>(StringComparer.Ordinal){HomePath.TrimEnd('/')};
        var states=new HashSet<(string,string)>();
        var seenStops=new HashSet<string>();
        void Progress(string status,List<Seen> controls=null){
            token.ThrowIfCancellationRequested();
            update(new Discovery(Math.Max(1,pos),Math.Max(1,expected),title,status,controls));
            token.ThrowIfCancellationRequested();
        }
        void Skip(string label){
            title=label;missed.Add(label);pos++;expected++;
            Progress("Пропущено");
        }
        void Schedule(string trail,string destination,string name){
            string key=destination.TrimEnd('/');
            if(completed.Contains(key)||!ValidTrail(trail))return;
            if(pending.TryGetValue(key,out var previous)){
                if(Parts(previous.Trail).Length<=Parts(trail).Length)return;
            }else expected++;
            pending[key]=new(trail,destination,name);
        }
        void DiscoverLinks(string path,List<Seen> rows,string trail){
            if(HasModal(rows)||EditorUrl(new Uri("https://easysong.ru"+path))||trail.Contains("@СТУДИЯ_ВОКАЛ"))return;
            foreach(var row in rows){
                if(Capability(row) is {Group:"link"} link)
                    Schedule(Push(trail,link.Key),link.Destination,row.Label);
            }
            if(!full)return;
            foreach(var jump in ExtraJumps(path)){
                if(!rows.Any(r=>OnScreen(r,jump.Control)))continue;
                Schedule(Push(trail,jump.Edge),jump.Destination,EdgeTitle(jump.Edge));
            }
            // A top-level button may be revealed by a nested menu. Save that
            // real path, even if a given build doesn't show its usual shortcut.
            if(path.TrimEnd('/')=="/webapp"){
                foreach(var s in stops.Where(s=>!seenStops.Contains(s.Tag)&&rows.Any(e=>OnScreen(e,Steps[s.Tag].Match)&&((Steps[s.Tag].Match.Kind=="link")==(e.Kind=="Ссылка"))))){
                    seenStops.Add(s.Tag);
                    Schedule(Push(trail,s.Tag),s.Destination,s.Title);
                }
            }
        }
        async Task Examine(string path,string trail,List<Seen> rows,string caption,bool extra,string context="",HashSet<WalkKey> parent=null,int depth=0){
            token.ThrowIfCancellationRequested();
            GuardDialogs(rows,trail.EndsWith("@ТРЕК",StringComparison.Ordinal),trail.EndsWith("@ПОДЕЛИТЬСЯ",StringComparison.Ordinal),
                trail.EndsWith("@СТУДИЯ_ВОКАЛ",StringComparison.Ordinal));
            // Use the actual route, not a possibly truncated display caption.
            // Keep only short keys instead of retaining one entire snapshot per state.
            if(!states.Add((path,trail))){if(!extra)expected--;return;}
            title=caption;pos++;if(extra)expected++;
            if(rows.Count==0){missed.Add(caption);Progress("Нет доступных элементов");return;}
            opened++;
            var mapped=MapExposure(rows,trail,context,parent,token,out var counts);
            Progress("Найдено элементов — "+rows.Count,mapped);
            if(depth>=24||Parts(trail).Length>=30){missed.Add(caption+" · очень глубокая вложенность");return;}
            DiscoverLinks(path,rows,trail);
            if(HasModal(rows)||EditorUrl(new Uri("https://easysong.ru"+path))||trail.Contains("@СТУДИЯ_ВОКАЛ"))return;
            var baseline=Baseline(rows);
            var controls=rows.Where(r=>parent?.Contains(Identity(r))!=true&&Capability(r) is {Open:false,Destination:""}&&
                counts[Identity(r)]==1).ToArray();
            string fingerprint=controls.Length==0?"":Signature(rows);
            foreach(var candidate in controls){
                token.ThrowIfCancellationRequested();
                var action=Capability(candidate);
                if(Parts(trail).Contains(action.Key)||FindPanel(rows,action.Key)==null)continue;
                var tab=action.Group.StartsWith("tab:",StringComparison.Ordinal);
                string restore=action.Key;
                if(tab){
                    var selected=rows.Where(e=>Capability(e) is {Open:true} q&&q.Group==action.Group).ToArray();
                    if(selected.Length!=1)continue;
                    restore=Capability(selected[0]).Key;
                }
                string nextTrail=Push(trail,action.Key);
                if(!ValidTrail(nextTrail))continue;
                title=caption+" → "+candidate.Label;
                Progress("Открываю вложенное меню");
                if(!await ClickPanel(b,path,action.Key,action.Group,false,token,tab?restore:null)){
                    Skip(caption+" → "+candidate.Label);continue;
                }
                // Wait for the requested panel, not just any stable re-render.
                // Only observations are retried. Sending input twice could
                // close a late menu or activate a different option.
                var next=await StableControls(b,path,token,snapshot=>
                    Signature(snapshot)!=fingerprint&&OpenPanel(snapshot,action.Key));
                string label=context==""?candidate.Label:context+" · "+candidate.Label;
                if(label.Length>96)label=candidate.Label;
                await Examine(path,nextTrail,next,candidate.Label,true,label,baseline,depth+1);
                // Restore only a menu we opened, on the very same screen.
                var check=await Inspect(()=>Scan(MustStay(b,path),token),token);
                GuardDialogs(check);
                if(Signature(check)==fingerprint)continue;
                var active=Capability(FindPanel(check,action.Key,true));
                if(tab&&Capability(FindPanel(check,restore))?.Open==true)continue;
                if(tab&&active?.Open!=true)throw new IOException("Активная вкладка сменилась во время обхода.");
                if(!tab&&active is {CanReadState:true,Open:false})continue;
                if(!await ClickPanel(b,path,restore,action.Group,true,token,tab?action.Key:null))
                    throw new IOException("Не удалось вернуться из меню «"+candidate.Label+"». Проверь вкладку.");
                await StableControls(b,path,token,snapshot=>tab?OpenPanel(snapshot,restore):
                    Capability(FindPanel(snapshot,restore,true)) is {Open:false} closed&&
                        (closed.CanReadState||Signature(snapshot)==fingerprint));
            }
            if(full&&path=="/webapp/video"&&rows.Any(r=>OnScreen(r,HelpOpen))&&parent==null){
                await VisitControl(b,path,HelpOpen,"",token);
                var help=await StableControls(b,path,token,snapshot=>snapshot.Any(r=>OnScreen(r,HelpClose)));
                await Examine(path,Push(trail,"+help"),help,"Подсказка по описанию",true,"Подсказка по описанию",baseline,depth+1);
                await VisitControl(b,path,HelpClose,"",token);
            }
        }
        async Task ExploreTrack(string path,string trail,List<Seen> songs){
            if(!SafeTitle(song))return;
            if(!await Inspect(()=>TrackItem(MustStay(b,path),song,"track",token)!=null,token)){
                Skip("Не нашёл песню для редакторов");return;
            }
            var background=Baseline(songs);
            if(studio){
                const string open="@СТУДИЯ_ВОКАЛ";
                if(await Available(b,path,Steps[open].Match,token,song)){
                    await RunOne(open,song,b,token);
                    await Examine(path,Push(trail,open),await StableControls(b,path,token),"Студия звука",true,"Студия звука",background);
                    await RunOne("@ЗАКРЫТЬ_СТУДИЮ",song,b,token);
                }else Skip("Студия звука");
            }
            var menu=Push(trail,"@ТРЕК");
            var picker=Push(menu,"@ПОДЕЛИТЬСЯ");
            foreach(string format in new[]{"@ПОДАРОК","@СТОРИС","@СТРАНИЦА_ПЕСНИ"}){
                title=Steps[format].Label;Progress("Проверяю оформление");
                await RunOne("@ТРЕК",song,b,token);
                var actions=await StableControls(b,path,token);
                await Examine(path,menu,actions,"Действия с треком",true,TrackCaption,background);
                if(!await Available(b,path,Steps["@ПОДЕЛИТЬСЯ"].Match,token,song)){
                    await RunOne("@ЗАКРЫТЬ_МЕНЮ",song,b,token);Skip("Меню оформления");break;
                }
                await RunOne("@ПОДЕЛИТЬСЯ",song,b,token);
                var choices=await StableControls(b,path,token);
                await Examine(path,picker,choices,"Как поделиться песней",true,"Как поделиться песней",background);
                if(!choices.Any(x=>x.Enabled&&x.Id==Steps[format].Match.Id)){
                    await VisitControl(b,path,new(["Отмена"],Id:"scCancel"),"",token);
                    Skip(Steps[format].Label);continue;
                }
                await RunOne(format,song,b,token);
                string editor=await Inspect(()=>MustStay(b,"").Url.PathAndQuery,token);
                string openedEditor=Push(picker,format);
                await Examine(editor,openedEditor,await StableControls(b,editor,token),Steps[format].Label,true,Steps[format].Label);
                foreach(var (tab,step) in Steps.Where(e=>e.Value.Result=="tab"&&e.Value.Routes.Split(' ').Contains(Steps[format].Result))){
                    if(!await Available(b,editor,step.Match,token))continue;
                    await RunOne(tab,song,b,token);
                    await Examine(editor,Push(openedEditor,tab),await StableControls(b,editor,token),step.Label,true,Steps[format].Label+" · "+step.Label);
                }
                await RunOne("@ПЕСНИ",song,b,token);
                await StableControls(b,path,token);
            }
        }

        Progress("Изучаю главное меню");
        var initial=await StableControls(b,HomePath,token,snapshot=>snapshot.Any(e=>e.Id is "toolsToggleBtn" or "createSongBtn"));
        bool tools=initial.Any(e=>e.Id=="toolsToggleBtn"&&e.Enabled);
        // The grid may already be open when the walk begins. A fresh Chrome
        // session still needs the reveal step, even for visible shortcuts.
        var toolRules=Steps.Where(p=>UnderTools(p.Key)).Select(p=>p.Value.Match).ToArray();
        var home=tools?initial.Where(e=>!toolRules.Any(r=>OnScreen(e,r))).ToList():initial;
        // Ask the live UI first. A known link absent from a user's account
        // is a missing edge, not permission to navigate by a fabricated URL.
        void Seed(List<Seen> rows,bool tools){
            foreach(var stop in stops){
                if(seenStops.Contains(stop.Tag)||UnderTools(stop.Tag)!=tools)continue;
                var rule=Steps[stop.Tag].Match;
                if(!rows.Any(e=>OnScreen(e,rule)&&((rule.Kind=="link")==(e.Kind=="Ссылка"))))continue;
                seenStops.Add(stop.Tag);
                Schedule(tools?"@ВСЕ_ФУНКЦИИ>"+stop.Tag:stop.Tag,stop.Destination,stop.Title);
            }
        }
        Seed(home,false);
        await Examine(HomePath,"",home,"Главная",false);
        if(tools){
            await RunOne("@ВСЕ_ФУНКЦИИ","",b,token);
            var expanded=await StableControls(b,HomePath,token);
            Seed(expanded,true);
            await Examine(HomePath,"@ВСЕ_ФУНКЦИИ",expanded,"Все функции",true,"Все функции",Baseline(home));
        }
        foreach(var stop in stops.Where(s=>!seenStops.Contains(s.Tag)&&!pending.ContainsKey(s.Destination.TrimEnd('/'))))
            Skip(stop.Title);
        while(pending.Count>0){
            token.ThrowIfCancellationRequested();
            var (key,job)=pending.MinBy(e=>(full&&e.Value.Trail is ("@СОЗДАТЬ_ПЕСНЮ" or "@СОЗДАТЬ_КАВЕР")?100:0)+Parts(e.Value.Trail).Length);
            pending.Remove(key);
            if(!completed.Add(key)){expected--;continue;}
            title=job.Title;
            Progress("Открываю раздел");
            await Inspect(()=>MustStay(b,HomePath),token);
            bool entered=false;
            try{
                string path=await Follow(b,job.Trail,song,token);
                entered=true;
                await Inspect(()=>MustStay(b,job.Destination),token);
                var rows=await StableControls(b,path,token);
                string preset=path.Contains('?')?job.Title:"";
                await Examine(path,job.Trail,rows,job.Title,false,preset);
                if(job.Destination=="/webapp/songs")await ExploreTrack(path,job.Trail,rows);
                title=job.Title;Progress("Возвращаюсь на главную");
                await Inspect(()=>MustStay(b,path),token);
                await BackHome(b,path,token);
            }catch(IOException e)when(!entered&&!token.IsCancellationRequested&&e.Message.StartsWith("Не вижу «",StringComparison.Ordinal)){
                // We can skip a vanished navigation option only when Chrome
                // stayed at home. Never try to recover an unverified transition.
                if(!await Inspect(()=>Current(b) is {} here&&FocusOk(b.H)&&ScreenMatch(here.Url,HomePath),token))throw;
                GuardDialogs(await ScanBoundAsync(b,token));
                missed.Add(job.Title+" · "+e.Message);pos++;Progress("Вход изменился");
            }
        }
        Progress("Изучение завершено");
        return new WalkSummary(opened,expected,missed);
    }
    static void CheckWalk(Action<bool,string> check){
        var song=new Seen(HomePath,"","Ссылка","Песни","",true,true);
        var tool=song with{Kind="Кнопка",Label="Все функции",Id="toolsToggleBtn"};
        var grid=song with{Kind="Кнопка",Label="Убрать вокал"};
        List<Seen> home=[song,tool,grid,song with{Label="Медиа",Shown=false},tool with{Label="Сохранить"}];
        RegisterHome(new Page(default,0,null,new Uri("https://easysong.ru/webapp/?contest=1")),home);
        check(HomeObservations(home).All(r=>r.Trail==null),"a passive home scan must never infer the URL query");
        RegisterHome(new Page(default,0,null,new Uri("https://easysong.ru/webapp/")),home);
        check(HomeObservations(home).Select(r=>r.Trail).SequenceEqual(["","",null,null,null])&&
            home.All(r=>r.Trail==null)&&HomeObservations([..home]).All(r=>r.Trail==null),
            "manual home observations only grant a zero-step path to visible primary controls");
        List<Seen> duplicates=[tool,song,song];
        RegisterHome(new Page(default,0,null,new Uri("https://easysong.ru/webapp")),duplicates);
        check(HomeObservations(duplicates).Count(r=>r.Trail!=null)==1,
            "duplicates are not resolved by display order");
        var stops=WalkStops();
        check(stops.Count>30&&stops.All(v=>StudyTag(v.Tag)&&Allowed("https://easysong.ru"+v.Destination,out _))&&
            !stops.Any(x=>x.Destination.Contains("song_id")||x.Destination.Contains("payment")),
            "walk seeds only known navigation without account parameters");
        check(ExtraJumps("/webapp/songs").All(j=>j.Edge=="+instrument")&&
            ExtraJumps("/webapp/video-hub").All(j=>ValidEdge(j.Edge))&&
            !StudyRoute(new Uri("https://easysong.ru/webapp/create?mode=instrumental&pay=1"))&&
            !StudyRoute(new Uri("https://easysong.ru/webapp/releases?id=5"))&&
            !StudyRoute(new Uri("https://easysong.ru/webapp/help#pay")),"restricted hub and nested page routes");
    }
}
