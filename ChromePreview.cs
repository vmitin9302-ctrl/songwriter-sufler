using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using E=System.Windows.Automation.AutomationElement;
namespace Studio;

static partial class ChromeDemo {
    // A single in-memory hint. Coordinates alone never authorize an action.
    sealed record Hint(Binding Window,string Tag,string Track,Target Target,long Created);
    static Hint predicted;
    static int prediction;
    static bool Transient(Exception ex)=>ex is ElementNotAvailableException or COMException;
    static bool Unavailable(Exception ex)=>Transient(ex)||ex is IOException or InvalidOperationException or UnauthorizedAccessException;

    public static Task<string> TrackStatusAsync(string track,string instrument,Binding window,CancellationToken token)=>Inspect(()=>{
        if(string.IsNullOrWhiteSpace(track)&&string.IsNullOrWhiteSpace(instrument))return "";
        var page=Current(window);
        if(page==null||!SongsPage(page.Url.AbsolutePath))return "Для проверки названий открой «Песни».";
        var states=new List<string>();
        void CheckTitle(string label,string song){
            if(string.IsNullOrWhiteSpace(song))return;
            try{
                var title=TrackItem(page,song,"title",token);
                states.Add(label+(title==null?" — нет точного совпадения в загруженном списке":" — название найдено"));
            }catch(InvalidOperationException){states.Add(label+" — неоднозначное название");}
        }
        CheckTitle("Песня",track);CheckTitle("Инструментал",instrument);
        return SamePage(page,Current(window))?string.Join(". ",states)+".":"Вкладка изменилась. Проверь названия заново.";
    },token);

    public static async Task PreviewAsync(string action,string track,Binding window,CancellationToken token){
        int ticket=Interlocked.Increment(ref prediction);
        Volatile.Write(ref predicted,null);
        if(string.IsNullOrEmpty(action)||!Steps.ContainsKey(action)||window==null||token.IsCancellationRequested)return;
        try{
            var hint=await Inspect(()=>{
                var p=Current(window);
                if(p==null||!FocusOk(window.H))return null;
                var path=Plan(p.Url,action);
                string next=path.FirstOrDefault()??action;
                if(next=="@ВСЕ_ФУНКЦИИ"&&ToolsExpanded(p))next=action;
                if(EditorUrl(p.Url)&&path.Length==1&&OneTarget(p,Steps[action].Match,track,token)!=null)next=action;
                var step=Adapt(Steps[next],p);
                CheckStep(step,p,track,token);
                var item=Find(p,step.Match,track,window.Monitor,false,token);
                if(item==null||!AtPoint(item,false)||!ReadCurrent(p))return null;
                return new Hint(window,next,track,item,Environment.TickCount64);
            },token).ConfigureAwait(false);
            if(ticket==Volatile.Read(ref prediction)&&!token.IsCancellationRequested)Volatile.Write(ref predicted,hint);
        }catch(Exception ex) when(Unavailable(ex)||ex is OperationCanceledException){}
    }

    static Target Prepared(Hint hint,Binding b,Page page,Rule rule,string track,CancellationToken token){
        // Use a hint only for ordinary navigation buttons/links. Fresh unique
        // resolution is still mandatory after moving and before any click.
        if(hint==null||hint.Window!=b||hint.Track!=track||Environment.TickCount64-hint.Created>45000||
           rule.Kind is not ("link" or "button")||rule.Scope!=""||EditorUrl(page.Url))return null;
        try{
            var saved=hint.Target;
            if(!SamePage(page,saved.Page)||!Eligible(page,saved.Item,rule,token))return null;
            var live=Position(page,saved.Item,b.Monitor);
            if(live==null||live.Name!=saved.Name||!AtPoint(live,false)||!ReadCurrent(page))return null;
            return live;
        }catch(Exception ex) when(Transient(ex)){return null;}
    }

    sealed record Passage(Binding Window,string Tag,Uri Source,Page Result,long Created);
    static Passage lastPassage;
    [System.Diagnostics.Conditional("BROWSER_CHECK")]
    static void RetakeTrace(string message){
#if BROWSER_CHECK
        if(testRoot!=null)File.AppendAllText("smoke.txt","RETAKE "+message+Environment.NewLine);
#endif
    }
    static string ReverseLink(Uri from,Uri to){
        if(!SameOriginRoute(from)||!SameOriginRoute(to)||from.Query!=""||to.Query!="")return "";
        var origin=from.AbsolutePath.TrimEnd('/');
        var now=to.AbsolutePath.TrimEnd('/');
        if(origin==now||now is not ("/webapp" or "/webapp/songs" or "/webapp/artist" or "/webapp/media" or "/webapp/charts"))return "";
        return origin switch{"/webapp"=>"@ГЛАВНАЯ","/webapp/songs"=>"@ПЕСНИ",_=>""};
    }
    static bool QuietForReturn(Page page,CancellationToken token){
        var controls=Scan(page,token);
        // Chrome exposes the songs search box even when it is empty. An
        // unfocused search without a clear button is not a draft. Do not
        // read field values, and refuse every other editable control.
        bool IdleSearch(E e)=>SongsPage(page.Url.AbsolutePath)&&e.Current.ControlType==ControlType.Edit&&
            !e.Current.IsPassword&&!e.Current.HasKeyboardFocus&&e.Current.AutomationId=="searchInput"&&
            Css(e,"search-input")&&!controls.Any(c=>c.Id=="searchClear"&&c.Shown);
        if(controls.Count==0||HasModal(controls)||Has(page,"Студийный звук")){
            RetakeTrace("blocked by modal or empty scan");return false;
        }
        var blocked=Search(page.Document,new OrCondition(By(E.IsPasswordProperty,true),By(E.ControlTypeProperty,ControlType.Edit),
                By(E.ControlTypeProperty,ControlType.Window),By(E.ControlTypeProperty,ControlType.Menu)),token)
                .FirstOrDefault(e=>Visible(e)&&!IdleSearch(e));
        if(blocked!=null)RetakeTrace("blocked by "+blocked.Current.ControlType.ProgrammaticName);
        return blocked==null;
    }
    static bool CanReadHere(Page page,Binding window,string action,string track,CancellationToken token){
        if(!Steps.TryGetValue(action,out var step)||page==null||!FocusOk(window.H))return false;
        if(step.Result=="songs"&&EditorUrl(page.Url))return false;
        if(step.Result is "home" or "songs" or "tools"&&IsExpected(page,step))return false;
        var resolved=Adapt(step,page);
        CheckStep(resolved,page,track,token);
        var item=OneTarget(page,resolved.Match,track,token);
        if(item==null||!ReadCurrent(page))return false;
        var target=Position(page,item,window.Monitor);
        return target!=null?AtPoint(target,false):
            item.Current.IsOffscreen&&item.TryGetCurrentPattern(ScrollItemPattern.Pattern,out _);
    }
    public static async Task<bool> ReadyForRetake(string action,string track,Binding window,CancellationToken token){
        if(window==null||string.IsNullOrEmpty(action)||!Steps.ContainsKey(action))return false;
        try{
            var anchor=MouseAnchor();
            var prior=Volatile.Read(ref lastPassage);
            var start=await Inspect(()=>MustStay(window,""),token).ConfigureAwait(false);
            RetakeTrace($"start={Route(start.Url)} tag={action} prior={prior?.Tag} same window={prior?.Window==window}");
            if(prior!=null&&prior.Window==window&&prior.Tag==action&&Environment.TickCount64-prior.Created<180000&&
               await Inspect(()=>SamePage(start,prior.Result),token).ConfigureAwait(false)){
                string back=ReverseLink(prior.Source,start.Url);
                RetakeTrace("reverse link "+back);
                if(back==""&&start.Url!=prior.Source)return false;
                if(back!=""){
                    // The link can still be mounting or be partially clipped.
                    // RunOne waits for the unique validated target, scrolls only
                    // that element, and repeats the draft guard before input.
                    // An extra one-shot hit test here can reject a valid link.
                    if(!await Inspect(()=>QuietForReturn(start,token),token).ConfigureAwait(false))return false;
                    KeepMouse(anchor);
                    using var pointer=MiniSkydive.Prepare();
                    await RunOne(back,"",window,token,false,start,retake:true,mouse:anchor).ConfigureAwait(false);
                    start=await Inspect(()=>MustStay(window,prior.Source.PathAndQuery),token).ConfigureAwait(false);
                    RetakeTrace("arrived at "+Route(start.Url));
                }
            }
            // A link can still be mounting after the URL changed. Never
            // replay the click. Re-read only the exact document we arrived at.
            for(int i=0;i<6;i++){
                if(i>0)await Task.Delay(130,token).ConfigureAwait(false);
                var ready=await Inspect(()=>{
                    if(!SamePage(start,Current(window))||!FocusOk(window.H))throw new IOException("Экран изменился.");
                    return CanReadHere(start,window,action,track,token);
                },token).ConfigureAwait(false);
                if(ready){RetakeTrace("ready=True");return true;}
            }
            RetakeTrace("ready=False");return false;
        }catch(Exception ex) when(Unavailable(ex)){RetakeTrace(ex.ToString());return false;}
    }
    static XY MouseAnchor(){
        if(!GetPhysicalCursorPos(out var here))throw new IOException("Не удалось проверить положение указателя.");
        return here;
    }
    static bool Near(XY a,XY b,int limit=1)=>Math.Abs((long)a.X-b.X)<=limit&&Math.Abs((long)a.Y-b.Y)<=limit;
    static bool HandsOff()=>!new[]{1,2,4,5,6,16,17,18,27,91,92,0x77}.Any(k=>GetAsyncKeyState(k)<0);
    static void KeepMouse(XY expected){
        if(!HandsOff()||!Near(expected,MouseAnchor()))throw new IOException("Управление у тебя. Отпусти мышь, чтобы продолжить.");
    }
    static async Task<Target> VerifyAndAct(Target target,XY initial,Step step,string track,Binding b,
        bool spoken,bool retake,CancellationToken token){
        var anchor=initial;
        var started=Environment.TickCount64;
        // Re-acquire only the very same node on the same document. No click
        // occurs inside a retry block, even if UI Automation times out.
        for(int move=0;move<2;move++){
            KeepMouse(anchor);
            RehearsalSight.Before(anchor.X,anchor.Y);
            await MiniSkydive.AimFromAsync(anchor.X,anchor.Y,target.Pt.X,target.Pt.Y,token).ConfigureAwait(false);
            if(RehearsalSight.Active){
                await ShowLanding(target,step.Click,token).ConfigureAwait(false);
                started=Environment.TickCount64;
            }
            anchor=target.Pt;
            await Task.Delay(spoken?55:95,token).ConfigureAwait(false);
            Target fresh=null;
            do{
                token.ThrowIfCancellationRequested();
                KeepMouse(anchor);
                try{
                    fresh=await Inspect(()=>{
                        var p=Current(b);
                        if(!SamePage(p,target.Page)||!FocusOk(b.H))throw new IOException("Страница или активное окно изменились.");
                        var resolved=Adapt(step,p);
                        CheckStep(resolved,p,track,token);
                        if(retake&&!QuietForReturn(p,token))throw new IOException("Закрой меню вручную.");
                        var now=Find(p,resolved.Match,track,b.Monitor,false,token);
                        if(now==null)return null;
                        if(!Same(now.Item,target.Item)||now.Name!=target.Name)throw new IOException("Кнопка заменилась. Проверь Chrome.");
                        return AtPoint(now,false)?now:null;
                    },token).ConfigureAwait(false);
                }catch(Exception e) when(Transient(e)){}
                if(fresh!=null||Environment.TickCount64-started>1300)break;
                await Task.Delay(100,token).ConfigureAwait(false);
            }while(true);
            if(fresh==null)break;
            if(!Near(fresh.Pt,anchor,0)){
                if(!Near(fresh.Pt,anchor,220)||move>0)break;
                target=fresh;
                continue;
            }
            await Inspect(()=>{
                KeepMouse(anchor);
                if(!FocusOk(b.H)||!Chrome(b.H,b.Monitor,b.Pid)||!ReadCurrent(fresh.Page)||!AtPoint(fresh,true))
                    throw new IOException("Цель сместилась или перекрыта. Проверь Chrome.");
                if(step.Click){
                    if(!CanClick(Adapt(step,fresh.Page).Match)||!fresh.Item.Current.IsEnabled||fresh.Item.Current.Name!=target.Name||
                       !Allowed(Value(fresh.Page.Document),out var uri)||uri!=fresh.Page.Url)
                        throw new IOException("Нажатие отменено, цель изменилась.");
                    KeepMouse(anchor);
                    Click(fresh,token);
                }
                return true;
            },token).ConfigureAwait(false);
            return fresh;
        }
        throw new IOException("Кнопка сместилась или перекрыта. Проверь Chrome.");
    }

    static bool Confirmed(Page page,Step step,Target clicked,CancellationToken token){
        if(!ReadCurrent(page))return false;
        if(step.Result is "tab" or "editor"){
            // Merely remaining inside the editor is not proof of a change.
            if(!SamePage(clicked.Page,page))return false;
            if(step.Label=="К оформлению")return !Has(page,"К оформлению")&&Has(page,"Избранное");
            if(step.Label=="Подобрать по фото"&&Has(page,"Палитра подобрана по фото"))return true;
            if(step.Label=="Открытие"&&Has(page,"К оформлению")&&Has(page,"Открытие подарка"))return true;
            var choice=OneTarget(page,step.Match,"",token);
            if(choice==null)return false;
            if(Css(choice,"selected")||Css(choice,"on")||Css(choice,"active"))return true;
            if(choice.TryGetCurrentPattern(TogglePattern.Pattern,out var toggle))
                return ((TogglePattern)toggle).Current.ToggleState==ToggleState.On;
            if(choice.TryGetCurrentPattern(SelectionItemPattern.Pattern,out var selected))
                return ((SelectionItemPattern)selected).Current.IsSelected;
            return false;
        }
        if(step.Result=="closed"&&(Has(page,"Новый год моей мечты")||Has(page,"Правила конкурса")||Has(page,"Что создать?")))return false;
        if(step.Result is "studio" or "studioClosed" or "contest" or "rules" or "closed" or "track" or "dismiss" or "formats" or "tools")
            return SamePage(clicked.Page,page);
        return true;
    }

    // Asking Chromium to hit-test empty space can cache the whole document
    // as a hit. Use a fresh read-only layout snapshot for parking only.
    static bool BlankAt(Page page,Binding b,XY p,CancellationToken token){
        if(MonitorFromPoint(p,0).ToInt64()!=b.Monitor||GetAncestor(WindowFromPoint(p),2)!=b.H||
           !page.Document.Current.BoundingRectangle.Contains(p.Point))return false;
        var request=ScanRequest();
        request.TreeFilter=Condition.TrueCondition;
        var root=page.Document.GetUpdatedCache(request);
        int count=0;
        bool Clear(E parent,int depth){
            token.ThrowIfCancellationRequested();
            if(depth>48||++count>4000)return false;
            var children=parent.CachedChildren;
            if(children==null)return true;
            foreach(E node in children){
                if(node.Cached.ControlType==ControlType.Window)return false;
                var rect=node.Cached.BoundingRectangle;
                if(!rect.IsEmpty&&!node.Cached.IsOffscreen){
                    rect.Inflate(14,14);
                    if(rect.Contains(p.Point))return false;
                }
                if(!Clear(node,depth+1))return false;
            }
            return true;
        }
        return Clear(root,0)&&count>2;
    }
    static async Task RestPointer(Binding b,Target clicked,Page page,Step step,CancellationToken token){
        if(RehearsalSight.Active)return;
        // Only after the final, verified navigation click. Stay on a local,
        // empty part of the page. Never park over controls, menus or popups.
        if(step.Result is not ("home" or "songs" or "artist" or "goto:/webapp/media" or "goto:/webapp/charts")||
            clicked.Page.Url==page.Url)return;
        try{
            var from=clicked.Pt;
            var to=await Inspect<XY?>(()=>{
                if(!FocusOk(b.H)||!SamePage(page,Current(b))||!HandsOff()||!Near(from,MouseAnchor()))return null;
                var box=page.Document.Current.BoundingRectangle;
                if(!box.Contains(from.Point)||GetAncestor(WindowFromPoint(from),2)!=b.H)return null;
                box.Inflate(-28,-28);
                int dir=from.X<box.Left+box.Width/2?-1:1;
                foreach(int dx in new[]{dir*90,-dir*90,dir*148,-dir*148}){
                    token.ThrowIfCancellationRequested();
                    var p=new XY(from.X+dx,from.Y+20);
                    if(!box.Contains(p.Point))continue;
                    if(!BlankAt(page,b,p,token))return null;
                    if(!HandsOff()||!Near(from,MouseAnchor())||!ReadCurrent(page)||!FocusOk(b.H))return null;
                    return p;
                }
                return null;
            },token).ConfigureAwait(false);
            if(to is {} pos&&Near(from,MouseAnchor())&&HandsOff())
                await MiniSkydive.AimFromAsync(from.X,from.Y,pos.X,pos.Y,token).ConfigureAwait(false);
        }catch(Exception e) when(Unavailable(e)||e is OperationCanceledException&&!token.IsCancellationRequested){
            // The click has already succeeded. A human moving the mouse takes
            // precedence. Never invite a second click because parking failed.
        }
        token.ThrowIfCancellationRequested();
    }
    static void CheckPreview(Action<bool,string> check){
        static Uri RouteOf(string path)=>new("https://easysong.ru/webapp/"+path);
        check(ReverseLink(RouteOf(""),RouteOf("songs"))=="@ГЛАВНАЯ"&&
              ReverseLink(RouteOf("songs"),RouteOf("artist"))=="@ПЕСНИ"&&
              ReverseLink(RouteOf("songs"),RouteOf("songs"))==""&&
              ReverseLink(RouteOf(""),RouteOf("create"))==""&&
              ReverseLink(RouteOf(""),RouteOf("share-editor?song_id=9&mode=gift"))==""&&
              ReverseLink(RouteOf(""),new Uri("https://example.org/webapp/songs"))=="",
              "retake reverse links exclude drafts, private actions and foreign pages");
        check(Near(new(-1920,99),new(-1919,100))&&!Near(new(-1920,99),new(-1918,100)),
              "mouse override on negative monitor");
    }
}
