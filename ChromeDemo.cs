using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace Studio;

static partial class ChromeDemo {
    static readonly SemaphoreSlim Busy=new(1,1);
    static bool SafeTitle(string s)=>!string.IsNullOrWhiteSpace(s)&&s==s.Trim()&&s.Length<=160
        &&s.Any(char.IsLetterOrDigit)&&!Regex.IsMatch(s,@"[\p{Cc}\p{Cf}]");
    static bool SongsPage(string path)=>path.TrimEnd('/')=="/webapp/songs";
    static string Route(Uri url)=>Topic(url.AbsolutePath)?"topic":url.AbsolutePath.TrimEnd('/') switch {
        "/webapp"=>"home",
        "/webapp/story-editor"=>"story",
        "/webapp/share-editor"=>url.Query.EndsWith("mode=simple",StringComparison.Ordinal)?"simple":"gift",
        _=>url.AbsolutePath.TrimEnd('/').Split('/').Last()
    };
    // A generic map can inspect more screens than the action dispatcher.
    static bool ReadAllowed(string value,out Uri uri){
        uri=null;
        if(string.IsNullOrWhiteSpace(value)||value!=value.Trim()||value.Any(char.IsControl))return false;
#if BROWSER_CHECK
        if(testRoot!=null&&Uri.TryCreate(value,UriKind.Absolute,out var local)&&local.IsFile&&!local.IsUnc&&local.Host==""
            &&Path.GetDirectoryName(local.LocalPath)==testRoot&&Path.GetExtension(local.LocalPath)==".html"){
            var name=Path.GetFileNameWithoutExtension(local.LocalPath);
            if(name is not ("home" or "artist" or "songs" or "photo" or "share-editor" or "story-editor" or "create" or "split" or "charts" or "voice-clone" or "help" or "publish" or "releases" or "animate-drawing" or "cartoon" or "earn" or "gif" or "greeting" or "live-photo" or "media" or "motion-control" or "neuroavatar" or "pitch" or "postcards" or "pricing" or "singing-photo" or "subtitles" or "texts" or "trim" or "video" or "video-cover" or "video-hub" or "voice"))return false;
            value="https://easysong.ru/webapp/"+(name=="home"?"":name)+local.Query;
        }
#endif
        return value.StartsWith("https://easysong.ru/",StringComparison.OrdinalIgnoreCase)
            &&Uri.TryCreate(value,UriKind.Absolute,out uri)&&uri.UserInfo==""&&uri.Host=="easysong.ru"&&uri.Scheme=="https"
            &&uri.IsDefaultPort&&Regex.IsMatch(uri.AbsolutePath,@"^/webapp(?:/[a-zA-Z0-9_-]+)*/?$")&&
            value.Equals("https://easysong.ru"+uri.AbsolutePath+uri.Query+uri.Fragment,StringComparison.Ordinal);
    }
    static bool Allowed(string value,out Uri uri){
        if(!ReadAllowed(value,out uri)||uri.Fragment!="")return false;
        if(KnownRoute(uri)||StudyRoute(uri))return true;
        return uri.AbsolutePath.TrimEnd('/') switch{
            "/webapp" or "/webapp/songs" or "/webapp/artist" or "/webapp/voice-clone" or "/webapp/photo-styles" or "/webapp/video-hub"=>uri.Query=="",
            "/webapp/photo"=>uri.Query=="?contest=1",
            "/webapp/share-editor"=>Regex.IsMatch(uri.Query,@"^\?song_id=[1-9][0-9]{0,18}&mode=(gift|simple)$"),
            "/webapp/story-editor"=>Regex.IsMatch(uri.Query,@"^\?song_id=[1-9][0-9]{0,18}$"),
            _=>false
        };
    }
    [StructLayout(LayoutKind.Sequential)] readonly struct XY(int x,int y){
        public readonly int X=x,Y=y;
        public Point Point=>new(X,Y);
    }
    delegate bool EnumWin(IntPtr h,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWin fn,IntPtr arg);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(XY pt);
    [DllImport("user32.dll")] static extern bool GetPhysicalCursorPos(out XY pt);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(XY point,uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,[Out] char[] name,int n);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int result,int size);

    // UI Automation operates in physical desktop pixels. Scope the DPI override
    // to synchronous MTA work, never across an await or on the WPF dispatcher.
    static Task<T> Inspect<T>(Func<T> query,CancellationToken token)=>Task.Run(()=>{
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{return query();}
        finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    },token);
    static int Pid(IntPtr h)=>GetWindowThreadProcessId(h,out var pid)==0?0:pid;
    static bool Chrome(IntPtr h,long monitor,int pid){
        if(!IsWindowVisible(h)||IsIconic(h)||(monitor!=0&&MonitorFromWindow(h,0).ToInt64()!=monitor))return false;
        var name=new char[256];
        int length=GetClassName(h,name,name.Length);
        if(length<=0||!name.AsSpan(0,length).StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return false;
        if(DwmGetWindowAttribute(h,14,out int cloaked,4)==0&&cloaked!=0)return false;
        int owner=Pid(h);
        if(owner<=0||(pid!=0&&owner!=pid))return false;
        try{using var p=Process.GetProcessById(owner);return p.ProcessName.Equals("chrome",StringComparison.OrdinalIgnoreCase);}
        catch(ArgumentException){return false;}
    }
    static List<IntPtr> Windows(long monitor,int pid){
        List<IntPtr> list=new();
        EnumWindows((h,_)=>{list.Add(h);return true;},IntPtr.Zero);
        return list.Where(h=>Chrome(h,monitor,pid)).ToList();
    }
    static bool FocusOk(IntPtr h){
        var foreground=GetForegroundWindow();
        return foreground==h||Pid(foreground)==Environment.ProcessId;
    }
    static string Value(AutomationElement e)=>e.TryGetCurrentPattern(ValuePattern.Pattern,out var v)
        ?((ValuePattern)v).Current.Value:"";
    static bool Visible(AutomationElement e)=>!e.Current.IsOffscreen&&!e.Current.BoundingRectangle.IsEmpty
        &&e.Current.BoundingRectangle.Width>1&&e.Current.BoundingRectangle.Height>1;
    static bool Same(AutomationElement a,AutomationElement b)=>Automation.Compare(a,b);
    static bool Within(AutomationElement child,AutomationElement parent,bool hit=false){
        for(int n=0;n<56&&child!=null;n++){
            if(Same(child,parent))return true;
            var type=child.Current.ControlType;
            if(type==ControlType.Document||type==ControlType.Window||
                hit&&(type==ControlType.Button||type==ControlType.Hyperlink||type==ControlType.Edit))break;
            child=TreeWalker.RawViewWalker.GetParent(child);
        }
        return false;
    }
    sealed record Page(IntPtr H,int Pid,AutomationElement Document,Uri Url);
    sealed record Target(Page Page,AutomationElement Item,string Name,XY Pt);
    static void Unique(int count){
        if(count>1)throw new InvalidOperationException("Несколько совпадений. Оставь одно окно сайта и проверь название трека.");
    }
    static Page Read(IntPtr h,bool map=false){
        var root=AutomationElement.FromHandle(h);
        var documents=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
        Page result=null;
        foreach(AutomationElement d in documents){
            if(!Visible(d))continue;
            Uri uri;
            if(!(map?ReadAllowed(Value(d),out uri):Allowed(Value(d),out uri)))continue;
            var parent=TreeWalker.RawViewWalker.GetParent(d);
            if(parent==null||!Within(parent,root))continue;
            if(result!=null)throw new InvalidOperationException("Оставь одну активную вкладку для показа.");
            result=new(h,Pid(h),d,uri);
        }
        return result;
    }
    public sealed record Binding(long Monitor,nint H,int Pid);
    static Page Current(Binding b,bool map=false){
        if(!Chrome(b.H,b.Monitor,b.Pid))return null;
        return Read(b.H,map);
    }
    static Page Discover(long monitor,bool map=false,int pid=0){
        if(monitor==0)throw new InvalidOperationException("Выбери монитор с Chrome.");
        var pages=Windows(monitor,pid).Select(h=>Read(h,map)).Where(p=>p!=null).ToList();
        Unique(pages.Count);
        return pages.SingleOrDefault()??throw new InvalidOperationException("Открой easysong.ru/webapp/ в обычном Chrome на выбранном экране. Войди в аккаунт и оставь вкладку видимой.");
    }
    public static Task<Binding> ConnectAsync(long monitor,bool home,CancellationToken token)=>Inspect(()=>{
        var p=Discover(monitor);
        if(home&&Route(p.Url)!="home")throw new InvalidOperationException("Для начала обзора открой главную страницу Сонграйтера.");
        return new Binding(monitor,p.H,p.Pid);
    },token);
    public static Task<List<Seen>> ScanAsync(long monitor,CancellationToken token)=>Inspect(()=>{
        var p=Discover(monitor,true);
        return Scan(p,token);
    },token);
    public static Task<List<Seen>> ScanBoundAsync(Binding b,CancellationToken token)=>Inspect(()=>{
        var p=Current(b,true);
        return p==null?new List<Seen>():Scan(p,token);
    },token);
    static async Task<string> HoverFromScript(string tag,Binding b,CancellationToken token){
        var pieces=tag["@ПОКАЗАТЬ ".Length..].Split('|',StringSplitOptions.TrimEntries);
        var list=await ScanBoundAsync(b,token).ConfigureAwait(false);
        var matches=list.Where(x=>x.Path.TrimEnd('/')==pieces[0].TrimEnd('/')&&x.Label==pieces[1]).ToList();
        Unique(matches.Count);
        if(matches.Count!=1)throw new IOException("Открой нужный раздел или обнови метку из карты приложения.");
        await PointAsync(b.Monitor,matches[0],token).ConfigureAwait(false);
        return "Указатель на выбранном элементе.";
    }
    public static async Task PointAsync(long monitor,Seen seen,CancellationToken token){
        if(!await Busy.WaitAsync(0,token))throw new InvalidOperationException("Подожди завершения текущего движения.");
        try{
            var initial=MouseAnchor();
            var target=await Inspect(()=>{
                var page=Discover(monitor,true);
                KeepMouse(initial);
                return FocusOk(page.H)?FindSeen(page,seen,monitor,true,token):null;
            },token);
            if(target==null||!await Inspect(()=>AtPoint(target,false),token))throw new IOException("Кнопка недоступна. Открой этот экран и обнови карту.");
            KeepMouse(initial);
            RehearsalSight.Before(initial.X,initial.Y);
            PresenterControl.Check();token.ThrowIfCancellationRequested();
            await MiniSkydive.AimFromAsync(initial.X,initial.Y,target.Pt.X,target.Pt.Y,token);
            await ShowLanding(target,false,token);
            if(!await Inspect(()=>Chrome(target.Page.H,monitor,target.Page.Pid)&&FocusOk(target.Page.H)&&ReadCurrent(target.Page)&&AtPoint(target,true),token))
                throw new IOException("Окно изменилось. Считай его снова.");
        }finally{Busy.Release();}
    }
    // Left down/up are sent together at the already verified cursor position.
    // The recorder can observe the same hardware-style click as in a manual take.
    [StructLayout(LayoutKind.Sequential)] struct Mouse {
        public int x,y; public uint data,flags,time; public nuint extra;
    }
    [StructLayout(LayoutKind.Sequential)] struct Packet { public uint type; public Mouse mouse; }
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Packet[] packets,int size);
    static readonly int[] HeldKeys=[1,2,4,5,6,16,17,18,27,91,92];
    static void Click(Target target,CancellationToken token,string action=null){
        if(HeldKeys.Any(k=>GetAsyncKeyState(k)<0))
            throw new IOException("Отпусти кнопки мыши и клавиши управления.");
        if(!FocusOk(target.Page.H)||!AtPoint(target,true))throw new IOException("Окно или указатель сместились.");
        Packet Down(uint flags)=>new(){mouse=new Mouse{flags=flags,extra=0x534B5944}};
        var pair=new[]{Down(2),Down(4)};
        token.ThrowIfCancellationRequested();
        if(GetAsyncKeyState(0x77)<0)throw new OperationCanceledException(token);
        // Reading the focused UIA element may block while Chrome redraws.
        // Do it before the final native cursor, window and held-key checks.
        GuardInput(target.Page);
        KeepMouse(target.Pt);
        if(!FocusOk(target.Page.H)||GetAncestor(WindowFromPoint(target.Pt),2)!=target.Page.H)
            throw new IOException("Окно изменилось. Нажатие отменено.");
        token.ThrowIfCancellationRequested();
        var n=SendInput(2,pair,Marshal.SizeOf<Packet>());
        if(n>0)TraceClick(action);
        if(n==1&&SendInput(1,[pair[1]],Marshal.SizeOf<Packet>())!=1)
            throw new IOException("Windows не отпустила кнопку мыши. Нажми и отпусти её вручную, затем проверь экран.");
        if(n!=2)throw new IOException("Windows не приняла нажатие. Проверь права Chrome и суфлёра.");
    }
    static bool CanClick(Rule r)=>r.Kind=="sound"&&r.Css=="soundbtn"&&r.Names.Length==2||
        r.Kind is "link" or "button" or "track" or "share" or "editorBack" or "option";
    static bool SamePage(Page a,Page b)=>a!=null&&b!=null&&a.H==b.H&&a.Pid==b.Pid&&a.Url==b.Url&&Same(a.Document,b.Document);
    static bool IsExpected(Page page,Step s){
        string dest=s.Result;
        if(page==null)return false;
        if(dest.StartsWith("goto:",StringComparison.Ordinal))return ReachedRoute(page.Url,dest);
        if(dest is "home" or "photo" or "songs" or "artist" or "voice-clone" or "story" or "gift" or "simple")return Route(page.Url)==dest;
        if(!s.Routes.Split(' ').Contains(Route(page.Url)))return false;
        return dest switch{
            "studio"=>Has(page,"Студийный звук")&&Has(page,"Позиция в отрывке"),
            "studioClosed"=>!Has(page,"Позиция в отрывке")&&!Has(page,"Студийный звук"),
            "contest"=>Has(page,"Новый год моей мечты")||Has(page,"Создать картинку"),
            "rules"=>Has(page,"Что создать?")||Has(page,"Как подтвердить заявку?")||Has(page,"Вернуться"),
            "closed"=>!Has(page,"Назад")||!Has(page,"Правила конкурса"),
            "track"=>Has(page,TrackCaption),
            "dismiss"=>!Has(page,TrackCaption),
            "formats"=>Has(page,"Как поделиться песней?")||Has(page,"Выберите формат"),
            "tools"=>ToolsExpanded(page),
            "tab" or "editor"=>EditorUrl(page.Url),
            _=>false
        };
    }
    static Step Adapt(Step s,Page page){
        var route=Route(page.Url);
        if(s.Result=="home"&&StudyRoute(page.Url)&&route is not ("publish" or "releases"))return s;
        if(!s.Routes.Split(' ').Contains(route))throw new IOException("Открыт другой раздел. Перейди к нужной части обзора.");
        if(s.Result=="songs"&&EditorUrl(page.Url))return s with{Match=new Rule([],"editorBack")};
        return s;
    }
    static void CheckStep(Step step,Page page,string track,CancellationToken token){
        if(step.Match.Kind is "track" or "sound"&&!SafeTitle(track))
            throw new IOException("Введи точное название песни в настройках показа.");
        if(step.Result is "gift" or "simple" or "story"&&!Has(page,"Как поделиться песней?"))
            throw new IOException("Сначала открой «Поделиться песней» для нужного трека.");
        if(step.Result=="studio"&&Has(page,"Студийный звук"))throw new IOException("Сначала закрой открытую студию.");
        if((step.Result=="studioClosed"||step.Match.Css=="opt")&&(!Has(page,"Студийный звук")||!Has(page,"Позиция в отрывке")))
            throw new IOException("Открой бесплатное сравнение фрагмента.");
        if(step.Result=="studioClosed"||step.Match.Css=="opt")RequireStudioOwner(page,token);
        bool formats=step.Match.Id is "scPage" or "scStory" or "scSimple";
        if((formats||step.Match.Kind=="share"||step.Match.Scope is "trackMenuModal" or "trackMenuList")&&
           !MatchesTrack(page,track,token,formats))
            throw new IOException("Не удалось подтвердить песню. Закрой меню и вернись к реплике выбора трека.");
    }
    public static Task<string> RunAsync(string action,string track,Binding b,CancellationToken token)=>
        RunBound(action,track,b,null,token);
    static async Task<string> RunBound(string action,string track,Binding b,Page origin,CancellationToken token){
        if(TextTools.RouteTag(action)){
            var item=await Task.Run(()=>ResolveTrail(action),token).ConfigureAwait(false);
            return await ReplayBoundAsync(b,item,track,token).ConfigureAwait(false);
        }
        if(!TextTools.HoverTag(action)&&!Steps.ContainsKey(action))throw new IOException("Неизвестная метка.");
        var anchor=MouseAnchor();
        var prerequisites=await Inspect(()=>{
            var current=Current(b,true);
            if(current==null||!FocusOk(b.H))throw new IOException("Проверь окно Сонграйтера в Chrome.");
            if(origin!=null&&!SamePage(current,origin))throw new IOException("Страница сменилась.");
            GuardInput(current);
            if(Steps.TryGetValue(action,out var active)&&AlreadyDone(current,active,track,token))return Array.Empty<string>();
            var path=Plan(current.Url,action);
            // Already in the requested tool panel. Clicking the tab a second time
            // can toggle a preview or reset a selection. Never click in that case.
            if(path.Length==1&&EditorUrl(current.Url)&&Steps.ContainsKey(action)&&
               (ActiveOption(OneTarget(current,Steps[path[0]].Match,"",token))||
                path[0]=="@ОТКРЫТИЕ"&&GiftPreview(current)))return Array.Empty<string>();
            return path;
        },token).ConfigureAwait(false);
        foreach(var next in prerequisites){
            token.ThrowIfCancellationRequested();
            await RunOne(next,track,b,token,false,origin,mouse:anchor).ConfigureAwait(false);
            anchor=MouseAnchor();
            origin=null;
        }
        return await RunOne(action,track,b,token,false,origin,finish:true,mouse:anchor).ConfigureAwait(false);
    }
    static async Task<string> RunOne(string action,string track,Binding b,CancellationToken token,bool pointOnly=false,Page origin=null,bool finish=false,bool retake=false,XY? mouse=null){
        if(mouse is {} expected)KeepMouse(expected);
        if(TextTools.HoverTag(action))return await HoverFromScript(action,b,token).ConfigureAwait(false);
        if(!Steps.TryGetValue(action,out var step))throw new IOException("Неизвестная метка.");
        if(pointOnly)step=step with{Click=false};
        if(step.Click)RehearsalSight.RequireSelection(action,track);
        if(!pointOnly&&action=="@ГЛАВНАЯ"&&compactSource is { } previous&&previous.H==b.H){
            var now=await Inspect(()=>Current(b),token).ConfigureAwait(false);
            if(SamePage(now,previous)){
                await ReturnFromCompact(b,now.Url.AbsolutePath,token);
                compactSource=null;
                await ConfirmHome(b,step,token).ConfigureAwait(false);
                return "Готово · Главная";
            }
        }
        if(!await Busy.WaitAsync(0,token).ConfigureAwait(false))throw new IOException("Дождись предыдущего движения.");
        try{
            Target target=null;
            bool spoken=origin!=null;
            var initial=mouse??MouseAnchor();
            var hint=Volatile.Read(ref predicted);
            if(hint==null||hint.Tag!=action||hint.Window!=b||pointOnly||retake)hint=null;
            else Interlocked.CompareExchange(ref predicted,null,hint);
            var watch=Stopwatch.StartNew();
            bool retried=false;
            do{
                token.ThrowIfCancellationRequested();
                try{
                    var found=await Inspect(()=>{
                        var page=Current(b);
                        KeepMouse(initial);
                        if(!FocusOk(b.H))throw new IOException("Окно перестало быть активным. Вернись в Chrome.");
                        if(page==null)return (false,(Target)null);
                        origin??=page;
                        if(!SamePage(page,origin))throw new IOException("Страница сменилась. Команда отменена.");
                        GuardInput(page);
                        if(!pointOnly&&AlreadyDone(page,step,track,token))return (true,(Target)null);
                        var resolved=Adapt(step,page);
                        CheckStep(resolved,page,track,token);
                        if(retake&&!QuietForReturn(page,token))throw new IOException("Закрой меню вручную.");
                        var prepared=Prepared(hint,b,page,resolved.Match,track,token);
                        if(prepared!=null)return (false,prepared);
                        var t=Find(page,resolved.Match,track,b.Monitor,true,token);
                        if(t!=null)RequireTrackMode(page,resolved,track,token);
                        return (false,t!=null&&AtPoint(t,false)?t:null);
                    },token).ConfigureAwait(false);
                    if(found.Item1){
                        RememberStudio(origin,step,track);
                        TraceAlready(action);
                        RehearsalSight.Confirmed(action,track);
                        return "Уже выполнено · "+step.Label;
                    }
                    target=found.Item2;
                }catch(Exception e) when(Transient(e)){}
                if(target!=null)break;
                hint=null;
                if(!retried&&watch.ElapsedMilliseconds>=1500){retried=true;TraceRetry();}
                await Task.Delay(watch.ElapsedMilliseconds<500?70:160,token).ConfigureAwait(false);
            }while(watch.ElapsedMilliseconds<(step.Match.Kind=="sound"?7000:4500));
            if(target==null)throw new IOException(await Inspect(()=>MissingReason(Current(b),action,step,track,token),token).ConfigureAwait(false));
            TraceFound(action,target);
            long revision=PresenterControl.Revision;
            target=await VerifyAndAct(action,target,initial,step,track,b,spoken,retake,token).ConfigureAwait(false);
            if(!step.Click){TraceSuccess(action,target.Page);return "Указатель на «"+step.Label+"».";}
            watch.Restart();
            do{
                // Chrome can publish a new address before its hit-testing tree
                // is ready. Keep quick checks only for in-place state changes.
                var localChange=step.Result is "tab" or "editor" or "tools" or "track" or "dismiss" or "formats";
                await Task.Delay(localChange&&watch.ElapsedMilliseconds<450?100:215,token).ConfigureAwait(false);
                try{
                    MenuOwner owner=null;
                    var resultPage=await Inspect(()=>{
                        var p=Current(b);
                        if(!FocusOk(b.H))throw new IOException("Нажатие выполнено. Окно сменилось, проверь результат.");
                        if(!IsExpected(p,step)||!Confirmed(p,step,target,track,token))return null;
                        if(step.Result is "track" or "formats"){
                            owner=CaptureOwner(p,target,track,revision,step.Result=="formats",token);
                            if(owner==null)return null;
                        }
                        return p;
                    },token).ConfigureAwait(false);
                    if(resultPage!=null){
                        if(!finish||RehearsalSight.Active)KeepMouse(target.Pt);
                        if(Route(target.Page.Url)=="home"&&CompactScreens.Contains(Route(resultPage.Url))){compactSource=resultPage;compactViaHub=false;}
                        else if(!SamePage(resultPage,target.Page))compactSource=null;
                        token.ThrowIfCancellationRequested();
                        RememberStudio(resultPage,step,track);
                        TraceSuccess(action,resultPage);
                        RehearsalSight.Confirmed(action,track);
                        if(owner!=null)activeTrack=owner;
                        else if(step.Result is "home" or "songs" or "dismiss" or "story" or "simple" or "gift")ForgetMenu();
                        if(finish){
                            Volatile.Write(ref lastPassage,new Passage(b,action,target.Page.Url,resultPage,Environment.TickCount64));
                            await RestPointer(b,target,resultPage,step,token).ConfigureAwait(false);
                        }
                        return "Готово · "+step.Label;
                    }
                }catch(Exception e) when(Transient(e)){}
            }while(watch.ElapsedMilliseconds<(step.Result=="studio"?12000:6500));
            if(action is "@СОЗДАТЬ_ПЕСНЮ" or "@СОЗДАТЬ_КАВЕР")GuardDialogs(await ScanBoundAsync(b,token));
            throw new IOException("Нажатие выполнено. Не вижу результата, проверь экран. Повтора не будет.");
        }catch(COMException){throw new IOException("Chrome обновляет страницу. Проверь результат на экране.");}
        finally{Busy.Release();}
    }
    public static void Check(Action<bool,string> check){
        CheckPreview(check);CheckResultLogic(check);
        CheckTrace(check);CheckSpokenCatalog(check);CheckSpokenRoutes(check);ButtonListener.Check(check);
        CheckFind(check);CheckTagBindings(check);CheckWalk(check);CheckTrails(check);CheckPanels(check);CheckPlans(check);CheckGuide(check);LearnedMap.Check(check);
        check(Marshal.SizeOf<Packet>()==40,"x64 SendInput packet");
        check(Allowed("https://easysong.ru/webapp/songs",out _),"songs navigation");
        check(Allowed("https://easysong.ru/webapp/photo?contest=1",out _)&&
            Allowed("https://easysong.ru/webapp/share-editor?song_id=52&mode=gift",out _)&&
            !Allowed("https://easysong.ru/webapp/share-editor?song_id=52&mode=gift&pay=1",out _)&&
            !Allowed("https://easysong.ru/webapp/../webapp/songs",out _)&&
            !Allowed("https://easysong.ru.example.org/webapp/",out _)&&
            !Allowed("https://easysong.ru@fake.com/webapp/",out _)&&
            !Allowed("http://easysong.ru/webapp/",out _)&&
            !ReadAllowed("file:///C:/songs.html",out _)&&ReadAllowed("https://easysong.ru/webapp/settings",out _)&&
            !Allowed("https://easysong.ru/webapp/settings",out _),"read map and narrower action scopes");
        check(Steps.Values.All(s=>!s.Click||CanClick(s.Match)&&s.Result!="")&&
            !Steps["@ССЫЛКА_НАВЕСТИ"].Click&&!Steps["@ЗАГРУЗИТЬ_НАВЕСТИ"].Click&&!Steps["@СКАЧАТЬ_НАВЕСТИ"].Click
            &&!Steps.ContainsKey("@ОПЛАТИТЬ"),"clicks restricted to reviewed navigation and temporary styles");
        check(TextTools.Parse("Наведение\n@ПОКАЗАТЬ /webapp/photo | Новая надпись").Single().Action.EndsWith("Новая надпись",StringComparison.Ordinal)
            &&!TextTools.HoverTag("@ПОКАЗАТЬ /other | Delete")&&!TextTools.HoverTag("@ПОКАЗАТЬ /webapp/songs | Текст | Клик"),"custom map tags are hover-only");
        check(Steps.Values.Count(s=>s.Result.StartsWith("goto:",StringComparison.Ordinal))==33&&Steps.Values.Where(s=>s.Result.StartsWith("goto:",StringComparison.Ordinal)).All(s=>
            Allowed("https://easysong.ru"+s.Result[5..],out var dest)&&ReachedRoute(dest,s.Result))
            &&!Allowed("https://easysong.ru/webapp/create?mode=cover&pay=1",out _)&&!Allowed("https://easysong.ru/webapp/photo?sticker=2",out _),"reviewed destinations");
        check(Steps.Keys.All(t=>TextTools.Parse("Пример\n"+t).Single().Action==t),"all directives recognized");
    }
}
