using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows;
using E=System.Windows.Automation.AutomationElement;

namespace Studio;
static partial class ChromeDemo {
    // The observation is scoped to a single asynchronous operation. UIA calls
    // run on worker threads. Never retain a page or a handle in a report.
    sealed class Observation(string tag, RehearsalObservation data) {
        public readonly string Tag=tag;
        public readonly RehearsalObservation Data=data;
        public Target Last;
    }
    static readonly AsyncLocal<Observation> observing=new();
    static string Section(Page p){
        if(p==null)return "";
        // Only reviewed paths; omit search, track id, fragment and custom URLs.
        if(!Allowed(p.Url.OriginalString,out var uri))return "другой экран";
        return EditorUrl(uri)?ScanEditor(p):Topic(uri.AbsolutePath)?"Справка":uri.AbsolutePath;
    }
    internal static async Task<string> RehearsalPageAsync(Binding b,CancellationToken token){
        if(b==null)return "";
        try{return await Inspect(()=>Section(Current(b,true)),token).ConfigureAwait(false);}
        catch(Exception e)when(Unavailable(e)){return "";}
    }
    static void TraceFound(string tag,Target t){
        if(t==null||observing.Value is not {} trace||trace.Tag!=tag||!Steps.TryGetValue(tag,out var s))return;
        trace.Last=t;
        var data=trace.Data;
        if(data.Before=="")data.Before=Section(t.Page);
        // Store only fixed public captions or a reviewed role. In particular
        // the accessible name of a thumbnail often contains private lyrics.
        var name=CleanLabel(t.Name);
        data.Found=s.Match.Names.Contains(name)&&name.Length>0?name:s.Match.Kind switch{
            "track"=>"Действия",
            "sound"=>"Улучшить звучание",
            _=>s.Label
        };
        if(s.Match.Id!="")data.Found+=" (#"+s.Match.Id+")";
        data.Evidence="Элемент найден";
    }
    static void TraceAlready(string tag){
        if(observing.Value is not {} trace||trace.Tag!=tag)return;
        trace.Data.Already=true;
        trace.Data.Evidence="Состояние подтверждено до нажатия";
    }
    static void TraceClick(string action){
        // Only a click on the requested target consumes its retry. A navigation
        // prerequisite (e.g. opening Design before Neon) is checked separately.
        if(observing.Value is {} trace&&trace.Tag==action)trace.Data.Clicked=true;
    }
    static void CheckTrace(Action<bool,string> check){
        var prior=observing.Value;
        try{
            var data=new RehearsalObservation();
            observing.Value=new Observation("@НЕОН",data);
            TraceClick("@ДИЗАЙН");
            check(!data.Clicked,"implicit tab does not consume layout retry");
            TraceClick("@НЕОН");
            check(data.Clicked,"direct action consumes retry");
        }finally{observing.Value=prior;}
    }
    static async Task ConfirmHome(Binding b,Step step,CancellationToken token){
        for(int i=0;i<20;i++){
            try{
                var home=await Inspect(()=>{
                    var p=MustStay(b,HomePath);
                    return AlreadyDone(p,step,"",token)?p:null;
                },token).ConfigureAwait(false);
                if(home!=null){
                    ForgetMenu();
                    RememberStudio(home,step,"");
                    TraceSuccess("@ГЛАВНАЯ",home);
                    RehearsalSight.Confirmed("@ГЛАВНАЯ","");
                    return;
                }
            }catch(Exception ex)when(Transient(ex)){}
            await Task.Delay(150,token).ConfigureAwait(false);
        }
        throw new IOException("Нажатие выполнено. Не удалось подтвердить загрузку главной страницы.");
    }
    static void TraceRetry(){
        if(observing.Value is {} trace)trace.Data.Attempts++;
    }
    static void TraceSuccess(string tag,Page page){
        if(observing.Value is not {} trace||trace.Tag!=tag||!Steps.TryGetValue(tag,out var s))return;
        var data=trace.Data;
        data.After=Section(page);
        if(data.Already)return;
        data.Evidence=!s.Click?"Указатель над целью, подтверждено попадание":s.Result switch{
            "editor" when tag=="@К_ОФОРМЛЕНИЮ"=>"Просмотр закрыт, управление оформлением доступно",
            "editor" when tag=="@ПОДОБРАТЬ_ПО_ФОТО"=>"Проверен результат подбора палитры",
            "editor"=>"Подтверждён выбранный вариант «"+s.Label+"»",
            "tab"=>"Подтверждена вкладка «"+s.Label+"»",
            "studio"=>tag=="@СТУДИЯ_МУЗЫКА"?"Студия инструментала, без вокальной настройки":"Студия песни с вокальной настройкой",
            "studioClosed" or "closed" or "dismiss"=>"Окно исчезло",
            "track" or "formats" or "rules" or "contest" or "tools"=>"Проверены элементы открытой панели",
            _=>"Проверен переход в раздел"
        };
    }
    static void GuardInput(Page page){
        PresenterControl.Check();
        if(page==null||!FocusOk(page.H))throw new IOException("Проверь активное окно Chrome.");
        if(GetForegroundWindow()!=page.H)return;
        var focus=E.FocusedElement;
        if(focus==null)throw new IOException("Не удалось проверить фокус Chrome.");
        var ct=focus.Current.ControlType;
        if(ct==ControlType.Edit||ct==ControlType.ComboBox||focus.Current.IsPassword||
           ct==ControlType.Custom&&focus.TryGetCurrentPattern(ValuePattern.Pattern,out var val)&&
           !((ValuePattern)val).Current.IsReadOnly)
            throw new IOException("Заверши ввод и нажми за пределами поля.");
    }
    // An interrupted saved route must start on a confirmed home page.
    // This probe never calls Follow, clicks, scrolls or takes the user home.
    static string RouteStart(Page page,List<Seen> rows,Seen item,string track,CancellationToken token){
        const string missing="Не вижу начало пути. Проверь доступность раздела на главной и обнови карту.";
        if(item==null||!item.Enabled||!ValidTrail(item.Trail))return missing;
        if(!ScreenMatch(page.Url,HomePath)||HasModal(rows))
            return "Закрой окна и вернись на главную Сонграйтера, затем повтори реплику маршрута.";
        var parts=Parts(item.Trail);
        if(parts.Any(k=>k is "@ТРЕК" or "@СТУДИЯ_ВОКАЛ")&&!SafeTitle(track))return "Для этого пути укажи точное название песни.";
        string first=parts.FirstOrDefault();
        if(first==null)return ReplayTarget(rows,item)!=null?"ready":missing;
        Rule rule;
        if(StudyTag(first)){
            var step=Steps[first];
            if(!step.Routes.Split(' ').Contains("home"))return missing;
            rule=step.Match;
        }else if(first.StartsWith('+')||first.StartsWith("V|",StringComparison.Ordinal)){
            rule=ExtraJumps(HomePath).FirstOrDefault(item=>item.Edge==first)?.Control;
            if(rule==null)return missing;
        }else return FindPanel(rows,first) is {Enabled:true}?"ready":missing;
        var control=OneTarget(page,rule,track,token);
        return control!=null&&control.Current.IsEnabled?"ready":missing;
    }
    // Read-only reconciliation. Never navigate to home or implicitly dismiss
    // a dialog after the presenter took over. Require two stable observations.
    public static async Task<string> ResumeCheckAsync(string tag,string track,Binding b,bool clicked,CancellationToken token){
        if(b==null)return "Проверь окно Chrome.";
        const string hold="Требуется действие ведущего. Проверь экран и текущую реплику.";
        var route=TextTools.RouteTag(tag)?await Task.Run(()=>ResolveTrail(tag),token).ConfigureAwait(false):null;
        static bool RoleMatches(string scope,Step step)=>scope==StepScope(step);
        string prior="",priorScope="";
        Page previous=null;
        string issue=hold;
        for(int i=0;i<7;i++){
            token.ThrowIfCancellationRequested();
            if(i>0)await Task.Delay(i<4?90:170,token).ConfigureAwait(false);
            if(!PresenterControl.Ready)return PresenterControl.PauseHint;
            try{
                var result=await Inspect(()=>{
                    var p=MustStay(b,"");
                    GuardInput(p);
                    var rows=CheckScreen(p,token);
                    var scope=VoiceScope(rows);
                    if(!Steps.TryGetValue(tag,out var s)){
                        if(route!=null){
                            var status=clicked?hold:RouteStart(p,rows,route,track,token);
                            return (p,scope,status);
                        }
                        if(TextTools.HoverTag(tag)&&scope==""){
                            var parts=tag["@ПОКАЗАТЬ ".Length..].Split('|',StringSplitOptions.TrimEntries);
                            if(parts.Length==2&&parts[0].TrimEnd('/')==p.Url.AbsolutePath.TrimEnd('/')&&
                               rows.Count(x=>x.Label==parts[1]&&x.Enabled)==1)return (p,scope,"ready");
                        }
                        return (p,scope,hold);
                    }
                    var targetScope=s.Result switch {
                        "contest" or "rules"=>"Фотоконкурс","track"=>TrackCaption,"studio"=>"studio",
                        "formats"=>"Как поделиться песней",_=>""
                    };
                    if(s.Click&&scope==targetScope&&AlreadyDone(p,s,track,token))return (p,scope,"done");
                    if(clicked)return (p,scope,"Нажатие уже отправлено. Результат не подтверждён.");
                    if(!RoleMatches(scope,s))return (p,scope,hold);
                    if(tag=="@ГЛАВНАЯ"&&SamePage(p,compactSource)&&CompactScreens.Contains(Route(p.Url))){
                        var back=OneTarget(p,CompactBack(Route(p.Url)),"",token);
                        return (p,scope,back!=null&&back.Current.IsEnabled?"ready":hold);
                    }
                    // Do not take over a manually opened menu that has no
                    // reliable track identity. The browser may hide its owner.
                    if((scope is "Как поделиться песней" or TrackCaption)&&!MatchesTrack(p,track,token,scope=="Как поделиться песней"))
                        return (p,scope,"Проверь выбранный трек. Не удалось подтвердить владельца меню.");
                    var step=Adapt(s,p);
                    CheckStep(step,p,track,token);
                    var el=OneTarget(p,step.Match,track,token);
                    if(el==null||!el.Current.IsEnabled||!ReadCurrent(p))return (p,scope,hold);
                    var pos=Position(p,el,b.Monitor);
                    bool safe=pos!=null?AtPoint(pos,false):el.Current.IsOffscreen&&el.TryGetCurrentPattern(ScrollItemPattern.Pattern,out _);
                    return (p,scope,safe?"ready":hold);
                },token).ConfigureAwait(false);
                var (page,state,decision)=result;
                if(decision is "ready" or "done"){
                    if(prior==decision&&state==priorScope&&await Inspect(()=>SamePage(previous,page)&&ReadCurrent(page),token).ConfigureAwait(false)){
                        if(!PresenterControl.Ready)return PresenterControl.PauseHint;
                        if(decision=="done"&&Steps.TryGetValue(tag,out var observed)&&observed.Result=="studio")
                            RememberStudio(page,observed,track);
                        return decision;
                    }
                }else issue=decision;
                previous=page;priorScope=state;prior=decision;
            }catch(Exception ex)when(Unavailable(ex)){
                prior="";previous=null;
                if(ex is IOException)issue=ex.Message;
            }
        }
        return issue;
    }

    public static Task<string> RunStationAsync(string tag,string track,Binding b,CancellationToken token,RehearsalObservation obs)=>
        ObservedAsync(tag,track,b,token,obs,true);
    public static Task<string> RunAsync(string action,string track,Binding b,CancellationToken token,RehearsalObservation obs)=>
        ObservedAsync(action,track,b,token,obs,false);
    static async Task<string> ObservedAsync(string tag,string track,Binding b,CancellationToken token,RehearsalObservation obs,bool rehearsal){
        var previous=observing.Value;
        var trace=new Observation(tag,obs);
        observing.Value=trace;
        var generation=PresenterControl.Revision;
        bool ok=false;
        try{
            var first=await Inspect(()=>{
                var p=Current(b,true);
                GuardInput(p);
                obs.Before=Section(p);
                return p;
            },token).ConfigureAwait(false);
            var answer=rehearsal?await RunStationAsync(tag,track,b,token).ConfigureAwait(false)
                :await RunBound(tag,track,b,token,first).ConfigureAwait(false);
            if(answer==null)return null;
            ok=true;
            if(obs.Evidence==""&&(TextTools.HoverTag(tag)||TextTools.RouteTag(tag)))
                obs.Evidence="Подтверждено наведение на цель из карты";
            return answer;
        }finally{
            observing.Value=previous;
            obs.Intervened|=generation!=PresenterControl.Revision;
            if(!token.IsCancellationRequested&&(obs.After==""||!ok)){
                try{
                    await Inspect(()=>{
                        var p=Current(b,true);
                        obs.After=Section(p);
                        if(!ok&&obs.Capture&&!obs.Intervened&&p!=null&&FocusOk(b.H))
                            obs.Screenshot=SafeCrop(p,trace,b);
                        return true;
                    },token).ConfigureAwait(false);
                }catch(Exception e)when(e is not OutOfMemoryException){/* Diagnostics must never fire another action. */}
            }
            if(obs.After==""&&obs.Already)obs.After=obs.Before;
        }
    }

    [DllImport("user32.dll")] static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd,nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc,int w,int h);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool BitBlt(nint dest,int x,int y,int w,int h,nint src,int sx,int sy,uint op);

    // Narrow opt-in diagnostics: copy only an inset of a verified public
    // control, never the window. Exclude text fields, artwork, track titles,
    // links with balances/counters, browser chrome and unknown overlays.
    static byte[] SafeCrop(Page p,Observation trace,Binding b){
        if(!Steps.TryGetValue(trace.Tag,out var step)||!ReadCurrent(p)||!FocusOk(b.H))return null;
        if(trace.Last!=null&&!SamePage(trace.Last.Page,p))return null;
        var rule=step.Match;
        if(rule.Kind is not ("button" or "option" or "link")||rule.Css=="thumb"||rule.Prefix||rule.Names.Length!=1)
            return null;
        var token=CancellationToken.None;
        var target=Find(p,rule,"",b.Monitor,false,token);
        if(target==null||target.Name!=rule.Names[0]||!AtPoint(target,false)||!target.Item.Current.IsEnabled)return null;
        var rect=target.Item.Current.BoundingRectangle;
        int w=Math.Min(208,(int)rect.Width-8), h=Math.Min(38,(int)rect.Height-8);
        if(w<16||h<10)return null;
        int x=target.Pt.X-w/2,y=target.Pt.Y-h/2;
        bool Safe(){
            if(!ReadCurrent(p)||!FocusOk(b.H)||!PresenterControl.Ready||target.Item.Current.BoundingRectangle!=rect||target.Item.Current.Name!=target.Name)return false;
            foreach(var point in new[]{new XY(x,y),new XY(x+w-1,y),new XY(x,y+h-1),new XY(x+w-1,y+h-1),target.Pt}){
                if(!AtPoint(target with{Pt=point},false))return false;
            }
            return true;
        }
        if(!Safe())return null;
        nint src=GetDC(0),dc=0,bitmap=0,old=0;
        if(src==0)return null;
        try{
            dc=CreateCompatibleDC(src);
            bitmap=CreateCompatibleBitmap(src,w,h);
            if(dc==0||bitmap==0)return null;
            old=SelectObject(dc,bitmap);
            if(old==0||old==-1||!BitBlt(dc,0,0,w,h,src,x,y,0x00CC0020))return null;
            SelectObject(dc,old);old=0;
            if(!Safe())return null;
            var image=Imaging.CreateBitmapSourceFromHBitmap(bitmap,nint.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var stream=new MemoryStream();
            png.Save(stream);
            return stream.ToArray();
        }finally{
            if(old!=0&&old!=-1)SelectObject(dc,old);
            if(bitmap!=0)DeleteObject(bitmap);
            if(dc!=0)DeleteDC(dc);
            if(ReleaseDC(0,src)==0)System.Diagnostics.Debug.WriteLine("Screen context release failed.");
        }
    }
}
