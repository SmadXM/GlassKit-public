using GlassKit.Core;
using System.Text;

namespace GlassKit.Dock;

sealed partial class Dock
{
    DispatcherTimer? cornerTimer;
    readonly CornerGesture cornerGesture=new();
    CornerPlan? cornerPlan;
    Screen? cornerScreen;
    [StructLayout(LayoutKind.Sequential)] struct GuiState{
        public uint Size,Flags;
        public nint Active,Focus,Capture,MenuOwner,MoveSize,Caret;
        public Rect CaretRect;
    }
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint thread,ref GuiState state);
    [DllImport("user32",SetLastError=true)] static extern nint OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32",SetLastError=true)] static extern bool CloseDesktop(nint desktop);
    [DllImport("user32")] static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder buffer,int bytes,out int need);

    internal static CornerLocation LocateCorner(Point p,Rect screen,double scale){
        if(!screen.Contains(p)||screen.Width<12||screen.Height<12)return CornerLocation.Outside;
        int n=Math.Clamp((int)Math.Ceiling(3*scale),2,8);
        bool l=p.X<screen.L+n,r=p.X>=screen.R-n,t=p.Y<screen.T+n,b=p.Y>=screen.B-n;
        return l&&t?CornerLocation.TopLeft:r&&t?CornerLocation.TopRight:l&&b?CornerLocation.BottomLeft:r&&b?CornerLocation.BottomRight:CornerLocation.Outside;
    }
    internal static bool IsSecureProcess(string? process)=>process==null||new[]{"consent.exe","logonui.exe","lockapp.exe","credentialuibroker.exe","winlogon.exe"}
        .Contains(process,StringComparer.OrdinalIgnoreCase);
    static string? DesktopName(nint desktop){
        if(desktop==0)return null;
        var name=new StringBuilder(160);
        return GetUserObjectInformationW(desktop,2,name,name.Capacity*2,out _)&&name.Length>0?name.ToString():null;
    }
    // Access only desktop identity; never read secure-desktop windows or interact with them.
    static bool InputDesktopMatches(){
        nint input=OpenInputDesktop(0,false,1); // DESKTOP_READOBJECTS
        if(input==0)return false;
        try{
            var expected=DesktopName(GetThreadDesktop((uint)GetCurrentThreadId()));
            return expected!=null&&expected.Equals(DesktopName(input),StringComparison.OrdinalIgnoreCase);
        }finally{CloseDesktop(input);}
    }
    static bool PressedKey(int key)=>GetAsyncKeyState(key)<0;
    static CornerKeys CornerModifiers()=>(PressedKey(16)?CornerKeys.Shift:CornerKeys.None)|
        (PressedKey(17)?CornerKeys.Control:CornerKeys.None)|(PressedKey(18)?CornerKeys.Alt:CornerKeys.None)|
        (PressedKey(91)||PressedKey(92)?CornerKeys.Windows:CornerKeys.None);
    static bool MouseHeld()=>PressedKey(1)||PressedKey(2)||PressedKey(4)||PressedKey(5)||PressedKey(6);
    internal static bool GuiBusy(bool observed,uint flags,nint capture,nint menu,nint move)=>
        !observed||(flags&0x1e)!=0||capture!=0||menu!=0||move!=0;
    static bool ForegroundGuiBusy(int thread){
        GuiState g=new(){Size=(uint)Marshal.SizeOf<GuiState>()};
        return GuiBusy(GetGUIThreadInfo((uint)thread,ref g),g.Flags,g.Capture,g.MenuOwner,g.MoveSize);
    }
    // Consult the high-order down bit only at a native chord dispatch; no key logging.
    static bool OtherKeyHeld(){
        for(int vk=8;vk<=254;vk++)if(PressedKey(vk))return true;
        return false;
    }
    internal static bool CornerAllowedPolicy(bool eligible,bool fullscreen,bool blocked,bool mouse,bool inputDesktop,bool secureProcess)=>
        eligible&&!fullscreen&&!blocked&&!mouse&&inputDesktop&&!secureProcess;
    bool CornersAllowed(){
        if(disposed||monitor==null||hiding||!InputDesktopMatches())return false;
        var h=GetForegroundWindow();
        int thread=GetWindowThreadProcessId(h,out int pid);
        if(h==0||thread==0)return false;
        bool blocked=Pressed>=0||drag>=0||GetCapture()!=0||ForegroundGuiBusy(thread)||open!=null||PreviewBlocked()||macBar?.MenuOpen==true||
            IsWindowVisible(CenterLink.FindWindowW(null,"Glass Dock · Настройки"));
        return CornerAllowedPolicy(true,full||Fullscreen(monitor),blocked,MouseHeld(),true,IsSecureProcess(ImageName(pid)));
    }
    void SyncCorners(){
        var requested=(local.Bar.Corners??new()).Checked();
        if(disposed||full||!requested.Watches()){StopCorners();return;}
        if(cornerPlan==requested&&cornerScreen?.Full==monitor.Full&&cornerScreen?.Scale==monitor.Scale&&cornerScreen?.Device==monitor.Device&&cornerTimer?.IsEnabled==true)return;
        cornerGesture.Reset(requireExit:true);
        cornerPlan=requested;cornerScreen=monitor;
        if(cornerTimer==null){
            cornerTimer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(100)};
            cornerTimer.Tick+=CornerTick;
        }
        // If pointer already outside all four corners, no unnecessary first-entry penalty.
        if(GetCursorPos(out var cursor)&&LocateCorner(cursor,monitor.Full,monitor.Scale)==CornerLocation.Outside)cornerGesture.Reset();
        cornerTimer.Start();
    }
    void StopCorners(){
        cornerTimer?.Stop();cornerPlan=null;cornerScreen=null;cornerGesture.Reset(requireExit:true);
    }
    void DisposeCorners(){
        StopCorners();
        if(cornerTimer!=null){cornerTimer.Tick-=CornerTick;cornerTimer=null;}
    }
    internal static bool NativeCornerRoute(CornerAction action,bool launcherEnabled)=>
        action is CornerAction.TaskView or CornerAction.Desktop or CornerAction.Notifications||action==CornerAction.Launcher&&!launcherEnabled;
    void CornerTick(object? sender,EventArgs args){
        if(disposed||cornerPlan is not {} plan||cornerScreen is not {} screen||!GetCursorPos(out var at)){
            cornerGesture.Reset(requireExit:true);return;
        }
        var where=LocateCorner(at,screen.Full,screen.Scale);
        if(where==CornerLocation.Outside){cornerGesture.Reset();return;}
        bool safe=CornersAllowed();
        bool native=NativeCornerRoute(plan.At(where).Action,searchConfig.Enabled);
        var action=cornerGesture.Step(plan,where,CornerModifiers(),safe,native,Environment.TickCount64);
        if(action is not {} fire||!GetCursorPos(out var latest)||LocateCorner(latest,screen.Full,screen.Scale)!=where||!CornersAllowed())return;
        if(native?OtherKeyHeld():CornerModifiers()!=plan.At(where).Required)return;
        ExecuteCorner(fire,latest.X);
    }
    void ExecuteCorner(CornerAction action,int x){
        switch(action){
            case CornerAction.Launcher:ToggleLauncher();break;
            case CornerAction.ControlCenter:
                if(macBar?.InvokeCornerStatus(5)!=true)SystemAction(5,x);break;
            case CornerAction.Notifications:
                if(macBar?.InvokeCornerStatus(9)!=true)SystemAction(9,x);break;
            case CornerAction.TaskView:ShellKeys.Windows(0x09);break;
            case CornerAction.Desktop:ShellKeys.Windows('D');break;
            case CornerAction.Capture:
                if(!Search.CaptureLink.Open())System.Windows.MessageBox.Show("Не удалось открыть «Ножницы» Windows. Проверьте, что приложение установлено.","Glass Capture");
                break;
        }
    }

    // Offline tests: real hit/dwell/suppression policy. No input desktop calls, no SendInput,
    // shell launch, global hooks or windows on the user's actual desktop.
    internal static int ReviewCorners(string directory){
        Directory.CreateDirectory(directory);
        var log=new List<string>();bool ok=true;
        void Check(string title,bool result){ok&=result;log.Add((result?"PASS ":"FAIL ")+title);}
        var all=new CornerPlan(true,500,new(CornerAction.Launcher),new(CornerAction.ControlCenter,CornerModifier.Shift),
            new(CornerAction.Notifications),new(CornerAction.TaskView,CornerModifier.Control));
        Check("fresh profile disabled / no active bindings",!new CornerPlan().Watches()&&!new CornerPlan(true).Watches());
        Check("Mac and Windows independent shared contract",all.Watches()&&new BarPlan(MacMode:false,Corners:all).Corners==all&&new BarPlan(MacMode:true,Corners:all).Corners==all);
        var broken=all with{DwellMs=-1,TopLeft=new((CornerAction)99),BottomRight=new(CornerAction.TaskView,(CornerModifier)99)};
        Check("invalid action or modifier disables binding; malformed dwell normalized safely",broken.Checked().TopLeft==default&&broken.Checked().BottomRight==default&&broken.Checked().DwellMs==500);
        var r=new Rect(-1920,-40,0,1040);
        Check("negative monitor origin / all four physical corners",LocateCorner(new(-1920,-40),r,1)==CornerLocation.TopLeft&&
            LocateCorner(new(-1,-40),r,1)==CornerLocation.TopRight&&LocateCorner(new(-1920,1039),r,1)==CornerLocation.BottomLeft&&LocateCorner(new(-1,1039),r,1)==CornerLocation.BottomRight);
        Check("outside exclusive edges, 175 percent scale, and normal edges are not corners",
            LocateCorner(new(0,1039),r,1.75)==CornerLocation.Outside&&LocateCorner(new(-1915,-35),r,1.75)==CornerLocation.TopLeft&&
            LocateCorner(new(-1914,-35),r,1.75)==CornerLocation.Outside&&LocateCorner(new(-500,-40),r,1.75)==CornerLocation.Outside);
        var g=new CornerGesture();
        CornerAction? Step(int t,CornerLocation c=CornerLocation.TopLeft,CornerKeys k=CornerKeys.None,bool safe=true,bool native=false,CornerPlan? plan=null)=>
            g.Step(plan??all,c,k,safe,native,t);
        Check("arrival and incomplete dwell do not trigger",Step(0)==null&&Step(499)==null);
        Check("500ms dwell triggers exactly once",Step(500)==CornerAction.Launcher&&Step(501)==null&&Step(3000)==null);
        Check("exit and re-entry establish new dwell",Step(3100,CornerLocation.Outside)==null&&Step(3200)==null&&Step(3700)==CornerAction.Launcher);
        g.Reset();Check("selected modifier exact; additional keys cancel dwell",Step(0,CornerLocation.TopRight)==null&&
            Step(100,CornerLocation.TopRight,CornerKeys.Shift)==null&&Step(400,CornerLocation.TopRight,CornerKeys.Shift|CornerKeys.Control)==null&&
            Step(500,CornerLocation.TopRight,CornerKeys.Shift)==null&&Step(999,CornerLocation.TopRight,CornerKeys.Shift)==null&&
            Step(1000,CornerLocation.TopRight,CornerKeys.Shift)==CornerAction.ControlCenter);
        g.Reset();Check("Windows modifier never arms unmodified actions",Step(0,k:CornerKeys.Windows)==null&&Step(900,k:CornerKeys.Windows)==null&&Step(901)==null);
        g.Reset();Check("unsafe entry remains latched after popup, drag or secure desktop leaves",Step(0,safe:false)==null&&Step(800)==null&&
            Step(900,CornerLocation.Outside)==null&&Step(1000)==null&&Step(1500)==CornerAction.Launcher);
        g.Reset();Check("unsafe interruption during dwell cannot fire after recovery until exit",Step(0)==null&&Step(300,safe:false)==null&&Step(800)==null);
        g.Reset(requireExit:true);Check("enabling or returning from fullscreen inside a corner requires exit",Step(0)==null&&Step(900)==null&&
            Step(1000,CornerLocation.Outside)==null&&Step(1100)==null&&Step(1600)==CornerAction.Launcher);
        g.Reset();Check("moving straight to a distinct corner restarts dwell and selects correct action",Step(0)==null&&Step(480,CornerLocation.BottomLeft)==null&&
            Step(979,CornerLocation.BottomLeft)==null&&Step(980,CornerLocation.BottomLeft)==CornerAction.Notifications);
        g.Reset();Check("native Task View waits for modifier release without emitting synthetic action while held",Step(0,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&
            Step(500,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&Step(600,CornerLocation.BottomRight,CornerKeys.None,native:true)==CornerAction.TaskView&&Step(900,CornerLocation.BottomRight,CornerKeys.None,native:true)==null);
        g.Reset();Check("native release timeout cannot fire stale action",Step(0,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&
            Step(500,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&Step(2601,CornerLocation.BottomRight,CornerKeys.None,native:true)==null);
        g.Reset();Check("native release cancels if another modifier appears",Step(0,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&
            Step(500,CornerLocation.BottomRight,CornerKeys.Control,native:true)==null&&Step(600,CornerLocation.BottomRight,CornerKeys.Alt,native:true)==null&&
            Step(800,CornerLocation.BottomRight,CornerKeys.None,native:true)==null);
        g.Reset();Check("400 and 600 ms options independent",Step(0,plan:all with{DwellMs=400})==null&&Step(399,plan:all with{DwellMs=400})==null&&
            Step(400,plan:all with{DwellMs=400})==CornerAction.Launcher);
        g.Reset();Check("long dwell requires full 600 ms",Step(0,plan:all with{DwellMs=600})==null&&Step(599,plan:all with{DwellMs=600})==null&&
            Step(600,plan:all with{DwellMs=600})==CornerAction.Launcher);
        g.Reset();Check("disabled plan cannot emit regardless of time",Step(0,plan:all with{Enabled=false})==null&&Step(900,plan:all with{Enabled=false})==null);
        Check("secure foreground denylist case insensitive and unknown fails closed",IsSecureProcess("CONSENT.EXE")&&IsSecureProcess("LockApp.exe")&&IsSecureProcess(null)&&!IsSecureProcess("explorer.exe"));
        Check("all six safety conditions are fail-closed",CornerAllowedPolicy(true,false,false,false,true,false)&&
            !CornerAllowedPolicy(false,false,false,false,true,false)&&!CornerAllowedPolicy(true,true,false,false,true,false)&&
            !CornerAllowedPolicy(true,false,true,false,true,false)&&!CornerAllowedPolicy(true,false,false,true,true,false)&&
            !CornerAllowedPolicy(true,false,false,false,false,false)&&!CornerAllowedPolicy(true,false,false,false,true,true));
        Check("GUI thread menu, move-size or capture blocks native corner action even if pointer buttons are released",
            !GuiBusy(true,0,0,0,0)&&GuiBusy(false,0,0,0,0)&&GuiBusy(true,2,0,0,0)&&GuiBusy(true,4,0,0,0)&&GuiBusy(true,16,0,0,0)&&
            GuiBusy(true,0,42,0,0)&&GuiBusy(true,0,0,42,0)&&GuiBusy(true,0,0,0,42));
        Check("native shortcut routes defer modifiers, genuine direct Glass modules do not",
            NativeCornerRoute(CornerAction.TaskView,true)&&NativeCornerRoute(CornerAction.Desktop,true)&&NativeCornerRoute(CornerAction.Launcher,false)&&
            NativeCornerRoute(CornerAction.Notifications,true)&&!NativeCornerRoute(CornerAction.Launcher,true)&&!NativeCornerRoute(CornerAction.ControlCenter,true)&&!NativeCornerRoute(CornerAction.Capture,true));
        g.Reset();var modifiedNotice=all with{BottomLeft=new(CornerAction.Notifications,CornerModifier.Alt)};
        Check("modified Notifications waits for release so native Windows fallback never collides with held Alt",
            Step(0,CornerLocation.BottomLeft,CornerKeys.Alt,native:true,plan:modifiedNotice)==null&&
            Step(500,CornerLocation.BottomLeft,CornerKeys.Alt,native:true,plan:modifiedNotice)==null&&
            Step(501,CornerLocation.BottomLeft,CornerKeys.None,native:true,plan:modifiedNotice)==CornerAction.Notifications);
        g.Reset();Check("Capture is an explicit opt-in route; gesture only emits a launch intent, never captures",Step(0,plan:all with{TopLeft=new(CornerAction.Capture)})==null&&
            Step(500,plan:all with{TopLeft=new(CornerAction.Capture)})==CornerAction.Capture&&Step(501,plan:all with{TopLeft=new(CornerAction.Capture)})==null);
        log.Add("LIMIT: no real input-desktop switch, UAC, driver, native key command or GUI action in this fixture.");
        log.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(directory,"Corners.txt"),log);
        return ok?0:6;
    }
}
