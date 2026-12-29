using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
namespace Studio;

// A rehearsal is local to the async chain that requested it. A simultaneous
// scan, spoken command or test in another context never inherits its delay.
internal sealed class RehearsalSight:IDisposable {
    static readonly AsyncLocal<RehearsalSight> scope=new();
    readonly RehearsalSight previous;
    readonly int duration;
    int closed;
    int points,clicks;
    public int Points=>Volatile.Read(ref points);
    public int Clicks=>Volatile.Read(ref clicks);
    public static bool Active=>scope.Value!=null;
    // A new run or a pause invalidates anonymous track menus. Chrome
    // doesn't always expose the selected song's title in the dialog.
    string song,format;
    internal static bool NeedsSelection(string tag)=>tag is "@ПОДЕЛИТЬСЯ" or "@ЗАКРЫТЬ_МЕНЮ" or "@ПОДАРОК" or "@СТОРИС" or "@СТРАНИЦА_ПЕСНИ";
    internal static void RequireSelection(string tag,string track){
        if(scope.Value is not {} s||!NeedsSelection(tag))return;
        var value=tag is "@ПОДЕЛИТЬСЯ" or "@ЗАКРЫТЬ_МЕНЮ"?s.song:s.format;
        if(string.IsNullOrEmpty(value)||value!=track)
            throw new IOException("Не могу подтвердить выбранную песню. Закрой меню в Chrome и начни с выбора трека.");
    }
    internal static void Confirmed(string tag,string track){
        if(scope.Value is not {} s)return;
        if(tag=="@ТРЕК"){s.song=track;s.format=null;}
        else if(tag=="@ПОДЕЛИТЬСЯ"){s.format=s.song;s.song=null;}
        else if(tag is "@ЗАКРЫТЬ_МЕНЮ" or "@ПОДАРОК" or "@СТОРИС" or "@СТРАНИЦА_ПЕСНИ" or "@ПЕСНИ" or "@ГЛАВНАЯ")
            s.format=s.song=null;
    }
    public static RehearsalSight Begin(int dwellMs)=>scope.Value=new RehearsalSight(dwellMs);
    RehearsalSight(int ms){
        previous=scope.Value;
        duration=Math.Clamp(ms,180,5000);
    }
    public void Dispose(){
        Interlocked.Exchange(ref closed,1);
        if(scope.Value==this)scope.Value=previous;
    }

    // Retain the previous landing point through multi-hop routes, including
    // intervals where Chrome is loading a page or re-rendering a menu.
    (int x,int y)? last;
    // A presenter may have changed the active song during an interruption.
    // The next step must prove identity again; never steer back to 'last'.
    internal void DropAnchor(){last=null;song=null;format=null;}
    internal static void Before(int x,int y){
        var current=scope.Value;
        if(current==null)return;
        if(current.closed!=0)throw new OperationCanceledException();
        if(current.last is {} p&&(Math.Abs(p.x-x)>1||Math.Abs(p.y-y)>1))
            throw new IOException("Мышь сдвинулась между переходами. Автопрогон остановлен.");
        current.last=(x,y);
    }
    internal static Task Show(int x,int y,bool click,nint browser,Action live,CancellationToken token){
        var owner=scope.Value;
        if(owner==null)return Task.CompletedTask;
        if(token.IsCancellationRequested)return Task.FromCanceled(token);
        // All native graphics objects are created and released on the same
        // worker. No dispatcher wait, no owner window, no desktop capture.
        return Task.Run(()=>{
            void Verify(){
                token.ThrowIfCancellationRequested();
                if(Volatile.Read(ref owner.closed)!=0)throw new OperationCanceledException();
                live();
            }
            Verify();
            var old=SetThreadDpiAwarenessContext(-4);
            try{
                var focus=GetForegroundWindow();
                int r=Radius(GetDpiForWindow(browser));
                nint handle=CreateWindowExW(Topmost|Transparent|ToolWindow|Layered|NoActivate,
                    "STATIC","",Popup,x-r,y-r,2*r+1,2*r+1,0,0,0,0);
                if(handle==0)throw DisplayError();
                try{
                    Render(handle,x,y,r,click);
                    Verify();
                    ShowWindow(handle,4); // SW_SHOWNOACTIVATE
                    if(!IsWindowVisible(handle)||WindowFromPoint(new(x,y))==handle)throw DisplayError();
                    var watch=Stopwatch.StartNew();
                    while(true){
                        Verify();
                        if(GetForegroundWindow()!=focus)throw new IOException("Изменилось активное окно. Автопрогон остановлен.");
                        int remain=owner.duration-(int)watch.ElapsedMilliseconds;
                        if(remain<=0)break;
                        token.WaitHandle.WaitOne(Math.Min(remain,20));
                    }
                }finally{
                    ShowWindow(handle,0);
                    DestroyWindow(handle);
                }
                Verify();
                owner.last=(x,y);
                if(click)Interlocked.Increment(ref owner.clicks);else Interlocked.Increment(ref owner.points);
            }finally{if(old!=0)SetThreadDpiAwarenessContext(old);}
        },token);
    }
    static IOException DisplayError()=>new("Не удалось подсветить указатель. Проверь рабочий стол и монитор Chrome.");
    static int Radius(uint dpi)=>Math.Clamp((int)Math.Round(23*Math.Max(96,dpi)/96.0),23,80);
    // Premultiplied ARGB. The bright stroke has a dark keyline on both
    // sides for light and dark site themes. The center stays fully clear.
    static int[] Pixels(int r,bool click){
        int side=r*2+1;
        var pixels=new int[side*side];
        int color=click?0xFFBD53:0x45E3CA;
        for(int y=-r;y<=r;y++)for(int x=-r;x<=r;x++){
            double d=Math.Abs(Math.Sqrt(x*x+y*y)*23/r-18);
            double alpha=Math.Clamp(3.85-d,0,1),t=Math.Clamp(2.25-d,0,1);
            if(alpha==0)continue;
            int Channel(int shift)=>(int)Math.Round(alpha*(22+(((color>>shift)&255)-22)*t));
            pixels[(y+r)*side+x+r]=((int)Math.Round(alpha*255)<<24)|(Channel(16)<<16)|(Channel(8)<<8)|Channel(0);
        }
        return pixels;
    }
    static void Render(nint h,int x,int y,int r,bool click){
        int size=r*2+1;
        var info=new BitmapHeader{size=40,width=size,height=-size,planes=1,bits=32};
        nint dc=CreateCompatibleDC(0),bitmap=0,prior=0;
        if(dc==0)throw DisplayError();
        try{
            bitmap=CreateDIBSection(dc,ref info,0,out var bits,0,0);
            if(bitmap==0||bits==0)throw DisplayError();
            var pixels=Pixels(r,click);
            Marshal.Copy(pixels,0,bits,pixels.Length);
            prior=SelectObject(dc,bitmap);
            if(prior==0||prior==-1)throw DisplayError();
            var origin=new Pair(0,0);var position=new Pair(x-r,y-r);var extent=new Pair(size,size);
            // BLENDFUNCTION { AC_SRC_OVER, 0, 255, AC_SRC_ALPHA }
            uint blend=0x01FF0000;
            if(!UpdateLayeredWindow(h,0,ref position,ref extent,dc,ref origin,0,ref blend,2))throw DisplayError();
        }finally{
            if(prior!=0&&prior!=-1)SelectObject(dc,prior);
            if(bitmap!=0)DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }
    const uint Topmost=0x8,Transparent=0x20,ToolWindow=0x80,Layered=0x80000,NoActivate=0x08000000,Popup=0x80000000;
    [StructLayout(LayoutKind.Sequential)]
    readonly struct Pair(int x,int y){public readonly int X=x,Y=y;}
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader {
        public int size,width,height;
        public ushort planes,bits;
        public int compression,bytes,xppm,yppm,colors,important;
    }
    [DllImport("user32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern nint CreateWindowExW(uint ex,string cls,string title,uint style,int x,int y,int width,int height,nint parent,nint menu,nint instance,nint parameter);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Pair pt);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint h,int command);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(nint h,nint dest,ref Pair pos,ref Pair size,nint source,ref Pair from,uint key,ref uint blend,uint flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc,ref BitmapHeader info,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc,nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);

    internal static void Check(Action<bool,string> check){
        check(!Active,"speech starts without a rehearsal indicator");
        using(var s=Begin(800)){
            Confirmed("@ТРЕК","one");
            RequireSelection("@ПОДЕЛИТЬСЯ","one");
            Confirmed("@ПОДЕЛИТЬСЯ","one");
            RequireSelection("@СТОРИС","one");
            bool refused=false;
            using(var resumed=Begin(400)){
                try{RequireSelection("@СТОРИС","one");}catch(IOException){refused=true;}
            }
            check(refused,"resuming after F8 cannot reuse a previous track selection");
            Before(-1700,51);
            using(var nested=Begin(500)){Before(600,400);}
            Before(-1701,50);
            bool stopped=false;
            try{Before(-1696,50);}catch(IOException){stopped=true;}
            check(stopped&&s.Points==0&&s.Clicks==0,"human takeover cancels a multi-hop rehearsal");
            var task=Show(0,0,true,0,()=>{},new CancellationToken(true));
            check(task.IsCanceled,"cancelled rehearsal does not paint or click");
        }
        check(!Active&&Show(0,0,true,0,()=>throw new InvalidOperationException(),default).IsCompletedSuccessfully,"no overlay in normal reading");
        foreach(var dpi in new uint[]{96,120,144,192,300}){
            int r=Radius(dpi),side=r*2+1,center=r*side+r;
            var a=Pixels(r,true);var b=Pixels(r,false);
            int lit=center+(int)Math.Round(18*r/23.0);
            check(a[center]==0&&b[center]==0&&a[center+r]==0&&(uint)a[lit]==0xFFFFBD53&&(uint)b[lit]==0xFF45E3CA,
                "transparent center and distinct rehearsal colors at DPI "+dpi);
        }
    }
}
static partial class ChromeDemo {
    static Task ShowLanding(Target target,bool click,CancellationToken token){
        if(!RehearsalSight.Active)return Task.CompletedTask;
        KeepMouse(target.Pt);
        var here=MouseAnchor();
        var window=target.Page.H;
        return RehearsalSight.Show(here.X,here.Y,click,window,()=>{
            KeepMouse(target.Pt);
            if(!FocusOk(window)||GetAncestor(WindowFromPoint(here),2)!=window)
                throw new IOException("Кнопка перекрыта. Проверь окно Chrome.");
        },token);
    }
}
