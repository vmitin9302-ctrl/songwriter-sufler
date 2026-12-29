using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Studio;

// Physical screen pixels are shared by UI Automation, MonitorFromWindow and MiniSkydive.
internal static class MiniSkydive {
    [StructLayout(LayoutKind.Sequential)]
    struct Box { public int left,top,right,bottom; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info {
        public int size;
        public Box area,work;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string device;
    }
    delegate bool MonitorProc(nint monitor,nint hdc,nint rect,nint arg);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(nint hdc,nint clip,MonitorProc proc,nint arg);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(nint hMonitor,ref Info info);
    [DllImport("user32.dll")] internal static extern nint MonitorFromWindow(nint hwnd,uint flags);
    internal sealed record Display(long Handle,string Name,int X,int Y,int Width,int Height,bool Primary) {
        public override string ToString()=>$"Монитор {Name}    ·    {Width} × {Height}    ·    {X:+0;-0;0}, {Y:+0;-0;0}"+(Primary?"    ·    основной":"");
    }
    public static List<Display> Displays(){
        var result=new List<Display>();
        EnumDisplayMonitors(0,0,(m,_,_,_)=>{
            var info=new Info{size=Marshal.SizeOf<Info>()};
            if(GetMonitorInfo(m,ref info)){
                var b=info.area;
                result.Add(new Display((long)m,info.device.Replace(@"\\.\DISPLAY",""),b.left,b.top,b.right-b.left,b.bottom-b.top,(info.flags&1)!=0));
            }
            return true;
        },0);
        return result.OrderBy(x=>x.Name).ToList();
    }
    static string Engine=>Path.Combine(AppContext.BaseDirectory,"MiniSkydive");
    public static bool Installed=>File.Exists(Path.Combine(Engine,"python.exe"))&&File.Exists(Path.Combine(Engine,"pointer.py"));
    static Process Start(){
        if(!Installed)throw new IOException("Нет модуля MiniSkydive. Повтори установку Суфлёра 5.");
        var psi=new ProcessStartInfo(Path.Combine(Engine,"python.exe")){
            WorkingDirectory=Engine,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=Encoding.ASCII,StandardOutputEncoding=Encoding.ASCII
        };
        foreach(var arg in new[]{"-I","-B",Path.Combine(Engine,"pointer.py"),"--session"})
            psi.ArgumentList.Add(arg);
        psi.Environment.Remove("MINISKYDIVE_SIM_DISPLAYS");
        return Process.Start(psi)??throw new IOException("Не удалось запустить MiniSkydive.");
    }
    // Overlap interpreter startup with Chrome target discovery. Scope the pipe
    // to this async command, including any prerequisite navigation. No queued
    // coordinates or shared worker surviving the command.
    static readonly AsyncLocal<Session> current=new();
    public static IDisposable Prepare()=>current.Value=new Session(current.Value);
    public static Task AimAsync(int x,int y,CancellationToken token)=>
        SendPoint(FormattableString.Invariant($"{x} {y}"),token);
    public static Task AimFromAsync(int fromX,int fromY,int x,int y,CancellationToken token)=>
        SendPoint(FormattableString.Invariant($"{x} {y} {fromX} {fromY}"),token);
    static async Task SendPoint(string point,CancellationToken token){
        token.ThrowIfCancellationRequested();
        PresenterControl.Check();
        using var own=current.Value==null?Prepare():null;
        await current.Value.Move(point,token).ConfigureAwait(false);
    }
    sealed class Session(Session previous):IDisposable {
        readonly Task<Process> started=Task.Run(Start);
        int busy,closed;
        static void Abort(Process process){
            try{if(!process.HasExited)process.Kill();}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        }
        public async Task Move(string point,CancellationToken token){
            if(Volatile.Read(ref closed)!=0||Interlocked.Exchange(ref busy,1)!=0)
                throw new IOException("Наведение недоступно. Дождись завершения текущего движения.");
            using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
            timer.CancelAfter(TimeSpan.FromSeconds(5));
            var process=await started.WaitAsync(timer.Token).ConfigureAwait(false);
            using var cancel=timer.Token.Register(()=>Abort(process));
            try{
                timer.Token.ThrowIfCancellationRequested();
                PresenterControl.Check();
                timer.Token.ThrowIfCancellationRequested();
                await process.StandardInput.WriteLineAsync(point.AsMemory(),timer.Token).ConfigureAwait(false);
                var status=await process.StandardOutput.ReadLineAsync(timer.Token).ConfigureAwait(false);
                timer.Token.ThrowIfCancellationRequested();
                if(status!="0")throw new IOException(status switch {
                    "2"=>"Точка вне выбранного экрана. Проверь расположение окна Chrome.",
                    "3"=>"Наведение прервано. Отпусти мышь и оставь окно на выбранном экране.",
                    _=>"MiniSkydive не смог переместить указатель. Проверь доступ к рабочему столу."
                });
            }catch{
                Abort(process);
                timer.Token.ThrowIfCancellationRequested();
                throw;
            }
            Volatile.Write(ref busy,0);
        }
        public void Dispose(){
            if(Interlocked.Exchange(ref closed,1)!=0)return;
            if(current.Value==this)current.Value=previous;
            // The user can stop while Python is still starting. Don't block
            // the WPF dispatcher or leave a reader waiting for another point.
            _=started.ContinueWith(task=>{
                if(!task.IsCompletedSuccessfully){_=task.Exception;return;}
                using var process=task.Result;
                if(Volatile.Read(ref busy)!=0)Abort(process);
                try{process.StandardInput.Close();}catch(IOException){Abort(process);}
                process.StandardOutput.Close();
            },TaskScheduler.Default);
        }
    }
}
