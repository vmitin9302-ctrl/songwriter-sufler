using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace Studio;

// Only three named navigation controls can ever be invoked. The fourth cue
// points at a choice without selecting it. No keyboard, mouse clicks or focus changes.
static class ChromeDemo {
    const string Title="Сонграйтер · Репетиция 4.0", Sample="Зимний вечер",
                 Songs="Песни", Share="Поделиться песней", Gift="Песня в подарок";
    static readonly string LocalFile=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"Rehearsal","Sufler-Rehearsal.html"));
    static readonly SemaphoreSlim Busy=new(1,1);
    static readonly Regex Reserved=new(
        @"оплат|плат[её]ж|купить|покуп|заказ|продлить|подпис|удали|стереть|снять|отмен|отправ|подар|пересла|загруз|скача|опублик|публик|подели|сохран|созда|запис|выйти|войти|вход|выход|настро|профиль|пополн|потрат|подтвер|разреш|соглас|вылож|измен|добав|переимен|начать|скопир|песни|медиа|главная|тариф|продолж|следующ|дальше|окей|закрыть|принять|приглас|реклам|прикреп|сброс|выбрать|редакт|перевести|вывести|распростран|^(ок|ok|да|нет)$|pay|send|post|upload|save|delete|purchase|share|publish|buy",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static bool SafeTitle(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=100&&s==s.Trim()
        &&s.Any(char.IsLetter)&&s!=Actions&&s!=Menu&&!s.StartsWith('@')&&!s.Contains("://")&&!Regex.IsMatch(s,@"[\p{Cc}\p{Cf}]")
        &&!Reserved.IsMatch(s.Normalize(NormalizationForm.FormKC));
    enum Step { Songs,Track,Share,Hover }
    static Step Parse(string s)=>s switch{
        "@ПЕСНИ" or "ПЕСНИ"=>Step.Songs,
        "@ТРЕК" or "ТРЕК"=>Step.Track,
        "@ПОДЕЛИТЬСЯ" or "ПОДЕЛИТЬСЯ"=>Step.Share,
        "@НАВЕСТИ" or "НАВЕСТИ"=>Step.Hover,
        _=>throw new InvalidOperationException("Неизвестная команда показа.")
    };
    static bool SongsPage(string path)=>path is "/webapp/songs" or "/webapp/songs/";
    static bool Allowed(string value,string title,bool local,out Uri uri){
        uri=null;
        if(string.IsNullOrWhiteSpace(value)||value!=value.Trim()||value.Any(char.IsControl)
            ||!Uri.TryCreate(value,UriKind.Absolute,out uri)||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!="")return false;
        if(local)return uri.IsFile&&!uri.IsUnc&&uri.Host==""&&title==Title
            &&string.Equals(uri.LocalPath,LocalFile,StringComparison.OrdinalIgnoreCase);
        return value.StartsWith("https://easysong.ru/",StringComparison.OrdinalIgnoreCase)
            &&uri.Scheme=="https"&&uri.Host=="easysong.ru"&&uri.IsDefaultPort
            &&value.Equals("https://easysong.ru"+uri.AbsolutePath,StringComparison.OrdinalIgnoreCase)
            &&(uri.AbsolutePath is "/webapp" or "/webapp/"||SongsPage(uri.AbsolutePath));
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
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int result,int size);

    // UI Automation operates in physical desktop pixels. Scope the DPI override
    // to synchronous MTA work, never across an await or on the WPF dispatcher.
    static Task<T> Inspect<T>(Func<T> query,CancellationToken token)=>Task.Run(()=>{
        var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{return query();}
        finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
    },token);
    static int Pid(IntPtr h){GetWindowThreadProcessId(h,out var pid);return pid;}
    static bool Chrome(IntPtr h,long monitor,int pid){
        if(!IsWindowVisible(h)||IsIconic(h)||(monitor!=0&&MonitorFromWindow(h,0).ToInt64()!=monitor))return false;
        var name=new StringBuilder(100);
        if(GetClassName(h,name,name.Capacity)==0||!name.ToString().StartsWith("Chrome_WidgetWin_",StringComparison.Ordinal))return false;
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
    // Chromium exposes the committed URL as the document Value. Never trust
    // page text, the tab title alone, a typed omnibox value or a nested frame.
    static Page Read(IntPtr h,bool local){
        var root=AutomationElement.FromHandle(h);
        var documents=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
        Page result=null;
        foreach(AutomationElement d in documents){
            if(!Visible(d)||!Allowed(Value(d),d.Current.Name,local,out var uri))continue;
            var parent=TreeWalker.RawViewWalker.GetParent(d);
            if(parent==null||!Within(parent,root))continue;
            if(result!=null)throw new InvalidOperationException("Оставь открытым одно окно показа.");
            result=new(h,Pid(h),d,uri);
        }
        return result;
    }
    static List<AutomationElement> Named(Page page,string name){
        var found=page.Document.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,name));
        List<AutomationElement> items=new();
        foreach(AutomationElement e in found)
            if(Visible(e)&&Within(e,page.Document))items.Add(e);
        return items;
    }
    static bool Has(Page page,string name)=>Named(page,name).Count>0;
    static void Unique(int count){
        if(count>1)throw new InvalidOperationException("Найдено несколько совпадений. Выбери нужный элемент вручную.");
    }
    const string Actions="Действия", Menu="Действия с треком";
    const string Caption="Музыкальное письмо с анимацией открытия";
    static readonly string[] ShareLabels=[Share, Share+" NEW", Share+" new", Share+"NEW", Share+"new"];
    static readonly string[] GiftLabels=[Gift, Gift+" "+Caption, Gift+Caption];
    static bool Class(AutomationElement e,string name)=>(e.Current.ClassName??"").Split(' ').Contains(name);
    static bool InMenu(AutomationElement e){
        for(var p=TreeWalker.RawViewWalker.GetParent(e);p!=null&&p.Current.ControlType!=ControlType.Document;
            p=TreeWalker.RawViewWalker.GetParent(p))
            if(p.Current.AutomationId is "trackMenuList" or "trackMenuModal"||p.Current.Name==Menu)return true;
        return false;
    }
    // On the live site a title opens song information. Only the adjacent
    // "Действия" button in the same accessible song card opens its menu.
    static AutomationElement TrackMenu(Page page,string track){
        var labels=Named(page,track).Where(e=>e.Current.ControlType==ControlType.Text||Class(e,"song-title")).ToList();
        var buttons=Named(page,Actions).Where(e=>e.Current.ControlType==ControlType.Button&&
            e.Current.IsEnabled&&Class(e,"song-menu")).ToList();
        var rows=new List<AutomationElement>();
        foreach(var label in labels){
            for(var parent=TreeWalker.RawViewWalker.GetParent(label);parent!=null&&!Same(parent,page.Document);
                parent=TreeWalker.RawViewWalker.GetParent(parent)){
                if(!Class(parent,"song-main")&&!Class(parent,"song-card"))continue;
                var row=buttons.Where(e=>Within(e,parent)).ToList();
                Unique(row.Count);
                if(row.Count==1&&!rows.Any(e=>Same(e,row[0])))rows.Add(row[0]);
                break;
            }
        }
        Unique(rows.Count);
        return rows.SingleOrDefault();
    }
    static bool HasGift(Page page,bool local)=>local?Has(page,Gift):
        GiftLabels.Any(text=>Named(page,text).Any(e=>e.Current.ControlType==ControlType.Button&&e.Current.AutomationId=="scPage"));
    static Target activeTrack;
    static Target Find(Page page,Step step,string track,bool local,long monitor){
        if(!local&&step!=Step.Songs&&!SongsPage(page.Url.AbsolutePath))return null;
        bool gift=step==Step.Hover&&HasGift(page,local);
        if(step==Step.Share||step==Step.Hover){
            if(local&&!Has(page,track))return null;
            if(!local&&!gift){
                if(!Has(page,Menu)||activeTrack==null||activeTrack.Page.H!=page.H||
                    !Same(activeTrack.Page.Document,page.Document))return null;
                var verified=TrackMenu(page,track);
                if(verified==null||!Same(activeTrack.Item,verified))return null;
            }
            if(step==Step.Share&&HasGift(page,local))return null;
        }
        var matches=new List<AutomationElement>();
        if(!local&&step==Step.Track){
            if(Has(page,Menu))return null;
            var menu=TrackMenu(page,track);
            if(menu!=null)matches.Add(menu);
        }else{
            string[] names=step switch{
                Step.Songs=>[Songs], Step.Track=>[track],
                _ when gift=>local?[Gift]:GiftLabels,
                _=>local?[Share]:ShareLabels
            };
            string id=step switch {Step.Songs=>"vm-songs",Step.Track=>"vm-track",_ when gift=>"vm-gift",_=>"vm-share"};
            foreach(string name in names)
            foreach(var e in Named(page,name)){
                var type=e.Current.ControlType;
                if(!local&&step==Step.Songs){
                    if(type!=ControlType.Hyperlink||!Allowed(Value(e),"",false,out var link)||!SongsPage(link.AbsolutePath))continue;
                }else if(type!=ControlType.Button)continue;
                if(local&&e.Current.AutomationId is {Length:>0} key&&key!=id)continue;
                if(!local&&step!=Step.Songs){
                    if(gift){if(e.Current.AutomationId!="scPage")continue;}
                    else if(!Class(e,"act-row")||Class(e,"is-disabled")||Class(e,"danger")||!InMenu(e))continue;
                }
                if(e.Current.IsEnabled)matches.Add(e);
            }
        }
        Unique(matches.Count);
        if(matches.Count==0)return null;
        var item=matches[0];
        var r=item.Current.BoundingRectangle;
        var pt=new XY((int)Math.Floor(r.Left+r.Width/2),(int)Math.Floor(r.Top+r.Height/2));
        if(!page.Document.Current.BoundingRectangle.Contains(pt.Point)||MonitorFromPoint(pt,0).ToInt64()!=monitor)return null;
        return new(page,item,item.Current.Name,pt);
    }
    static bool AtPoint(Target t,bool cursor){
        var p=t.Pt;
        if(cursor){
            if(!GetPhysicalCursorPos(out var actual)||Math.Abs(actual.X-p.X)>3||Math.Abs(actual.Y-p.Y)>3)return false;
            p=actual;
        }
        if(GetAncestor(WindowFromPoint(p),2)!=t.Page.H)return false;
        var hit=AutomationElement.FromPoint(p.Point);
        return hit!=null&&Within(hit,t.Item,true);
    }
    static Target Locate(long monitor,Step step,string track,bool local,int testPid,bool pointer){
        var pages=Windows(monitor,testPid).Select(h=>Read(h,local)).Where(p=>p!=null).ToList();
        Unique(pages.Count);
        if(pages.Count==0)return null;
        var page=pages[0];
        if(pointer&&!FocusOk(page.H))return null;
        var item=Find(page,step,track,local,monitor);
        if(item==null||pointer&&!AtPoint(item,false))return null;
        return item;
    }
    static bool Perform(Target target,Step step,string track,bool local,long monitor,bool pointer,CancellationToken token){
        // Fresh page and element lookup after moving. If the browser navigated,
        // a list changed, or a window covered the point, never retarget the click.
        var page=target.Page;
        if(!Chrome(page.H,monitor,page.Pid))return false;
        var current=Read(page.H,local);
        if(current==null||current.Url!=page.Url||!Same(current.Document,page.Document))return false;
        var item=Find(current,step,track,local,monitor);
        if(item==null||item.Name!=target.Name||!Same(item.Item,target.Item))return false;
        if(pointer&&(!FocusOk(page.H)||!AtPoint(item,true)))return false;
        token.ThrowIfCancellationRequested();
        if(step==Step.Hover)return true;
        if(!item.Item.TryGetCurrentPattern(InvokePattern.Pattern,out var action))
            throw new InvalidOperationException("Эту кнопку Chrome не может нажать через интерфейс доступности. Нажми её вручную.");
        if(!Allowed(Value(current.Document),current.Document.Current.Name,local,out var url)||url!=page.Url
            ||item.Item.Current.Name!=target.Name||!item.Item.Current.IsEnabled||!Visible(item.Item)
            ||!Chrome(page.H,monitor,page.Pid)||pointer&&(!FocusOk(page.H)||!AtPoint(item,true)))return false;
        token.ThrowIfCancellationRequested();
        ((InvokePattern)action).Invoke();
        return true;
    }
    static bool Result(Page original,Step step,string track,bool local,long monitor){
        if(!Chrome(original.H,monitor,original.Pid))return false;
        var page=Read(original.H,local);
        if(page==null||!local&&!SongsPage(page.Url.AbsolutePath))return false;
        return step switch {
            Step.Songs=>local?Has(page,track):true,
            Step.Track=>local?Has(page,track)&&Has(page,Share):Has(page,Menu)&&ShareLabels.Any(name=>Has(page,name)),
            Step.Share=>HasGift(page,local),
            _=>false
        };
    }
    public static Task<string> RunAsync(string action,string track,long monitor,bool rehearsal,
        Func<int,int,CancellationToken,Task> aim,CancellationToken token)=>
        Execute(Parse(action),track,monitor,rehearsal,aim,token,0);

    static async Task<string> Execute(Step step,string track,long monitor,bool local,
        Func<int,int,CancellationToken,Task> aim,CancellationToken token,int testPid){
        if(monitor==0)throw new InvalidOperationException("Выбери монитор для показа.");
        if(local)track=Sample;
        if(step!=Step.Songs&&!SafeTitle(track))
            throw new InvalidOperationException("Укажи точное название демонстрационного трека. Названия, похожие на команды, открой вручную.");
        if(aim==null&&(!local||testPid==0))throw new ArgumentNullException(nameof(aim));
        bool pointer=aim!=null;
        if(!await Busy.WaitAsync(0,token).ConfigureAwait(false))
            throw new InvalidOperationException("Предыдущая команда показа ещё выполняется.");
        try{
            if(step is Step.Songs or Step.Track)activeTrack=null;
            Target target=null;
            var watch=Stopwatch.StartNew();
            do{
                token.ThrowIfCancellationRequested();
                try{target=await Inspect(()=>Locate(monitor,step,track,local,testPid,pointer),token).ConfigureAwait(false);}
                catch(ElementNotAvailableException){}
                if(target!=null)break;
                await Task.Delay(160,token).ConfigureAwait(false);
            }while(watch.ElapsedMilliseconds<(testPid==0?2500:8000));
            if(target==null){
                string name=step switch{Step.Songs=>Songs,Step.Track=>track,Step.Share=>Share,_=>Gift};
                throw new InvalidOperationException($"Не вижу «{name}». Покажи нужную страницу Chrome на выбранном мониторе, без других окон поверх неё. Если кнопка недоступна, продолжи вручную.");
            }
            if(pointer){
                token.ThrowIfCancellationRequested();
                await aim(target.Pt.X,target.Pt.Y,token).ConfigureAwait(false);
                await Task.Delay(150,token).ConfigureAwait(false);
            }
            if(!await Inspect(()=>Perform(target,step,track,local,monitor,pointer,token),token).ConfigureAwait(false))
                throw new InvalidOperationException("Окно, кнопка или указатель изменились. Продолжи вручную.");
            if(step==Step.Hover)return $"Указатель на «{target.Name}». Без нажатия.";
            watch.Restart();
            do{
                await Task.Delay(170,token).ConfigureAwait(false);
                try{
                    if(await Inspect(()=>Result(target.Page,step,track,local,monitor),token).ConfigureAwait(false)){
                        if(!local&&step==Step.Track)activeTrack=target;
                        if(step==Step.Share)activeTrack=null;
                        return step switch { Step.Songs=>"Раздел «Песни» открыт.", Step.Track=>"Открыты действия с треком.", _=>"Видно «Песня в подарок». Ничего не отправлено." };
                    }
                }catch(ElementNotAvailableException){}
            }while(watch.ElapsedMilliseconds<4500);
            throw new InvalidOperationException("Не удалось подтвердить результат. Проверь страницу и продолжи вручную. Повторного нажатия не будет.");
        }catch(Exception ex) when(ex is COMException or ElementNotAvailableException or ElementNotEnabledException){
            throw new InvalidOperationException("Chrome не показал нужный элемент. Обнови страницу или продолжи вручную.",ex);
        }finally{Busy.Release();}
    }
    public static void Check(Action<bool,string> check){
        check(SafeTitle(Sample)&&new[]{"","Действия","Оплатить","Опубликовать","Отправить","Удалить","Песни","Поделиться песней","Начать заново","Купить","Песня в подарок","О\u200bплатить"}.All(x=>!SafeTitle(x)),"track names cannot be commands");
        bool conflict=false;
        try{Unique(2);}catch(InvalidOperationException){conflict=true;}
        check(conflict,"duplicate targets rejected");
        check(Allowed("https://easysong.ru/webapp/songs","",false,out _)&&
            !Allowed("https://easysong.ru/webapp/pay.html","",false,out _)&&
            !Allowed("https://easysong.ru/webapp/pay/../../webapp/songs","",false,out _)&&
            !Allowed("https://easysong.ru/webapp/songs?send=1","",false,out _)&&
            !Allowed("https://easysong.ru.attacker.example/webapp/","",false,out _)&&
            !Allowed("https://easysong.ru@invalid.example/webapp/","",false,out _)&&
            !Allowed("http://easysong.ru/webapp/","",false,out _),"exact HTTPS navigation routes");
        string local=new Uri(LocalFile).AbsoluteUri;
        check(Allowed(local,Title,true,out _)&&!Allowed(local,"",true,out _)&&!Allowed(local,Title,false,out _)
            &&!Allowed(local+".html",Title,true,out _),"installed rehearsal path and title only");
        bool bad=false;
        try{Parse("@ОПЛАТИТЬ");}catch(InvalidOperationException){bad=true;}
        check(bad&&Parse("@НАВЕСТИ")==Step.Hover,"closed command list and hover only");
    }

    // Isolated Windows smoke test. Only the new process running our bundled
    // local page is eligible, even if there are other Chrome windows on the host.
    public static async Task<string> TestBrowserAsync(string path,CancellationToken token){
        if(!string.Equals(Path.GetFullPath(path),LocalFile,StringComparison.OrdinalIgnoreCase)||!File.Exists(path))
            throw new FileNotFoundException("Не найден установленный файл репетиции.");
        var exe=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}
            .Select(dir=>Path.Combine(Environment.GetFolderPath(dir),"Google","Chrome","Application","chrome.exe")).FirstOrDefault(File.Exists)
            ??throw new FileNotFoundException("Не найден Google Chrome.");
        var profile=Directory.CreateTempSubdirectory("SuflerTest-");
        var start=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var a in new[]{"--user-data-dir="+profile.FullName,"--no-first-run","--no-default-browser-check",
            "--disable-background-networking","--disable-sync","--disable-component-update","--force-renderer-accessibility",
            "--disable-webgl","--start-maximized","--app="+new Uri(path).AbsoluteUri})start.ArgumentList.Add(a);
        using var p=Process.Start(start)??throw new IOException("Не запустился Chrome.");
        try{
            var timer=Stopwatch.StartNew();
            IntPtr h=IntPtr.Zero;
            while(timer.ElapsedMilliseconds<12000&&!p.HasExited){
                await Task.Delay(240,token).ConfigureAwait(false);
                try{
                    h=await Inspect(()=>Windows(0,p.Id).FirstOrDefault(w=>Read(w,true)!=null),token).ConfigureAwait(false);
                }catch(ElementNotAvailableException){}
                if(h!=IntPtr.Zero)break;
            }
            if(h==IntPtr.Zero)throw new IOException("Chrome не открыл страницу репетиции для UI Automation.");
            long monitor=MonitorFromWindow(h,0).ToInt64();
            bool interactive=Environment.UserInteractive&&GetPhysicalCursorPos(out _)&&GetForegroundWindow()!=IntPtr.Zero;
            await Task.Delay(420,token).ConfigureAwait(false); // settle first layout before aiming
            Func<int,int,CancellationToken,Task> aim=interactive?MiniSkydive.AimAsync:null;
            var report=new StringBuilder(interactive?"Chrome UIA + MiniSkydive":"Chrome UIA, no interactive desktop");
            foreach(var step in new[]{Step.Songs,Step.Track,Step.Share,Step.Hover}){
                string answer=await Execute(step,Sample,monitor,true,aim,token,p.Id).ConfigureAwait(false);
                report.AppendLine().Append(answer);
                await Task.Delay(220,token).ConfigureAwait(false);
            }
            return report.ToString();
        }finally{
            if(!p.HasExited){
                p.CloseMainWindow();
                if(!p.WaitForExit(2500)&&!p.HasExited)p.Kill(true);
            }
            try{profile.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
