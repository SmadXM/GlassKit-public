using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GlassKit.Workspace;
internal sealed record Live(nint H,uint Pid,uint Thread,long Start,string Key,string App,string Caption,string Class,long Token,Layout Layout);
internal sealed class Windows : IDisposable
{
    internal const string Marker="GlassKit.Workspace.WindowId.v1";
    [StructLayout(LayoutKind.Sequential)] internal struct Pt {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] internal struct Rect {public int L,T,R,B;public readonly Box Box=>new(L,T,R,B);public Rect(Box b){L=b.L;T=b.T;R=b.R;B=b.B;}}
    [StructLayout(LayoutKind.Sequential)] internal struct Placement {public uint Len,Flags,Show;public Pt Min,Max;public Rect Normal;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] internal struct Info{public int Len;public Rect Full,Work;public uint Flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;}
    internal delegate bool EnumWnd(nint h,nint arg);internal delegate bool EnumMon(nint h,nint dc,nint rect,nint arg);
    [DllImport("kernel32")] internal static extern uint GetCurrentThreadId();
    [DllImport("user32")] internal static extern nint GetThreadDesktop(uint id);
    [DllImport("user32")] static extern bool EnumDesktopWindows(nint desktop,EnumWnd fn,nint arg);
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc,nint clip,EnumMon cb,nint data);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfoW(nint m,ref Info info);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32")] internal static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32")] static extern nint GetAncestor(nint h,uint flags);
    [DllImport("user32")] static extern nint GetWindow(nint h,uint cmd);
    [DllImport("user32")] static extern nint GetShellWindow();
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern bool IsHungAppWindow(nint h);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowTextW(nint h,StringBuilder s,int n);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassNameW(nint h,StringBuilder s,int n);
    [DllImport("user32",EntryPoint="GetWindowLongPtrW")] static extern nint GetLong(nint h,int n);
    [DllImport("user32")] internal static extern bool GetWindowPlacement(nint h,ref Placement v);
    [DllImport("user32")] internal static extern bool SetWindowPlacement(nint h,in Placement v);
    [DllImport("user32",CharSet=CharSet.Unicode)] internal static extern bool SetPropW(nint h,string name,nint value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint GetPropW(nint h,string name);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] internal static extern bool ShowWindowAsync(nint h,int show);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h,int key,out int v,int n);
    [DllImport("kernel32")] static extern nint OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32")] static extern bool GetProcessTimes(nint h,out long start,out long exit,out long kernel,out long user);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint h,uint flags,StringBuilder name,ref int length);

    [ComImport,Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktop{[PreserveSig]int IsWindowOnCurrentVirtualDesktop(nint h,[MarshalAs(UnmanagedType.Bool)]out bool current);}
    readonly nint desktop;readonly HashSet<nint>? fixtures;readonly IDesktop? vdm;
    internal bool FixtureOnly=>fixtures!=null&&GetThreadDesktop(GetCurrentThreadId())==desktop;
    internal Windows(HashSet<nint>? isolatedFixtures=null){
        desktop=GetThreadDesktop(GetCurrentThreadId());fixtures=isolatedFixtures;
        if(fixtures==null)try{
            var t=Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"),true)!;
            vdm=(IDesktop)Activator.CreateInstance(t)!;
        }catch(COMException){}
    }
    public void Dispose(){if(vdm!=null)Marshal.ReleaseComObject(vdm);}
    internal static Screen? Monitor(nint h){
        var m=new Info{Len=Marshal.SizeOf<Info>(),Device=""};if(!GetMonitorInfoW(h,ref m)||!m.Work.Box.Valid||!m.Full.Box.Valid)return null;
        return new(m.Device,m.Full.Box,m.Work.Box,(m.Flags&1)!=0);
    }
    internal static List<Screen> Screens(){var l=new List<Screen>();EnumDisplayMonitors(0,0,(h,_,_,_)=>{if(Monitor(h) is {} s)l.Add(s);return true;},0);return l;}
    internal static Screen? ScreenFor(nint h)=>h==0?Screens().FirstOrDefault(s=>s.Primary):Monitor(MonitorFromWindow(h,2));
    // Same borderless/exclusive fullscreen test as the normal eligible-window filter.
    internal static bool FullscreenForOverview(nint hwnd){
        if(hwnd==0||!IsWindowVisible(hwnd)||!GetWindowRect(hwnd,out var actual)||ScreenFor(hwnd) is not {} monitor)return false;
        var placement=StartPlacement();if(!GetWindowPlacement(hwnd,ref placement))return false;
        if(placement.Show is 2 or 6 or 7 or 11)return false;
        return actual.Box.Near(monitor.Full,3)&&(placement.Show!=3||(GetLong(hwnd,-16).ToInt64()&0x00C00000)==0);
    }
    internal static Placement StartPlacement()=>new(){Len=(uint)Marshal.SizeOf<Placement>()};
    internal List<Live> List(){
        List<Live> l=[];if(desktop==0||!EnumDesktopWindows(desktop,(h,_)=>{if(Read(h) is {} item)l.Add(item);return true;},0))return [];
        return l.OrderBy(i=>i.App,StringComparer.CurrentCultureIgnoreCase).ThenBy(i=>i.Caption,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    internal Live? Read(nint h)=>ReadCore(h,out _);
    // Diagnostic entry is restricted to the same explicitly owned private fixture HWNDs.
    internal Live? ReadForFixture(nint h,out string reason)
    {
        if(!FixtureOnly||fixtures==null||!fixtures.Contains(h))throw new InvalidOperationException("Not an allowlisted private HWND.");
        return ReadCore(h,out reason);
    }
    Live? ReadCore(nint h,out string reason){
        reason="null-or-not-fixture-allowlisted";if(h==0||fixtures!=null&&!fixtures.Contains(h))return null;
        reason="not-visible";if(!IsWindowVisible(h))return null;
        reason="not-top-level-root";if(GetAncestor(h,2)!=h)return null;
        reason="owned-window";if(GetWindow(h,4)!=0)return null;
        reason="hung";if(IsHungAppWindow(h))return null;
        uint tid=GetWindowThreadProcessId(h,out var pid);reason="missing-thread";if(tid==0)return null;
        reason="not-fixture-thread-desktop";if(fixtures!=null&&GetThreadDesktop(tid)!=desktop)return null;
        if(fixtures==null){
            reason="self-shell-or-virtual-desktop-api-unavailable";if(pid==Environment.ProcessId||h==GetShellWindow()||vdm==null)return null;
            reason="cloaked-or-dwm-unavailable";if(DwmGetWindowAttribute(h,14,out var cloaked,4)!=0||cloaked!=0)return null;
            reason="not-current-virtual-desktop";if(vdm.IsWindowOnCurrentVirtualDesktop(h,out bool current)<0||!current)return null;
        }
        long style=GetLong(h,-16).ToInt64(),ex=GetLong(h,-20).ToInt64();
        reason="child-tool-or-noactivate-window";if((style&0x40000000)!=0||(ex&(0x80|0x08000000))!=0)return null;
        var cls=new StringBuilder(160);reason="class-unavailable";if(GetClassNameW(h,cls,cls.Capacity)==0)return null;
        string cname=cls.ToString();reason="system-window-class";if(cname is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow" or "#32768")return null;
        var p=StartPlacement();reason="window-placement-unavailable";if(!GetWindowPlacement(h,ref p))return null;
        reason="window-rect-unavailable";if(!GetWindowRect(h,out var actual))return null;
        reason="monitor-unavailable";if(Monitor(MonitorFromWindow(h,2)) is not {} mon)return null;
        reason="normal-rect-invalid";if(!p.Normal.Box.Valid)return null;
        int state=p.Show switch{2 or 6 or 7 or 11=>2,3=>3,_=>1};
        reason="fullscreen";if(state!=2&&actual.Box.Near(mon.Full,3)&&(state!=3||(style&0x00C00000)==0))return null;
        var caption=new StringBuilder(257);reason="caption-unavailable";if(GetWindowTextW(h,caption,caption.Capacity)<=0)return null;
        nint proc=OpenProcess(0x1000,false,pid);reason="process-unavailable";if(proc==0)return null;
        try{
            int n=1024;var image=new StringBuilder(n);reason="process-image-unavailable";if(!QueryFullProcessImageNameW(proc,0,image,ref n))return null;
            reason="process-start-unavailable";if(!GetProcessTimes(proc,out long start,out _,out _,out _))return null;
            string key=image.ToString(),app=Path.GetFileName(key);reason="empty-image-or-system-surface";if(app.Length==0 || fixtures==null && (app.StartsWith("GlassKit.",StringComparison.OrdinalIgnoreCase)||app.ToLowerInvariant() is "shellexperiencehost.exe" or "startmenuexperiencehost.exe" or "searchhost.exe" or "textinputhost.exe" or "widgets.exe"))return null;
            var native=p.Normal.Box.Offset(mon.Work.L-mon.Full.L,mon.Work.T-mon.Full.T);
            reason="mapped-normal-rect-invalid";if(!native.Valid)return null;
            // A shared host without a per-window application ID is not a reliable grouping key.
            if(app.Equals("ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase))key+="|"+h.ToInt64();
            reason="eligible";
            return new(h,pid,tid,start,key,app,caption.ToString(),cname,(long)GetPropW(h,Marker),new(mon.Device,mon.Work,native,state,state==2&&(p.Flags&2)!=0));
        }finally{CloseHandle(proc);}
    }
    internal static bool Same(Live expected,Live now)=>expected.H==now.H&&expected.Thread==now.Thread&&expected.Pid==now.Pid&&expected.Start==now.Start&&expected.Key==now.Key&&expected.Class==now.Class&&
        (expected.Token!=0?expected.Token==now.Token:expected.Caption==now.Caption);
    internal Entry? Remember(Live selected){
        var now=Read(selected.H);if(now==null||!Same(selected,now))return null;
        long token=now.Token;
        if(token==0){
            token=Random.Shared.NextInt64(1,long.MaxValue);
            if(!SetPropW(now.H,Marker,(nint)token)||GetPropW(now.H,Marker)!=(nint)token)return null;
        }
        return new(token,now.App,now.Layout);
    }
    internal bool Place(Live selected,Layout target){
        var live=Read(selected.H);if(live==null||selected.Token<=0||!Same(selected,live))return false;
        var screen=Screens().FirstOrDefault(m=>m.Device==target.Device);
        if(screen==null||screen.Work!=target.Work)return false;
        var p=StartPlacement();if(!GetWindowPlacement(live.H,ref p))return false;
        p.Normal=new Rect(target.Normal.Offset(screen.Full.L-screen.Work.L,screen.Full.T-screen.Work.T));
        p.Flags=4u|(target.State==2&&target.RestoreMax?2u:0u);p.Show=(uint)target.State;
        p.Min=new(){X=-1,Y=-1};p.Max=new(){X=-1,Y=-1};return SetWindowPlacement(live.H,in p);
    }
    internal bool Focus(Live selected){
        var current=Read(selected.H);if(current==null||!Same(selected,current))return false;
        if(current.Layout.State==2)ShowWindowAsync(current.H,9);
        return SetForegroundWindow(current.H);
    }
}
