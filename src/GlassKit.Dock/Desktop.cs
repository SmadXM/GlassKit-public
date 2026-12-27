global using GlassKit.Core;
global using GlassKit.Rendering.Interop;
global using System.Windows.Threading;
global using Microsoft.Win32;
global using static GlassKit.Dock.Desktop;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace GlassKit.Dock;

record Pin(string Key,string Name,string Launch);
enum WindowPresence { Open, Active, Minimized, Unavailable }
enum WinSwitch { None, Activate, Restore, Minimize }
internal readonly record struct TaskForegroundStamp(nint Window,int Pid,int Thread)
{
    internal static TaskForegroundStamp Capture(nint raw){
        var target=Desktop.NormalizeAppWindow(raw);
        if(target==0)return default;
        int thread=Desktop.GetWindowThreadProcessId(target,out int pid);
        return thread!=0&&pid>0&&Desktop.IsWindowVisible(target)&&!Desktop.IsIconic(target)
            ?new(target,pid,thread):default;
    }
    internal bool Identifies(WindowInfo target)=>Window==target.Handle&&Window!=0&&Pid==target.Pid&&Thread!=0&&
        (target.OwnerThread==0||Thread==target.OwnerThread);
    internal bool Matches(WindowInfo target)=>Identifies(target)&&Current==target.Handle;
    internal nint Current{
        get{
            if(Window==0||Thread==0||Pid<=0)return 0;
            return Desktop.GetWindowThreadProcessId(Window,out int pid)==Thread&&pid==Pid&&
                Desktop.IsWindowVisible(Window)&&!Desktop.IsIconic(Window)?Window:0;
        }
    }
}
struct WindowPressSnapshot
{
    private nint beforeActivation;
    private long observed;
    public void Observe(nint active,long time){beforeActivation=active;observed=time;}
    public nint Consume(nint activeAtDown,nint dock,long time,TaskForegroundStamp previousTask=default,Func<nint,bool>? ownsChrome=null){
        bool Own(nint window)=>window!=0&&(window==dock||ownsChrome?.Invoke(window)==true);
        // A genuine foreground change to another application supersedes an old
        // sample. Only the exact Dock/its transient chrome may borrow the last
        // observed real task, never an unrelated foreground or unknown HWND.
        nint result=beforeActivation!=0&&time>=observed&&time-observed<=250&&
            (Own(activeAtDown)||activeAtDown==0)?beforeActivation:activeAtDown;
        beforeActivation=0;
        return Own(result)?previousTask.Current:Desktop.NormalizeAppWindow(result);
    }
}
record WindowInfo(nint Handle,int Pid,string Title,string Path,int OwnerThread=0,WindowPresence Presence=WindowPresence.Open)
{
    public (nint,int,int) Identity=>(Handle,Pid,OwnerThread);
}
record Tile(Pin App,WindowInfo[] Windows,bool Pinned,KeyboardChoice[]? Layouts=null,Control[]? TrayActions=null);
record Screen(string Device,Rect Area,Rect Full,double Scale);
[StructLayout(LayoutKind.Sequential)] record struct Point(int X,int Y);
[StructLayout(LayoutKind.Sequential)] record struct Rect(int L,int T,int R,int B)
{
    public int Width=>R-L;
    public int Height=>B-T;
    public bool Contains(Point p)=>p.X>=L&&p.X<R&&p.Y>=T&&p.Y<B;
}
static class Desktop
{
    internal delegate bool Visit(nint hwnd,nint param);
    delegate bool MonitorProc(nint h,nint dc,nint rect,nint arg);
    internal delegate void EventProc(nint hook,uint evt,nint h,int obj,int child,uint thread,uint ms);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct MonitorInfo{
        public int Size;
        public Rect Full,Area;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
    }
    [DllImport("user32")] static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorProc fn,nint arg);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint h,ref MonitorInfo info);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint h,int type,out uint x,out uint y);
    [DllImport("user32",SetLastError=true)] internal static extern nint SetWinEventHook(uint first,uint last,nint module,EventProc fn,uint pid,uint tid,uint flags);
    [DllImport("user32",SetLastError=true)] internal static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] internal static extern bool GetWindowRect(nint h,out Rect r);
    [DllImport("user32")] internal static extern nint WindowFromPoint(Point p);
    [DllImport("user32")] internal static extern bool GetCursorPos(out Point pt);
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] internal static extern bool IsIconic(nint h);
    [DllImport("user32")] internal static extern bool ShowWindowAsync(nint h,int command);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] internal static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern nint GetWindow(nint h,int cmd);
    internal readonly record struct OwnerInfo(nint Owner,int Pid,bool Visible,bool AppWindow);
    internal static nint NormalizeAppWindow(nint foreground)=>SelectTaskOwner(foreground,ReadOwner);
    static OwnerInfo ReadOwner(nint window){
        if(GetWindowThreadProcessId(window,out int pid)==0)return default;
        const int GwOwner=4,WsExAppWindow=0x00040000;
        return new(GetWindow(window,GwOwner),pid,IsWindowVisible(window),
            (GetWindowLongW(window,-20)&WsExAppWindow)!=0);
    }
    internal static nint SelectTaskOwner(nint foreground,Func<nint,OwnerInfo> read){
        if(foreground==0)return 0;
        var source=read(foreground);
        if(source.Pid<=0||!source.Visible||source.AppWindow)return foreground;
        nint next=source.Owner;
        // A visible owned APPWINDOW is an independent task. Stop at the
        // nearest one; a root-owner query would skip that task boundary.
        for(int hops=0;hops<16&&next!=0&&next!=foreground;hops++){
            var item=read(next);
            if(item.Pid!=source.Pid||!item.Visible)return foreground;
            if(item.AppWindow||item.Owner==0)return next;
            if(item.Owner==next)return foreground;
            next=item.Owner;
        }
        // Uncertain, destroyed or cyclic owner chains must not minimize
        // a different window.
        return foreground;
    }
    [DllImport("user32")] static extern int GetWindowLongW(nint h,int index);
    [DllImport("user32")] internal static extern bool PostMessageW(nint h,int msg,nint a,nint b);
    [DllImport("user32")] internal static extern bool PostThreadMessageW(int thread,int msg,nint a,nint b);
    [DllImport("kernel32")] internal static extern int GetCurrentThreadId();
    [DllImport("user32")] internal static extern void PostQuitMessage(int code);
    [DllImport("user32")] static extern bool EnumChildWindows(nint h,Visit fn,nint p);
    [DllImport("user32")] static extern bool EnumWindows(Visit fn,nint p);
    [DllImport("user32",SetLastError=true)] internal static extern int GetWindowThreadProcessId(nint h,out int pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowTextW(nint h,StringBuilder name,int n);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassNameW(nint h,StringBuilder name,int n);
    [DllImport("user32")] internal static extern bool SystemParametersInfoW(int action,int a,out int enabled,int flags);
    [DllImport("user32")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32")] static extern SafeProcessHandle OpenProcess(int access,bool inherit,int id);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(SafeProcessHandle h,int flags,StringBuilder name,ref int length);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern int GetApplicationUserModelId(SafeProcessHandle h,ref int size,StringBuilder name);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h,int id,out int value,int size);
    [DllImport("user32")] internal static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] static extern nint CopyIcon(nint icon);
    [DllImport("user32")] static extern nint GetClassLongPtrW(nint h,int index);
    [DllImport("user32")] static extern nint SendMessageTimeoutW(nint h,uint m,nint a,nint b,int flags,int ms,out nint reply);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint PrivateExtractIconsW(string path,int index,int w,int h,out nint icon,out uint id,uint count,uint flags);
    [DllImport("shell32",CharSet=CharSet.Unicode)] static extern int SHParseDisplayName(string name,nint ctx,out nint pidl,uint attr,nint attrs);
    [DllImport("shell32")] static extern nint SHGetFileInfoW(nint pidl,uint attrs,nint result,int size,uint flags);

    internal static Screen[] Monitors(){
        var screens=new List<Screen>();
        EnumDisplayMonitors(0,0,(h,dc,r,p)=>{
            MonitorInfo m=new(){Size=Marshal.SizeOf<MonitorInfo>(),Name=""};
            if(GetMonitorInfoW(h,ref m)){
                GetDpiForMonitor(h,0,out uint dpi,out _);
                screens.Insert((m.Flags&1)!=0?0:screens.Count,new(m.Name,m.Area,m.Full,dpi>0?dpi/96d:1));
            }
            return true;
        },0);
        return screens.ToArray();
    }
    internal static string? ImageName(int pid){
        using var proc=OpenProcess(0x1000,false,pid);
        int length=1024;var path=new StringBuilder(length);
        return !proc.IsInvalid&&QueryFullProcessImageNameW(proc,0,path,ref length)?Path.GetFileName(path.ToString()):null;
    }
    static bool IsSettings(int pid)=>ImageName(pid)=="SystemSettings.exe";
    internal static bool ShellSurface(nint h){
        if(h==0)return false;
        GetWindowThreadProcessId(h,out int pid);
        var cls=new StringBuilder(128);GetClassNameW(h,cls,128);
        return cls.ToString() is "Shell_TrayWnd" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" ||
            ImageName(pid) is "StartMenuExperienceHost.exe" or "SearchHost.exe" or "ShellExperienceHost.exe" or "ShellHost.exe";
    }
    [DllImport("user32")] static extern bool IsZoomed(nint h);
    internal static bool Fullscreen(Screen monitor){
        var h=GetForegroundWindow();
        GetWindowThreadProcessId(h,out int pid);
        if(h==0||pid==Environment.ProcessId||IsIconic(h)||!GetWindowRect(h,out var r))return false;
        var cls=new StringBuilder(128);GetClassNameW(h,cls,128);
        if(ShellSurface(h)||IsSettings(pid))return false;
        var f=monitor.Full;
        // Maximized and fullscreen bounds can coincide. A normal maximized
        // frame retains its caption or sizing border. Chrome F11 keeps WS_MAXIMIZE.
        const int caption=0x00c00000,resize=0x00040000;
        int style=GetWindowLongW(h,-16);
        if((style&caption)==caption||IsZoomed(h)&&(style&resize)!=0)return false;
        return cls.ToString() is not ("WorkerW" or "Progman" or "Shell_TrayWnd") &&
            r.L<=f.L&&r.R>=f.R&&r.T<=f.T&&r.B>=f.B;
    }
    internal static bool MatchesWindow(WindowInfo w,int thread,int pid,bool visible)=>
        w.Handle!=0&&thread!=0&&pid==w.Pid&&(w.OwnerThread==0||w.OwnerThread==thread)&&visible;
    internal static bool Valid(WindowInfo w){
        int thread=GetWindowThreadProcessId(w.Handle,out int pid);
        return MatchesWindow(w,thread,pid,thread!=0&&pid==w.Pid&&IsWindowVisible(w.Handle))&&
            (DwmGetWindowAttribute(w.Handle,14,out int cloaked,4)!=0||cloaked==0);
    }
    internal static WindowPresence WindowStateFor(bool valid,bool iconic,bool foreground)=>
        !valid?WindowPresence.Unavailable:iconic?WindowPresence.Minimized:foreground?WindowPresence.Active:WindowPresence.Open;
    internal static WindowInfo RefreshWindow(WindowInfo w,nint foreground){
        bool valid=Valid(w);
        return w with{Presence=WindowStateFor(valid,valid&&IsIconic(w.Handle),w.Handle==foreground)};
    }
    internal static WinSwitch PlanSwitch(bool live,bool iconic,bool sameAtPress)=>
        !live?WinSwitch.None:iconic?WinSwitch.Restore:sameAtPress?WinSwitch.Minimize:WinSwitch.Activate;
    // Preview selections only activate. A tile click additionally supplies the foreground HWND.
    // Read the state at the point of action, not the age of the thumbnail.
    internal static WinSwitch Switch(WindowInfo w,nint? activeAtPress=null,Func<nint,bool>? activate=null){
        bool valid=Valid(w);
        switch(PlanSwitch(valid,valid&&IsIconic(w.Handle),activeAtPress==w.Handle)){
            case WinSwitch.Minimize:return ShowWindowAsync(w.Handle,6)?WinSwitch.Minimize:WinSwitch.None;
            // SW_RESTORE requests activation as part of the window's own queued operation.
            // Do not race it with a second focus request while the window is still iconic.
            case WinSwitch.Restore:return ShowWindowAsync(w.Handle,9)?WinSwitch.Restore:WinSwitch.None;
            case WinSwitch.Activate:
                return Valid(w)&&(activate??SetForegroundWindow)(w.Handle)?WinSwitch.Activate:WinSwitch.None;
            default:return WinSwitch.None;
        }
    }
    // A verified gesture has already decided to minimize, not toggle again.
    // Never let an independent minimize between decision and request restore it.
    internal static WinSwitch MinimizeTask(WindowInfo target,TaskForegroundStamp before,bool withoutActivation=false){
        if(!Valid(target)||!before.Matches(target))return WinSwitch.None;
        return ShowWindowAsync(target.Handle,withoutActivation?7:6)?WinSwitch.Minimize:WinSwitch.None;
    }
    internal static bool RunningWithoutWindow(Pin app){
        // Explorer is also the shell. Its process alone does not represent a folder window.
        if(!Path.IsPathFullyQualified(app.Key)||Path.GetFileName(app.Key).Equals("explorer.exe",StringComparison.OrdinalIgnoreCase))return false;
        using var self=Process.GetCurrentProcess();
        bool found=false;
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app.Key))){
            using(p)try{
                if(p.SessionId!=self.SessionId)continue;
                using var handle=OpenProcess(0x1000,false,p.Id);
                int length=1024;
                var path=new StringBuilder(length);
                if(!handle.IsInvalid&&QueryFullProcessImageNameW(handle,0,path,ref length)&&
                   string.Equals(path.ToString(),app.Key,StringComparison.OrdinalIgnoreCase))found=true;
            }catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        return found;
    }
    internal static void Close(WindowInfo w){if(Valid(w))PostMessageW(w.Handle,16,0,0);}
    internal static string Title(string file){
        try{
            var name=FileVersionInfo.GetVersionInfo(file).ProductName;
            if(!string.IsNullOrWhiteSpace(name)&&!name.Contains("Windows®"))return name;
        }catch(Exception){}
        return Path.GetFileNameWithoutExtension(file);
    }
    internal static Pin? FromFile(string file){
        if(!File.Exists(file))return null;
        string target=file;
        if(file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            try{
                dynamic link=shell.CreateShortcut(file);
                try{target=link.TargetPath;}finally{Marshal.FinalReleaseComObject(link);}
            }finally{Marshal.FinalReleaseComObject(shell);}
        }
        if(!File.Exists(target)||!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
        return new(target,target==file?Title(file):Path.GetFileNameWithoutExtension(file),file);
    }
    // A repeat uses only the pinned/running application's own validated identity.
    // Never derive a launch target or a command from window captions or custom input.
    const string AppsFolder=@"shell:AppsFolder\";
    static string? LocalPath(string candidate,string extension){
        if(candidate.Length<4||!char.IsAsciiLetter(candidate[0])||candidate[1]!=':'||
            !Path.IsPathFullyQualified(candidate)||!Path.GetExtension(candidate).Equals(extension,StringComparison.OrdinalIgnoreCase))return null;
        try{return Path.GetFullPath(candidate);}catch(ArgumentException){return null;}
    }
    internal static System.Diagnostics.ProcessStartInfo? RepeatLaunchTarget(Pin app)=>RepeatLaunchTarget(app,File.Exists,
        shortcut=>FromFile(shortcut)?.Key,ShellAppExists);
    internal static System.Diagnostics.ProcessStartInfo? RepeatLaunchTarget(Pin app,Func<string,bool> exists,
        Func<string,string?> resolveShortcut,Func<string,bool> shellExists){
        if(app.Key.StartsWith(AppsFolder,StringComparison.OrdinalIgnoreCase)){
            string id=app.Key[AppsFolder.Length..];
            int mark=id.IndexOf('!');
            if(!app.Launch.Equals(app.Key,StringComparison.OrdinalIgnoreCase)||mark<1||mark>=id.Length-1||
                id.LastIndexOf('!')!=mark||id.Any(ch=>!char.IsAsciiLetterOrDigit(ch)&&ch is not ('.' or '_' or '-' or '!'))||
                !shellExists(app.Key))return null;
            string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            if(!exists(explorer))return null;
            return new(explorer){UseShellExecute=false,ArgumentList={app.Key}};
        }
        var exe=LocalPath(app.Key,".exe");
        if(exe==null||!exists(exe))return null;
        if(LocalPath(app.Launch,".lnk") is {} shortcut){
            if(!exists(shortcut)||resolveShortcut(shortcut) is not {} target||
                !exe.Equals(LocalPath(target,".exe"),StringComparison.OrdinalIgnoreCase))return null;
        }else if(!exe.Equals(LocalPath(app.Launch,".exe"),StringComparison.OrdinalIgnoreCase))return null;
        // Do not inject browser switches, shell verbs, or shortcut arguments.
        // An application's own single-instance policy remains authoritative.
        return new(exe){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(exe)!};
    }
    static bool ShellAppExists(string item){
        try{
            if(SHParseDisplayName(item,0,out var pidl,0,0)<0||pidl==0)return false;
            Marshal.FreeCoTaskMem(pidl);return true;
        }catch(Exception e) when(e is COMException or ArgumentException){return false;}
    }
    internal static void Launch(Pin pin){
        try{
            if(pin.Launch.StartsWith(@"shell:AppsFolder\",StringComparison.Ordinal))
                Process.Start(new ProcessStartInfo("explorer.exe"){ArgumentList={pin.Launch}})?.Dispose();
            else if(File.Exists(pin.Launch)&&Path.GetExtension(pin.Launch).ToLowerInvariant() is ".exe" or ".lnk")
                Process.Start(new ProcessStartInfo(pin.Launch){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(pin.Launch)!})?.Dispose();
            else throw new FileNotFoundException();
        }catch(Exception){System.Windows.MessageBox.Show("Не удалось открыть приложение. Проверьте путь в настройках.","Glass Dock");}
    }
    internal static List<Tile> Enumerate(Options options){
        var pins=options.Pins.ToDictionary(x=>x.Key,StringComparer.OrdinalIgnoreCase);
        var all=new Dictionary<string,List<WindowInfo>>(StringComparer.OrdinalIgnoreCase);
        var names=new StringBuilder(1024);
        nint foreground=GetForegroundWindow();
        EnumWindows((h,unused)=>{
            if(!IsWindowVisible(h)||(GetWindowLongW(h,-20)&0x8000080)!=0||
                (GetWindow(h,4)!=0&&(GetWindowLongW(h,-20)&0x40000)==0)||
                (DwmGetWindowAttribute(h,14,out int cloaked,4)==0&&cloaked!=0)||
                GetWindowTextW(h,names,512)==0)return true;
            var title=names.ToString();
            int owner=GetWindowThreadProcessId(h,out int pid);
            if(owner==0||pid==Environment.ProcessId||pid<=0)return true;
            var presence=WindowStateFor(true,IsIconic(h),h==foreground);
            GetClassNameW(h,names,512);
            if(names.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")return true;
            using var proc=OpenProcess(0x1000,false,pid);
            int length=1024;
            if(proc.IsInvalid||!QueryFullProcessImageNameW(proc,0,names,ref length))return true;
            string path=names.ToString(),file=Path.GetFileName(path);
            if(file.Equals("ApplicationFrameHost.exe",StringComparison.OrdinalIgnoreCase)){
                // Keep the frame HWND/PID for activation, use the app process only for identity.
                var clients=new HashSet<int>();
                EnumChildWindows(h,(child,_)=>{
                    GetWindowThreadProcessId(child,out int other);
                    if(other!=pid&&other>0)clients.Add(other);
                    return true;
                },0);
                if(clients.Count!=1)return true;
                using var client=OpenProcess(0x1000,false,clients.Single());
                length=1024;
                if(client.IsInvalid||!QueryFullProcessImageNameW(client,0,names,ref length))return true;
                path=names.ToString();file=Path.GetFileName(path);
                if(options.Excluded.Contains(file,StringComparer.OrdinalIgnoreCase)&&!pins.ContainsKey(path))return true;
                length=512;
                if(GetApplicationUserModelId(client,ref length,names)!=0||!names.ToString().Contains('!'))return true;
                string appId=@"shell:AppsFolder\"+names;
                if(pins.ContainsKey(path))appId=path;
                if(!all.TryGetValue(appId,out var frames))all[appId]=frames=[];
                frames.Add(new(h,pid,title,path,owner,presence));return true;
            }
            if(options.Excluded.Contains(file,StringComparer.OrdinalIgnoreCase)&&!pins.ContainsKey(path))return true;
            length=512;
            string key=GetApplicationUserModelId(proc,ref length,names)==0&&names.ToString().Contains('!')&&!pins.ContainsKey(path)
                ?@"shell:AppsFolder\"+names:path;
            if(!all.TryGetValue(key,out var list))all[key]=list=[];
            list.Add(new(h,pid,title,path,owner,presence));return true;
        },0);
        var result=options.Pins.Select(p=>new Tile(p,all.TryGetValue(p.Key,out var windows)?windows.ToArray():[],true)).ToList();
        foreach(var (key,windows) in all){
            if(pins.ContainsKey(key))continue;
            var file=windows[0].Path;
            string name=Path.GetFileName(file).Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)?"Проводник":Title(file);
            result.Add(new(new(key,name,key),windows.ToArray(),false));
        }
        return result;
    }
    internal static nint Extract(Tile tile){
        var file=tile.App.Launch;
        if(file.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)&&PrivateExtractIconsW(file,0,64,64,out var icon,out _,1,0)==1&&icon!=0)return icon;
        if(SHParseDisplayName(file,0,out var pidl,0,0)>=0){
            var info=Marshal.AllocHGlobal(704);
            try{if(SHGetFileInfoW(pidl,0,info,696,0x108)!=0)return Marshal.ReadIntPtr(info);}
            finally{Marshal.FreeHGlobal(info);Marshal.FreeCoTaskMem(pidl);}
        }
        if(tile.Windows.FirstOrDefault() is {} w && Valid(w)){
            SendMessageTimeoutW(w.Handle,127,1,0,2,40,out var borrowed);
            if(borrowed==0)borrowed=GetClassLongPtrW(w.Handle,-14);
            if(borrowed!=0)return CopyIcon(borrowed);
        }
        return 0;
    }
}
