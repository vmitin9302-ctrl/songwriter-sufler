using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Studio;

// One scoped HID input sink per presentation. No hooks, suppression, key codes,
// device identities or text are retained. The raw header is enough for keyboard
// activity. Absolute motion and button pairs injected by the app carry SKYD.
internal static class PresenterControl {
    const uint SKYD=0x534B5944,WM_INPUT=0xff,RID_INPUT=0x10000003;
    const int HeaderSize=24; // Windows x64 RAWINPUTHEADER
    [StructLayout(LayoutKind.Sequential)]
    struct Usage {public ushort page,usage;public uint flags;public nint target;}
    [StructLayout(LayoutKind.Explicit,Size=48)]
    struct Packet {
        [FieldOffset(0)] public uint kind;
        [FieldOffset(24)] public ushort mode;
        [FieldOffset(28)] public ushort buttons;
        [FieldOffset(36)] public int x;
        [FieldOffset(40)] public int y;
        [FieldOffset(44)] public uint extra;
    }
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterRawInputDevices([In] Usage[] devices,uint count,uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(nint arg,uint command,out Packet packet,ref uint size,uint header);
    static bool Register(nint window){
        uint flags=window==0?1u:0x100u; // RIDEV_REMOVE or RIDEV_INPUTSINK
        return RegisterRawInputDevices([new(){page=1,usage=2,flags=flags,target=window},
            new(){page=1,usage=6,flags=flags,target=window}],2,(uint)Marshal.SizeOf<Usage>());
    }
    static bool Human(Packet m)=>m.kind==1||m.kind==0&&m.extra!=SKYD&&
        (m.buttons!=0||m.x!=0||m.y!=0||(m.mode&1)!=0);
    static long revision,until;
    static int interval=950;
    static Lease current;
    static readonly object mutex=new();
    static readonly HashSet<CancellationTokenSource> watching=new();
    public static long Revision=>Interlocked.Read(ref revision);
    public static int QuietMs{
        get=>Volatile.Read(ref interval);
        set=>Volatile.Write(ref interval,Math.Clamp(value,500,2000));
    }
    public static bool Ready=>Environment.TickCount64>=Interlocked.Read(ref until);
    public const string PauseHint="Ручное управление. Продолжай читать, когда закончишь.";
    public static void Check(){
        if(!Ready)throw new IOException(PauseHint);
    }
    sealed class Listener(CancellationTokenSource item):IDisposable {
        public void Dispose(){lock(mutex)watching.Remove(item);}
    }
    public static IDisposable Watch(CancellationTokenSource action){
        lock(mutex)watching.Add(action);
        if(!Ready)action.Cancel();
        return new Listener(action);
    }
    static void AbortWatched(){
        CancellationTokenSource[] registered;
        lock(mutex){
            if(watching.Count==0)return;
            registered=watching.ToArray();
            watching.Clear();
        }
        foreach(var item in registered)
            try{item.Cancel();}catch(ObjectDisposedException){}
    }
    static void Signal(long now){
        Interlocked.Exchange(ref until,now+QuietMs);
        Interlocked.Increment(ref revision);
        AbortWatched();
    }
    sealed class Lease(HwndSource source,Action activity):IDisposable {
        long notifiedUntil;
        public nint Input(nint window,int msg,nint wp,nint lp,ref bool handled){
            if(msg!=WM_INPUT||current!=this)return 0;
            uint size=48;
            uint read=GetRawInputData(lp,RID_INPUT,out var packet,ref size,HeaderSize);
            // An incomplete report is a reason to yield, never to move.
            if(read!=uint.MaxValue&&read>=HeaderSize&&(packet.kind!=0||read>=48)&&!Human(packet))return 0;
            long now=Environment.TickCount64;
            Signal(now);
            // Avoid rerendering for every high-rate mouse packet.
            if(now>=notifiedUntil){notifiedUntil=now+80;activity?.Invoke();}
            return 0; // Leave the WPF input stream intact, including foreground cleanup.
        }
        public void Dispose(){
            if(current!=this)return;
            current=null;
            AbortWatched();
            Register(0);
            if(!source.IsDisposed)source.RemoveHook(Input);
            Interlocked.Exchange(ref until,0);
        }
    }
    public static IDisposable Begin(nint hwnd,Action activity=null){
        var source=HwndSource.FromHwnd(hwnd);
        if(current!=null||source==null||IntPtr.Size!=8||!Register(hwnd))
            throw new IOException("Не удалось включить приоритет ручного управления. Перезапусти показ.");
        var lease=new Lease(source,activity);
        try{source.AddHook(lease.Input);current=lease;return lease;}
        catch{Register(0);throw;}
    }

    internal static void Checks(Action<bool,string> check){
        int old=QuietMs;
        QuietMs=850;
        try{
            long now=Environment.TickCount64,stamp=Revision;
            using var during=new CancellationTokenSource();
            using var listener=Watch(during);
            void Sim(Packet packet){if(Human(packet))Signal(now);}
            Sim(new(){mode=1,x=2538,y=23,extra=SKYD});
            Sim(new(){buttons=1,extra=SKYD});Sim(new(){buttons=2,extra=SKYD});
            check(Marshal.SizeOf<Packet>()==48&&Revision==stamp&&!during.IsCancellationRequested,"MiniSkydive and paired clicks excluded from raw activity");
            Sim(new(){x=1});
            check(during.IsCancellationRequested&&Revision==stamp+1,"mixed 01 physical move cancels active pointer");
            Sim(new(){buttons=1});Sim(new(){buttons=2});
            check(Revision==stamp+3,"mixed 02 presenter click wins");
            Sim(new(){buttons=0x400});Sim(new(){buttons=0x800});
            check(Revision==stamp+5,"mixed 04 vertical and horizontal wheel");
            Sim(new(){kind=1});
            check(Revision==stamp+6,"mixed 06 keyboard activity needs no typed text");
            now+=200;
            for(int i=0;i<20;i++)Sim(new(){x=-1});
            check(Revision==stamp+26&&until==now+850,"mixed 12 repeated movement extends the exclusion period");
            using var immediate=new CancellationTokenSource();
            Interlocked.Exchange(ref until,Environment.TickCount64+850);
            using var interim=Watch(immediate);
            check(immediate.IsCancellationRequested,"mixed 13 gesture prevents starting another command");
            Interlocked.Exchange(ref until,0);
            check(Ready&&immediate.IsCancellationRequested,"quiet period does not replay pending work");
        }finally{QuietMs=old;Interlocked.Exchange(ref until,0);}
    }
}
