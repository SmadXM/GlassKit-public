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
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,int flags);
    const string ResizeName=@"Local\GlassKit.Resize.1";
    public static void Resize(){
        if(EventWaitHandle.TryOpenExisting(ResizeName,out var change))using(change)change.Set();
    }
    static bool Visible(nint hwnd,bool show){
        if(hwnd==0)return false;
        if(IsWindowVisible(hwnd)!=show){
            // Preserve location, activation and z-order. Never attach to Explorer's input queue.
            if(!SetWindowPos(hwnd,0,0,0,0,0,0x4017|(show?0x40:0x80)))return false;
            for(int i=0;i<25&&IsWindowVisible(hwnd)!=show;i++)Thread.Sleep(10);
        }
        return IsWindowVisible(hwnd)==show;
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
    static bool Set(int flags){
        var data=Shell();
        if(data.Window==0)return false;
        data.State=flags;SHAppBarMessage(10,ref data);
        for(int i=0;i<10;i++){
            int state=Read();
            if(state>=0&&(state&1)==(flags&1))return true;
            Thread.Sleep(35);
        }
        return false;
    }
    static bool Restore(){
        if(!File.Exists(Backup))return true;
        if(!int.TryParse(File.ReadAllText(Backup),out int saved)||saved is <0 or >3)return false;
        for(int i=0;i<24;i++){
            int state=Read();
            if(state>=0&&Visible(Shell().Window,true)&&((state&1)==(saved&1)||Set(saved))){
                File.Delete(Backup);return true;
            }
            Thread.Sleep(180);
        }
        return false;
    }
    public static bool Emergency(){
        try{return RequestRestore();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }
    static bool RequestRestore(){
        if(EventWaitHandle.TryOpenExisting(StopName,out var done)){
            using(done)done.Set();
            // The guard owns the reservation until it has removed it and restored Explorer.
            for(int i=0;i<100&&File.Exists(Backup);i++)Thread.Sleep(50);
            return !File.Exists(Backup);
        }
        return Restore();
    }
    public static Process Begin(int height){
        string key=@"Local\GlassKit.Reserve."+Guid.NewGuid().ToString("N");
        using var ready=new EventWaitHandle(false,EventResetMode.ManualReset,key);
        var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){
            UseShellExecute=false,ArgumentList={"--guard",Environment.ProcessId.ToString(),key,height.ToString()}
        })!;
        long deadline=Environment.TickCount64+2200;
        while(!ready.WaitOne(40)&&!p.HasExited&&Environment.TickCount64<deadline){}
        if(!ready.WaitOne(0)||p.HasExited){
            Emergency();p.Dispose();throw new IOException("Windows не подтвердила замену панели задач.");
        }
        return p;
    }
    public static int Watch(int owner,string key,int height){
        if((height!=0&&(height<64||height>80))||!EventWaitHandle.TryOpenExisting(key,out var ready))return 2;
        using var signal=ready;
        using var dock=Process.GetProcessById(owner);
        if(dock.MainModule?.FileName!=Environment.ProcessPath||owner==Environment.ProcessId)return 2;
        using var marker=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\GlassKit.Guard."+Environment.ProcessId);
        using var quit=new EventWaitHandle(false,EventResetMode.ManualReset,StopName,out bool first);
        if(!first||!Restore())return 2;
        var monitor=Monitors()[0];
        var bounds=monitor.Full;
        nint tray=Shell().Window;
        if(tray==0||!IsWindowVisible(tray))return 3;
        int original=Read();
        if(original is <0 or >3||dock.HasExited)return 3;
        Directory.CreateDirectory(SharedLook.Root);
        var snapshot=Backup+".tmp";
        using(var file=new FileStream(snapshot,FileMode.Create,FileAccess.Write,FileShare.None)){
            file.WriteByte((byte)('0'+original));file.Flush(true);
        }
        File.Move(snapshot,Backup);
        var ui=Dispatcher.CurrentDispatcher;
        using var host=new HwndSource(new HwndSourceParameters("GlassKit.AppBar"){
            WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,Width=1,Height=1
        });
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
            registered=true;
            return false;
        }
        bool ApplySpace(){
            if(height==0)return ReleaseSpace();
            if(!registered){
                registered=SHAppBarMessage(0,ref bar)!=0;
                if(!registered)return false;
            }
            int pixels=(int)Math.Ceiling(height*monitor.Scale);
            bar.Bounds=bounds with{T=bounds.B-pixels};
            if(SHAppBarMessage(2,ref bar)==0)return false;
            bar.Bounds=bar.Bounds with{T=bar.Bounds.B-pixels};
            if(SHAppBarMessage(3,ref bar)==0)return false;
            var r=bar.Bounds;
            return SetWindowPos(host.Handle,0,r.L,r.T,r.Width,r.Height,0x14);
        }
        EventProc observer=(_,evt,h,obj,child,_,_)=>{
            if(!active||h!=tray||obj!=0||child!=0)return;
            if(evt==0x8001)Reconnect();
            else if(IsWindowVisible(tray))SetWindowPos(tray,0,0,0,0,0,0x4097);
        };
        bool PrepareWindowsBar(){
            if(tray==0||GetWindowThreadProcessId(tray,out int explorer)==0)return false;
            if(hook!=0)UnhookWinEvent(hook);
            hook=SetWinEventHook(0x8001,0x8002,0,observer,(uint)explorer,0,2);
            if(hook==0||!Set(original|1))return false;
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
            if(!ApplySpace()||!Visible(tray,false)){Finish();return;}
            active=true;
        };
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
            if(dock.HasExited||quit.WaitOne(0)||!PrepareWindowsBar())return 4;
            if(!ApplySpace())return 5;
            if(registered){
                for(int i=0;i<10&&Math.Abs(Monitors()[0].Area.B-bar.Bounds.T)>2;i++)Thread.Sleep(35);
                if(Math.Abs(Monitors()[0].Area.B-bar.Bounds.T)>2)return 8;
            }
            // Explorer may show Shell_TrayWnd again while applying ABM_SETPOS.
            // Hide only after the work area settles, before signalling readiness.
            if(dock.HasExited||quit.WaitOne(0)||!Visible(tray,false))return 8;
            active=true;
            if(Shell().Window!=tray||IsWindowVisible(tray))return 8;
            ready.Set();Dispatcher.Run();return 0;
        }finally{
            active=false;recoveryTimer.Stop();waiter.Unregister(null);sizes.Unregister(null);
            if(hook!=0)UnhookWinEvent(hook);
            GC.KeepAlive(observer);
            ReleaseSpace();
            Restore();
        }
    }
}
