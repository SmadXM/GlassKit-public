using System.Diagnostics;
using System.Windows.Interop;

namespace GlassKit.Dock;

// The shell guard survives a Dock crash, with or without a reservation. Nothing starts at logon.
static class Recovery
{
    [StructLayout(LayoutKind.Sequential)] struct Bar {
        public int Size;
        public nint Window;
        public uint Callback,Edge;
        public Rect Bounds;
        public nint State;
    }
    [DllImport("shell32")] static extern nuint SHAppBarMessage(uint message,ref Bar data);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern nint FindWindowW(string? cls,string? title);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int RegisterWindowMessageW(string message);
    [DllImport("user32",SetLastError=true)] static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,int flags);
    static StartupTrace? parentTrace,guardTrace;
    internal static void StartDiagnostics(){parentTrace=new StartupTrace("parent");}
    internal static void ParentStage(string stage,string? detail=null)=>parentTrace?.Step(stage,detail);
    internal static void ParentError(string stage,Exception error)=>parentTrace?.Error(stage,error);
    internal static void GuardError(Exception error)=>guardTrace?.Error("guard.exception",error);
    static void GuardStage(string stage,string? detail=null)=>guardTrace?.Step(stage,detail);
    static int GuardFailure(int code,string stage,string? detail=null){
        GuardStage(stage,$"exit={code} {detail}");return code;
    }
    const string ResizeName=@"Local\GlassKit.Resize.1";
    public static void Resize(){
        if(EventWaitHandle.TryOpenExisting(ResizeName,out var change))using(change)change.Set();
    }
    static bool Visible(nint hwnd,bool show,StartupTrace? trace=null,string stage="tray.visibility"){
        if(hwnd==0){trace?.Step(stage,"missing HWND");return false;}
        if(IsWindowVisible(hwnd)!=show){
            // Preserve location, activation and z-order. Never attach to Explorer's input queue.
            if(!SetWindowPos(hwnd,0,0,0,0,0,0x4017|(show?0x40:0x80))){trace?.Step(stage,$"SetWindowPos failed Win32={Marshal.GetLastWin32Error()} requestedVisible={show}");return false;}
            for(int i=0;i<25&&IsWindowVisible(hwnd)!=show;i++)Thread.Sleep(10);
        }
        bool confirmed=IsWindowVisible(hwnd)==show;
        if(!confirmed)trace?.Step(stage,$"visibility unconfirmed requestedVisible={show}");
        return confirmed;
    }
    const string StopName=@"Local\GlassKit.Restore.1";
    static string Backup{
        get{using var process=Process.GetCurrentProcess();return Path.Combine(SharedLook.Root,"taskbar-"+process.SessionId+".state");}
    }
    static Bar Shell()=>new(){Size=Marshal.SizeOf<Bar>(),Window=FindWindowW("Shell_TrayWnd",null)};
    static int Read(){
        var data=Shell();
        return data.Window==0?-1:(int)SHAppBarMessage(4,ref data);
    }
    static bool Set(int flags,StartupTrace? trace=null){
        var data=Shell();
        if(data.Window==0){trace?.Step("ABM_SETSTATE","tray missing");return false;}
        data.State=flags;nuint result=SHAppBarMessage(10,ref data);
        trace?.Step("ABM_SETSTATE",$"return={result} requested={flags}");
        for(int i=0;i<10;i++){
            int state=Read();
            if(state>=0&&(state&1)==(flags&1))return true;
            Thread.Sleep(35);
        }
        trace?.Step("ABM_SETSTATE.unconfirmed",$"requested={flags} observed={Read()}");
        return false;
    }
    static bool Restore(StartupTrace? trace=null){
        if(!File.Exists(Backup))return true;
        if(!int.TryParse(File.ReadAllText(Backup),out int saved)||saved is <0 or >3){trace?.Step("restore.invalid-snapshot");return false;}
        for(int i=0;i<24;i++){
            int state=Read();
            if(state>=0&&Visible(Shell().Window,true,trace,"restore.visibility")&&((state&1)==(saved&1)||Set(saved,trace))){
                File.Delete(Backup);trace?.Step("restore.confirmed",$"original={saved}");return true;
            }
            Thread.Sleep(180);
        }
        trace?.Step("restore.unconfirmed","snapshot retained");
        return false;
    }
    public static bool Emergency(){
        try{return RequestRestore();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){parentTrace?.Error("restore.exception",e);return false;}
    }
    static bool RequestRestore(){
        if(EventWaitHandle.TryOpenExisting(StopName,out var done)){
            using(done)done.Set();
            // The guard owns the reservation until it has removed it and restored Explorer.
            for(int i=0;i<100&&File.Exists(Backup);i++)Thread.Sleep(50);
            bool restored=!File.Exists(Backup);parentTrace?.Step("restore.signal.result",$"confirmed={restored}");return restored;
        }
        return Restore(parentTrace);
    }
    public static Process Begin(int height){
        string key=@"Local\GlassKit.Reserve."+Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,key);
        ParentStage("guard.request",$"key={key} height={height}");
        var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){
            UseShellExecute=false,ArgumentList={"--guard",Environment.ProcessId.ToString(),key,height.ToString()}
        })??throw new IOException("Не удалось создать процесс восстановления панели.");
        ParentStage("guard.spawned",$"child={p.Id}");
        var ack=GuardProtocol.Await(ready,p,2200);
        string detail=$"child={p.Id} state={ack.State} exit={ack.ExitCode?.ToString()??"n/a"} elapsed={ack.ElapsedMs}ms";
        ParentStage("guard.handshake",detail);
        if(ack.State!=GuardHandshakeState.Ready){
            bool restored=Emergency();
            ParentStage("guard.failure.restore",$"confirmed={restored}");
            p.Dispose();throw new IOException($"Windows не подтвердила замену панели задач ({detail}).");
        }
        return p;
    }
    public static int Watch(int owner,string key,int height){
        guardTrace=new StartupTrace("guard");
        GuardStage("guard.entry",$"owner={owner} height={height} key={key}");
        if((height!=0&&(height<64||height>80))||!EventWaitHandle.TryOpenExisting(key,out var ready))return GuardFailure(2,"guard.ready-event-or-height");
        using var signal=ready;
        using var dock=Process.GetProcessById(owner);
        if(dock.MainModule?.FileName!=Environment.ProcessPath||owner==Environment.ProcessId)return GuardFailure(2,"guard.owner-identity");
        using var marker=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\GlassKit.Guard."+Environment.ProcessId);
        using var quit=new EventWaitHandle(false,EventResetMode.ManualReset,StopName,out bool first);
        if(!first)return GuardFailure(2,"guard.exclusive-stop-event");
        if(!Restore(guardTrace))return GuardFailure(2,"guard.previous-restore");
        var monitor=Monitors()[0];
        var bounds=monitor.Full;
        nint tray=Shell().Window;
        if(tray==0||!IsWindowVisible(tray))return GuardFailure(3,"guard.initial-tray","missing or not visible");
        int original=Read();
        if(original is <0 or >3||dock.HasExited)return GuardFailure(3,"guard.initial-state",$"state={original} ownerExited={dock.HasExited}");
        GuardStage("guard.snapshot.begin",$"original={original}");
        return GuardProtocol.WithSnapshot(()=>{
            Directory.CreateDirectory(SharedLook.Root);
            var snapshot=Backup+".tmp";
            using(var file=new FileStream(snapshot,FileMode.Create,FileAccess.Write,FileShare.None)){
                file.WriteByte((byte)('0'+original));file.Flush(true);
            }
            File.Move(snapshot,Backup);
        },()=>{
        GuardStage("guard.snapshot.committed");
        GuardStage("guard.hwnd-source.begin");
        var ui=Dispatcher.CurrentDispatcher;
        using var host=new HwndSource(new HwndSourceParameters("GlassKit.AppBar"){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,Width=1,Height=1
        });
        GuardStage("guard.hwnd-source.ready");
        var bar=new Bar{Size=Marshal.SizeOf<Bar>(),Window=host.Handle,Callback=0x8060,Edge=3};
        bool registered=false,active=false,changing=false;
        nint hook=0;
        var recoveryTimer=new DispatcherTimer(DispatcherPriority.Background,ui){Interval=TimeSpan.FromMilliseconds(250)};
        int retries=0;
        var restart=RegisterWindowMessageW("TaskbarCreated");
        void Finish(){
            if(!ui.HasShutdownStarted&&!ui.HasShutdownFinished)ui.BeginInvokeShutdown(DispatcherPriority.Send);
        }
        bool ReleaseSpace(){
            if(!registered)return true;
            registered=false; // Ignore callbacks queued by ABM_REMOVE.
            if(SHAppBarMessage(1,ref bar)!=0)return true;
            GuardStage("ABM_REMOVE.failed","return=0");
            registered=true;
            return false;
        }
        bool ApplySpace(){
            if(height==0)return ReleaseSpace();
            if(!registered){
                registered=SHAppBarMessage(0,ref bar)!=0;
                if(!registered){GuardStage("ABM_NEW.failed","return=0");return false;}
            }
            int pixels=(int)Math.Ceiling(height*monitor.Scale);
            bar.Bounds=bounds with{T=bounds.B-pixels};
            if(SHAppBarMessage(2,ref bar)==0){GuardStage("ABM_QUERYPOS.failed","return=0");return false;}
            bar.Bounds=bar.Bounds with{T=bar.Bounds.B-pixels};
            if(SHAppBarMessage(3,ref bar)==0){GuardStage("ABM_SETPOS.failed","return=0");return false;}
            var r=bar.Bounds;
            bool positioned=SetWindowPos(host.Handle,0,r.L,r.T,r.Width,r.Height,0x14);
            if(!positioned)GuardStage("guard.appbar-position.failed",$"Win32={Marshal.GetLastWin32Error()}");
            return positioned;
        }
        EventProc observer=(_,evt,h,obj,child,_,_)=>{
            if(!active||h!=tray||obj!=0||child!=0)return;
            if(evt==0x8001)Reconnect();
            else if(IsWindowVisible(tray))SetWindowPos(tray,0,0,0,0,0,0x4097);
        };
        bool PrepareWindowsBar(){
            GuardStage("guard.prepare-tray");
            if(tray==0){GuardStage("guard.prepare-tray.missing");return false;}
            if(GetWindowThreadProcessId(tray,out int explorer)==0){GuardStage("guard.tray-thread.failed",$"Win32={Marshal.GetLastWin32Error()}");return false;}
            if(hook!=0)UnhookWinEvent(hook);
            hook=SetWinEventHook(0x8001,0x8002,0,observer,(uint)explorer,0,2);
            if(hook==0){GuardStage("guard.SetWinEventHook.failed",$"Win32={Marshal.GetLastWin32Error()}");return false;}
            if(!Set(original|1,guardTrace))return false;
            for(int i=0;i<10&&bounds.B-Monitors()[0].Area.B>5;i++)Thread.Sleep(35);
            return true;
        }
        // Only a shell recreation triggers these bounded retries. Keep the
        // original backup until the owner exits, including across Explorer restarts.
        void Reconnect(){
            active=false;
            retries=30;
            recoveryTimer.Start();
        }
        recoveryTimer.Tick+=(_,_)=>{
            if(quit.WaitOne(0)||dock.HasExited||--retries<0){recoveryTimer.Stop();Finish();return;}
            nint next=Shell().Window;
            if(next==0)return;
            if(next!=tray)registered=false; // New Explorer has no appbar registrations.
            tray=next;
            if(!PrepareWindowsBar())return;
            recoveryTimer.Stop();
            if(!ApplySpace()||!Visible(tray,false,guardTrace,"guard.reconnect.hide")){Finish();return;}
            active=true;
        };
        GuardStage("guard.register-events.begin");
        using var resize=new EventWaitHandle(false,EventResetMode.AutoReset,ResizeName);
        var sizes=ThreadPool.RegisterWaitForSingleObject(resize,(_,_)=>ui.BeginInvoke(()=>{
            var options=Options.Load();
            height=options.Bar.ReserveSpace?options.Size+options.Offset+6:0;
            if(!active)return;
            changing=true;
            try{if(!ApplySpace())Finish();}
            finally{changing=false;}
        }),null,-1,false);
        host.AddHook((nint h,int msg,nint a,nint b,ref bool handled)=>{
            if(active&&msg==restart&&restart!=0&&Shell().Window!=tray)Reconnect();
            if(active&&(msg==0x7e||msg==0x10||msg==0x11))Finish();
            if(active&&registered&&!changing&&msg==bar.Callback&&(a==0||a==1))ui.BeginInvoke(()=>{
                if(!active||!registered||changing)return;
                if(Shell().Window!=tray){Reconnect();return;}
                var current=Monitors().FirstOrDefault();
                if(current==null||current.Device!=monitor.Device||current.Scale!=monitor.Scale||
                    Read() is -1 or 0 or 2){Finish();return;}
                if(Math.Abs(current.Area.B-bar.Bounds.T)>2){
                    changing=true;
                    try{if(!ApplySpace())Finish();}
                    finally{changing=false;}
                }
            });
            return 0;
        });
        var waiter=ThreadPool.RegisterWaitForSingleObject(quit,(_,_)=>Finish(),null,-1,true);
        dock.EnableRaisingEvents=true;dock.Exited+=(_,_)=>Finish();
        try{
            GuardStage("guard.register-events.ready");
            if(dock.HasExited||quit.WaitOne(0))return GuardFailure(4,"guard.owner-stopped");
            if(!PrepareWindowsBar())return GuardFailure(4,"guard.prepare-tray.failed");
            GuardStage("guard.apply-space",$"height={height}");
            if(!ApplySpace())return GuardFailure(5,"guard.apply-space.failed");
            if(registered){
                for(int i=0;i<10&&Math.Abs(Monitors()[0].Area.B-bar.Bounds.T)>2;i++)Thread.Sleep(35);
                if(Math.Abs(Monitors()[0].Area.B-bar.Bounds.T)>2)return GuardFailure(8,"guard.reservation-unconfirmed");
            }
            // Explorer may show Shell_TrayWnd again while applying ABM_SETPOS.
            // Hide only after the work area settles, before signalling readiness.
            GuardStage("guard.hide.begin");
            if(dock.HasExited||quit.WaitOne(0))return GuardFailure(8,"guard.hide.owner-stopped");
            if(!Visible(tray,false,guardTrace,"guard.hide.visibility"))return GuardFailure(8,"guard.hide.failed");
            active=true;
            if(Shell().Window!=tray||IsWindowVisible(tray))return GuardFailure(8,"guard.hide-verification.failed");
            ready.Set();GuardStage("guard.ready");Dispatcher.Run();GuardStage("guard.loop.exit");return 0;
        }finally{
            active=false;recoveryTimer.Stop();waiter.Unregister(null);sizes.Unregister(null);
            if(hook!=0)UnhookWinEvent(hook);
            GC.KeepAlive(observer);
            ReleaseSpace();
        }
        },()=>{
            try{return Restore(guardTrace);}
            catch(Exception e){guardTrace?.Error("guard.snapshot.restore.exception",e);throw;}
        },ok=>GuardStage("guard.snapshot.restore",$"confirmed={ok}"));
    }
}
