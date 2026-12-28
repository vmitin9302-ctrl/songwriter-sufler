using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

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
    internal record Display(long Handle,string Name,int X,int Y,int Width,int Height,bool Primary) {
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
    public static string Page=>Path.Combine(AppContext.BaseDirectory,"Rehearsal","Sufler-Rehearsal.html");
    public static bool Installed=>File.Exists(Path.Combine(Engine,"python.exe"))&&File.Exists(Path.Combine(Engine,"pointer.py"));
    public static async Task AimAsync(int x,int y,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(!Installed)throw new IOException("Нет модуля MiniSkydive. Повтори установку Суфлёра 4.");
        var psi=new ProcessStartInfo(Path.Combine(Engine,"python.exe")){WorkingDirectory=Engine,UseShellExecute=false,CreateNoWindow=true};
        foreach(var arg in new[]{"-I","-B",Path.Combine(Engine,"pointer.py"),x.ToString(CultureInfo.InvariantCulture),y.ToString(CultureInfo.InvariantCulture)})
            psi.ArgumentList.Add(arg);
        psi.Environment.Remove("MINISKYDIVE_SIM_DISPLAYS");
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromSeconds(5));
        using var process=Process.Start(psi)??throw new IOException("Не удалось запустить MiniSkydive.");
        using var cancel=timer.Token.Register(()=>{
            try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        });
        await process.WaitForExitAsync(timer.Token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0)throw new IOException(process.ExitCode switch {
            2=>"Точка вне выбранного экрана. Проверь расположение окна Chrome.",
            3=>"Наведение прервано. Отпусти мышь и оставь окно на выбранном экране.",
            _=>"MiniSkydive не смог переместить указатель. Проверь доступ к рабочему столу."
        });
    }
}
