using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Studio;

// All rectangles below are physical screen pixels, including the window frame.
// Only sizes requested by WPF and the initial breathing room are in DIPs.
static class WindowFit {
    [StructLayout(LayoutKind.Sequential)]
    struct Box {
        public int X,Y,Right,Bottom;
        public readonly int Width=>Right-X;
        public readonly int Height=>Bottom-Y;
        public Box(int x,int y,int w,int h){X=x;Y=y;Right=x+w;Bottom=y+h;}
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo {public int Size;public Box Screen,Work;public uint Flags;}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")]static extern bool GetWindowRect(nint h,out Box bounds);
    [DllImport("user32.dll")]static extern uint GetDpiForWindow(nint h);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")]static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")]static extern bool IsIconic(nint h);

    static bool Work(nint handle,out Box work){
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        var monitor=MiniSkydive.MonitorFromWindow(handle,2);
        bool ok=monitor!=0&&GetMonitorInfo(monitor,ref info);
        work=info.Work;
        return ok&&work.Width>0&&work.Height>0;
    }
    static Box Constrain(Box work,Box frame,int margin){
        int w=Math.Min(Math.Max(1,frame.Width),work.Width);
        int h=Math.Min(Math.Max(1,frame.Height),work.Height);
        int mx=Math.Min(margin,(work.Width-w)/2);
        int my=Math.Min(margin,(work.Height-h)/2);
        int x=Math.Clamp(frame.X,work.X+mx,work.Right-w-mx);
        int y=Math.Clamp(frame.Y,work.Y+my,work.Bottom-h-my);
        return new Box(x,y,w,h);
    }
    static Box Opening(Box work,Box owner,double width,double height,double scale){
        int gap=(int)Math.Ceiling(12*scale);
        int w=Math.Min((int)Math.Round(width*scale),Math.Max(1,work.Width-gap*2));
        int h=Math.Min((int)Math.Round(height*scale),Math.Max(1,work.Height-gap*2));
        return Constrain(work,new Box(owner.X+(owner.Width-w)/2,owner.Y+(owner.Height-h)/2,w,h),gap);
    }

    public static void Attach(Window window){
        double width=window.Width,height=window.Height;
        double minWidth=window.MinWidth,minHeight=window.MinHeight;
        nint handle=0;
        HwndSource source=null;
        bool queued=false,dragging=false,closed=false,adjusting=false;
        void Fit(bool initial){
            if(closed||handle==0||dragging||adjusting||window.WindowState!=WindowState.Normal||
               window.WindowStyle==WindowStyle.None||IsZoomed(handle)||IsIconic(handle))return;
            var owner=initial&&window.Owner!=null?new WindowInteropHelper(window.Owner).Handle:0;
            var basis=owner==0?handle:owner;
            if(!Work(basis,out var work)||!GetWindowRect(handle,out var now))return;
            double scale=GetDpiForWindow(basis)/96.0;
            if(scale<=0)return;
            var anchor=owner!=0&&GetWindowRect(owner,out var parent)?parent:work;
            var target=initial?Opening(work,anchor,width,height,scale):Constrain(work,now,0);
            adjusting=true;
            try{
                double minW=Math.Min(minWidth,Math.Floor((work.Width-1)/scale));
                double minH=Math.Min(minHeight,Math.Floor((work.Height-1)/scale));
                if(initial){
                    minW=Math.Min(minW,Math.Floor(target.Width/scale));
                    minH=Math.Min(minH,Math.Floor(target.Height/scale));
                }
                window.MinWidth=Math.Max(0,minW);window.MinHeight=Math.Max(0,minH);
                if(!GetWindowRect(handle,out now))return;
                if(!initial)target=Constrain(work,now,0);
                if(!target.Equals(now))
                    SetWindowPos(handle,0,target.X,target.Y,target.Width,target.Height,0x0004|0x0010|0x0200);
            }finally{adjusting=false;}
        }
        void Schedule(){
            if(queued||closed||dragging||window.Dispatcher.HasShutdownStarted)return;
            queued=true;
            window.Dispatcher.InvokeAsync(()=>{queued=false;Fit(false);},DispatcherPriority.Loaded);
        }
        nint OnMessage(nint h,int msg,nint wp,nint lp,ref bool handled){
            switch(msg){
                case 0x0231: dragging=true;break; // WM_ENTERSIZEMOVE
                case 0x0232: dragging=false;Schedule();break;
                case 0x02E0: // WM_DPICHANGED: apply after WPF processes its suggested rectangle
                case 0x007E: // WM_DISPLAYCHANGE
                case 0x001A: // WM_SETTINGCHANGE (including taskbar/work area)
                    Schedule();break;
            }
            return 0;
        }
        window.SourceInitialized+=(_,_)=>{
            minWidth=window.MinWidth;minHeight=window.MinHeight;
            handle=new WindowInteropHelper(window).Handle;
            source=HwndSource.FromHwnd(handle);
            source?.AddHook(OnMessage);
            Fit(true);
        };
        window.Loaded+=(_,_)=>{Fit(true);Schedule();};
        window.StateChanged+=(_,_)=>Schedule();
        window.Closed+=(_,_)=>{
            closed=true;handle=0;
            if(source is {IsDisposed:false})source.RemoveHook(OnMessage);
        };
    }
    public static void Check(Window owner,Action<bool,string> check){
        static bool Inside(Box a,Box b)=>a.Width>0&&a.Height>0&&a.X>=b.X&&a.Y>=b.Y&&a.Right<=b.Right&&a.Bottom<=b.Bottom;
        var laptop=new Box(0,0,1920,1008);
        var shot=Opening(laptop,laptop,792,794,1.5);
        check(shot.Width==1188&&shot.Height==972&&shot.Y==18&&shot.Bottom==990,"150 percent laptop taskbar remains clear");
        int count=0;
        foreach(var area in new[]{laptop,new Box(-2560,-300,2496,1440),new Box(1920,56,1366,712),new Box(-1280,40,1280,680),new Box(0,-1080,1080,1032)})
        foreach(double scale in new[]{1,1.25,1.5,1.75,2,2.25})
        foreach(var dims in new[]{(792,794),(1220,845),(716,670),(756,814),(1020,770),(560,440)}){
            var parent=new Box(area.X-220,area.Y+40,area.Width+100,area.Height+300);
            var rect=Opening(area,parent,dims.Item1,dims.Item2,scale);
            var moved=Constrain(area,new Box(-720,-880,1640,1230),0);
            if(!Inside(rect,area)||!Inside(moved,area)||!Constrain(area,rect,0).Equals(rect))
                throw new InvalidOperationException("Window outside monitor work area");
            count++;
        }
        check(count==180,"window placements across DPI, negative coordinates and taskbars");
        var d=new Window{Owner=owner,Width=3300,Height=2600,MinHeight=420,MinWidth=500,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        Attach(d);
        try{
            d.Show();d.UpdateLayout();
            var h=new WindowInteropHelper(d).Handle;
            check(Work(new WindowInteropHelper(owner).Handle,out var actual)&&GetWindowRect(h,out var pos)&&Inside(pos,actual)&&
                d.WindowState==WindowState.Normal,"oversized WPF dialog fits owner monitor without maximizing");
        }finally{d.Close();}
    }
}
