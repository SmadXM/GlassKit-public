using System.Collections.Concurrent;
using System.Text;
using System.Windows.Automation;
using Microsoft.Win32.SafeHandles;

namespace GlassKit.Audio;

[StructLayout(LayoutKind.Sequential)] readonly record struct Point(int X, int Y);
[StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
static class Windows
{
    internal delegate bool EnumProc(nint window, nint data);
    [DllImport("user32")] internal static extern bool EnumWindows(EnumProc proc, nint data);
    [DllImport("user32")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] internal static extern int GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32")] internal static extern nint WindowFromPoint(Point point);
    [DllImport("user32")] internal static extern nint GetAncestor(nint h, int kind);
    [DllImport("user32")] internal static extern bool GetWindowRect(nint h, out Rect rect);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern int GetClassName(nint h, StringBuilder name, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] internal static extern nint FindWindowEx(nint h, nint previous, string cls, string? title);
    [DllImport("user32")] internal static extern bool GetCursorPos(out Point pt);
    [DllImport("user32")] internal static extern bool PostThreadMessage(int thread, int msg, nint a, nint b);
    [DllImport("kernel32")] internal static extern int GetCurrentThreadId();
    [DllImport("user32", EntryPoint = "PostMessageW")] internal static extern bool PostMessage(nint h, int msg, nint a, nint b);
    [DllImport("user32")] internal static extern bool SetForegroundWindow(nint h);
    [DllImport("user32")] internal static extern bool DestroyIcon(nint icon);
    [DllImport("shell32", CharSet = CharSet.Unicode)] internal static extern nint ExtractIcon(nint instance, string path, int index);
    [DllImport("user32")] internal static extern nint LoadIcon(nint h, nint id);
    internal static nint TaskbarAt(Point point)
    {
        nint h = GetAncestor(WindowFromPoint(point), 2);
        if (h == 0) return 0;
        var cls = new StringBuilder(80);
        GetClassName(h, cls, 80);
        return cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" ? h : 0;
    }
}
enum Surface { Hidden, Hover, Context, Standalone, Feedback, Expanded, Devices }
record Hit(string Path, Point Anchor,nint Menu=0)
{
    internal Surface Kind { get; init; } = Surface.Standalone;
    internal Rect Button { get; init; }
    internal Func<bool>? StillCurrent { get; init; }
}
static class Preview
{
    [DllImport("user32")] static extern int GetWindowRgn(nint hwnd, nint region);
    [DllImport("gdi32")] static extern nint CreateRectRgn(int left,int top,int right,int bottom);
    [DllImport("gdi32")] static extern int GetRgnBox(nint region,out Rect box);
    [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int size);

    // Explorer hosts the flyout on a monitor-sized XAML island. Its region is
    // window-relative, including on monitors to the left of the primary screen.
    static bool TryBounds(nint hwnd, out Rect bounds)
    {
        if(!Windows.GetWindowRect(hwnd,out bounds))return false;
        if(DwmGetWindowAttribute(hwnd,14,out int cloaked,sizeof(int))==0 && cloaked!=0)return false;
        nint region=CreateRectRgn(0,0,0,0);
        if(region==0)return false;
        try{
            int type=GetWindowRgn(hwnd,region);
            if(type==0)return true; // Conventional, unshaped thumbnail HWND.
            if(type==1||GetRgnBox(region,out var box)<=1)return false;
            bounds=new Rect{Left=bounds.Left+box.Left,Top=bounds.Top+box.Top,
                Right=bounds.Left+box.Right,Bottom=bounds.Top+box.Bottom};
            return true;
        }finally{DeleteObject(region);}
    }

    static readonly string[] Hosts=["XamlExplorerHostIslandWindow","TaskListThumbnailWnd",
        "Taskbar.TaskListThumbnailWnd","Windows.UI.Composition.DesktopWindowContentBridge","Windows.UI.Core.CoreWindow"];
    internal static nint Find(Point icon, out Rect bounds)
    {
        bounds=default;
        var bar=Windows.TaskbarAt(icon);
        if(bar==0||!Windows.GetWindowRect(bar,out var task))return 0;
        Windows.GetWindowThreadProcessId(bar,out int shell);
        double scale=GetDpiForWindow(bar)/96d;
        foreach(string cls in Hosts){
            nint hwnd=0;
            while((hwnd=Windows.FindWindowEx(0,hwnd,cls,null))!=0){
                if(!Windows.IsWindowVisible(hwnd))continue;
                Windows.GetWindowThreadProcessId(hwnd,out int pid);
                if(pid!=shell||!TryBounds(hwnd,out var r))continue;
                if(icon.X<r.Left||icon.X>=r.Right||r.Right-r.Left<88*scale||r.Bottom-r.Top<48*scale||
                    r.Bottom>task.Top+12*scale||r.Bottom<task.Top-48*scale)continue;
                bounds=r;
                return hwnd;
            }
        }
        return 0;
    }
}
static class Resolver
{
    [DllImport("shell32")] static extern int SHGetPropertyStoreForWindow(nint h, in Guid iid, out IProperties props);
    [DllImport("shell32")] static extern int SHGetKnownFolderPath(in Guid key, uint flags, nint token, out nint path);
    static string WindowId(nint h)
    {
        if (SHGetPropertyStoreForWindow(h, typeof(IProperties).GUID, out var props) < 0) return "";
        try { return PropertyValue.Read(props, new(new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5)); }
        catch (COMException) { return ""; }
        finally { Marshal.ReleaseComObject(props); }
    }
    internal static string Expand(string id)
    {
        if (id.Length < 40 || id[38] != '\\' || !Guid.TryParse(id[..38], out var key) || SHGetKnownFolderPath(key, 0, 0, out var ptr) < 0) return id;
        try { return Marshal.PtrToStringUni(ptr) + id[38..]; }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }
    static bool Known(string id, string file) => (id.ToLowerInvariant(), file.ToLowerInvariant()) switch
    {
        ("chrome", "chrome.exe") or ("msedge", "msedge.exe") or ("com.squirrel.discord.discord", "discord.exe")
        or ("spotify", "spotify.exe") or ("yandex", "browser.exe") or ("telegram.telegramdesktop", "telegram.exe") => true,
        _ => false
    };
    internal static string? Match(string id, IEnumerable<(string Path, string WindowId, string ProcessId)> candidates)
    {
        string target = Expand(id);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in candidates)
        {
            if (string.IsNullOrWhiteSpace(id) || item.Path.Length == 0) continue;
            if (target.Equals(item.Path, StringComparison.OrdinalIgnoreCase) ||
               id.Equals(item.WindowId, StringComparison.OrdinalIgnoreCase) ||
               id.Equals(item.ProcessId, StringComparison.OrdinalIgnoreCase) ||
               (item.WindowId == "" && Known(id, Path.GetFileName(item.Path)))) paths.Add(item.Path);
        }
        return paths.Count == 1 ? paths.Single() : null;
    }
    [DllImport("user32")]internal static extern nint GetForegroundWindow();
    [DllImport("user32")]static extern uint GetDpiForWindow(nint hwnd);
    internal static Hit? FollowMenu(Hit hit,Point point,long at,Func<bool> valid)
    {
        nint previous=0;
        Rect last=default;
        while(valid()&&Environment.TickCount64-at<1500){
            Thread.Sleep(16);
            var menu=GetForegroundWindow();
            if(menu==0||!Windows.IsWindowVisible(menu)||!Windows.GetWindowRect(menu,out var r))continue;
            double scale=GetDpiForWindow(menu)/96d;
            if(scale<=0||point.X<r.Left||point.X>=r.Right||Math.Abs(r.Bottom-point.Y)>96*scale||
               r.Right-r.Left<180*scale||r.Right-r.Left>600*scale)continue;
            if(menu!=previous||!r.Equals(last)){previous=menu;last=r;continue;}
            var cls=new StringBuilder(100);
            Windows.GetClassName(menu,cls,100);
            if(cls.ToString()!="Windows.UI.Core.CoreWindow")continue;
            Windows.GetWindowThreadProcessId(menu,out int pid);
            if(!Path.GetFileName(Identity.PathFor(pid)).Equals("ShellExperienceHost.exe",StringComparison.OrdinalIgnoreCase))return null;
            if(Resolve(point)?.Path!=hit.Path||menu!=GetForegroundWindow())return null;
            return hit with { Kind=Surface.Context,Menu=menu,Anchor=new((r.Left+r.Right)/2,r.Top+(int)Math.Round(12*scale)) };
        }
        return null;
    }
    internal static Hit? Resolve(Point point)
    {
        nint tray = Windows.TaskbarAt(point);
        if (tray == 0) return null;
        Windows.GetWindowThreadProcessId(tray, out int explorer);
        const string buttonClass = "Taskbar.TaskListButtonAutomationPeer";
        var peers = AutomationElement.FromHandle(tray).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, buttonClass));
        AutomationElement? element = null;
        foreach (AutomationElement peer in peers)
        {
            if (!peer.Current.BoundingRectangle.Contains(point.X, point.Y)) continue;
            if (element != null) return null;
            element = peer;
        }
        if (element != null)
        {
            var item = element.Current;
            if (item.ProcessId != explorer) return null;
            if (item.ClassName != buttonClass) return null;
            string raw = item.AutomationId;
            if (!raw.StartsWith("Appid: ", StringComparison.OrdinalIgnoreCase) || raw.Length <= 7) return null;
            var bounds = item.BoundingRectangle;
            if (!bounds.Contains(point.X, point.Y)) return null;
            var candidates = new List<(string, string, string)>();
            var processes = new Dictionary<int, string>();
            bool failed = false;
            bool enumerated = Windows.EnumWindows((h, _) =>
            {
                try
                {

                    Windows.GetWindowThreadProcessId(h, out int pid);
                    if (!processes.TryGetValue(pid, out var path)) processes[pid] = path = Identity.PathFor(pid);
                    if (path != "") candidates.Add((path, WindowId(h), Identity.ModelId(pid)));
                    return true;
                }
                catch (Exception) { failed = true; return false; }
            }, 0);
            if (failed || !enumerated) return null;
            string? path = Match(raw[7..], candidates);
            if (path == null || Windows.TaskbarAt(point) != tray || element.Current.AutomationId != raw || !element.Current.BoundingRectangle.Contains(point.X, point.Y)) return null;
            return new(path, new((int)(bounds.X + bounds.Width / 2), (int)(bounds.Y + bounds.Height / 2))){
                Button=new Rect{Left=(int)bounds.Left,Top=(int)bounds.Top,Right=(int)bounds.Right,Bottom=(int)bounds.Bottom}
            };
        }
        return null;
    }
}

sealed class TaskbarInput : IDisposable
{
    delegate nint Mouse(int code, nint msg, nint data);
    [DllImport("user32")] static extern nint SetWindowsHookExW(int id, Mouse hook, nint module, int thread);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] static extern nint CallNextHookEx(nint hook, int code, nint msg, nint data);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32")] static extern nint GetModuleHandleW(nint name);
    [DllImport("user32")] static extern int GetMessageW(out Message msg, nint h, int min, int max);
    [StructLayout(LayoutKind.Sequential, Size = 48)] struct Message { public nint Window; public uint Id; }
    readonly BlockingCollection<(Point Point, int Steps, long At,bool Jump,int Epoch,bool Hover)> queue = new(64);
    readonly Thread hookThread, resolveThread;
    readonly ManualResetEventSlim started = new();
    readonly Mouse mouse;
    int threadId;
    bool swallowed;
    volatile bool closed;
    public volatile bool Paused;
    internal volatile Preferences Settings = new();
    readonly System.Threading.Timer dwell;
    long pendingPoint;
    int pendingEpoch;
    bool pending;
    Point lastPoint;
    public void Configure(Preferences settings){
        Interlocked.Increment(ref epoch);
        Settings=settings; Modifier=settings.Modifier;
    }
    int epoch;
    public volatile int Modifier = 17;
    public bool Installed { get; private set; }
    readonly Action<Point>? pointerDown;
    readonly Func<nint>? pairedWindow;
    nint drag;
    [DllImport("user32")]static extern uint GetDpiForWindow(nint hwnd);
    public TaskbarInput(Action<Hit, int> act, Action<Point>? pointerDown = null,Func<nint>? pairedWindow=null)
    {
        this.pointerDown = pointerDown;this.pairedWindow=pairedWindow;
        dwell=new System.Threading.Timer(_=>{
            var packed=Interlocked.Read(ref pendingPoint);
            var point=new Point((int)packed,(int)(packed>>32));
            int ticket=Volatile.Read(ref pendingEpoch);
            if(closed||Paused||ticket!=Volatile.Read(ref epoch)||!Windows.GetCursorPos(out var now)||now!=point)return;
            try{queue.TryAdd((point,0,Environment.TickCount64,false,ticket,true));}
            catch(InvalidOperationException){}
        });
        mouse = OnMouse;
        hookThread = new Thread(HookLoop) { IsBackground = true, Name = "Glass Audio · mouse" };
        resolveThread = new Thread(() =>
        {
            foreach (var request in queue.GetConsumingEnumerable())
            {
                if (closed) return;
                if (Paused || Environment.TickCount64 - request.At > 1200) continue;
                try
                {
                    bool Valid()=>!closed&&!Paused&&request.Epoch==Volatile.Read(ref epoch);
                    if(!Valid())continue;
                    if(request.Steps!=0&&(!Windows.GetCursorPos(out var current)||Math.Abs(current.X-request.Point.X)>20||Math.Abs(current.Y-request.Point.Y)>24))continue;
                    var hit = Resolver.Resolve(request.Point);
                    if(request.Steps!=0&&hit!=null&&(!Windows.GetCursorPos(out var wheelAt)||
                        wheelAt.X<hit.Button.Left||wheelAt.X>=hit.Button.Right||wheelAt.Y<hit.Button.Top||wheelAt.Y>=hit.Button.Bottom))continue;
                    if(request.Hover&&hit!=null){
                        if(!Valid()||queue.Count>0||!Windows.GetCursorPos(out var cursor)||cursor!=request.Point||
                            Resolver.Resolve(cursor)?.Path!=hit.Path)continue;
                        hit=hit with{Kind=Surface.Hover};
                    }
                    if(request.Jump&&hit!=null)
                        hit=Resolver.FollowMenu(hit,request.Point,request.At,Valid);
                    if (hit != null && !closed && !Paused && Environment.TickCount64 - request.At < 1500) act(pointerDown==null?hit:hit with { StillCurrent=Valid }, request.Steps);
                }
                catch (Exception) {/* Explorer can replace an automation peer during a gesture. */}
            }
        })
        { IsBackground = true, Name = "Glass Audio · taskbar UIA" };
        resolveThread.Start(); hookThread.Start(); started.Wait();
    }
    void HookLoop()
    {
        threadId = Windows.GetCurrentThreadId();
        var hook = SetWindowsHookExW(14, mouse, GetModuleHandleW(0), 0);
        Installed = hook != 0;
        started.Set();
        try { if (Installed) while (GetMessageW(out _, 0, 0, 0) > 0) { } }
        finally { if (hook != 0) UnhookWindowsHookEx(hook); }
    }
    unsafe nint OnMouse(int code, nint msg, nint data)
    {
        if(code>=0&&!closed&&msg==0x200&&!Paused&&Settings.Hover&&drag==0){
            var pt=*(Point*)data;
            if(pt!=lastPoint){
                lastPoint=pt;
                if(pending){dwell.Change(Timeout.Infinite,Timeout.Infinite);pending=false;}
                if(Windows.TaskbarAt(pt)!=0&&GetAsyncKeyState(1)>=0&&GetAsyncKeyState(2)>=0){
                    Interlocked.Exchange(ref pendingPoint,((long)pt.Y<<32)|(uint)pt.X);
                    pendingEpoch=Volatile.Read(ref epoch);
                    dwell.Change(Settings.Delay,Timeout.Infinite);pending=true;
                }
            }
        }
        // Shell dismisses its modal flyout even for MA_NOACTIVATE. Only consume a
        // press on our own visible HWND and the matching release, never shell clicks.
        if(code>=0&&!closed&&(msg==0x201||drag!=0&&(msg==0x200||msg==0x202))){
            var point=*(Point*)data;
            var panel=pairedWindow?.Invoke()??0;
            bool down=msg==0x201;
            bool ours=down?panel!=0&&Windows.GetAncestor(Windows.WindowFromPoint(point),2)==panel:drag==panel;
            if(ours&&panel!=0&&Windows.IsWindowVisible(panel)&&Windows.GetWindowRect(panel,out var rect)){
                if(down){
                    int pad=rect.Right-rect.Left-(int)Math.Ceiling(332d*GetDpiForWindow(panel)/96);
                    pad=Math.Max(0,pad/2);
                    int bottomPad=Math.Min(pad,(int)Math.Round(6d*GetDpiForWindow(panel)/96,MidpointRounding.AwayFromZero));
                    if(point.X<rect.Left+pad||point.X>=rect.Right-pad||point.Y<rect.Top+pad||point.Y>=rect.Bottom-bottomPad)
                        return CallNextHookEx(0,code,msg,data);
                }
                nint coords=(ushort)(point.X-rect.Left)|((point.Y-rect.Top)<<16);
                if(Windows.PostMessage(panel,(int)msg,msg==0x202?0:1,coords)&&down){drag=panel;return 1;}
            }
            if(msg==0x202&&drag!=0){drag=0;return 1;}
        }
        if (code >= 0 && !closed && msg is 0x201 or 0x204 or 0x207)
            pointerDown?.Invoke(*(Point*)data);
        if (code >= 0 && msg == 0x205 && swallowed) { swallowed = false; return 1; }
        if(code>=0&&msg is 0x201 or 0x204 or 0x207)Interlocked.Increment(ref epoch);
        bool jump=msg==0x204&&Settings.UseContext&&GetAsyncKeyState(16)>=0&&GetAsyncKeyState(17)>=0&&GetAsyncKeyState(18)>=0;
        if(code>=0&&msg==0x20a&&pending){dwell.Change(Timeout.Infinite,Timeout.Infinite);pending=false;}
        if (code >= 0 && !Paused && !closed && (msg == 0x20a && Settings.Wheel || jump || msg == 0x204 && Settings.UseSeparate && GetAsyncKeyState(Modifier) < 0))
        {
            var pt = *(Point*)data;
            var tray = Windows.TaskbarAt(pt);
            if (tray != 0)
            {
                var notify = Windows.FindWindowEx(tray, 0, "TrayNotifyWnd", null);
                if (notify == 0 || !Windows.GetWindowRect(notify, out var r) || pt.X < r.Left || pt.X >= r.Right || pt.Y < r.Top || pt.Y >= r.Bottom)
                {
                    int delta = msg == 0x20a ? (short)(Marshal.ReadInt32(data, 8) >> 16) : 0;
                    if (msg == 0x204 || delta != 0)
                    {
                        if (queue.TryAdd((pt, delta, Environment.TickCount64,jump,epoch,false)) && msg == 0x204 && !jump) { swallowed = true; return 1; }
                    }
                }
            }
        }
        return CallNextHookEx(0, code, msg, data);
    }
    public void Dispose()
    {
        closed = true; Windows.PostThreadMessage(threadId, 0x12, 0, 0);
        hookThread.Join(); dwell.Dispose(); queue.CompleteAdding(); if (resolveThread.Join(1500)) queue.Dispose(); started.Dispose();
    }
}
