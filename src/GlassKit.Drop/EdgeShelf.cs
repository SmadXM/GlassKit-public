using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace GlassKit.Drop;

// Pure presentation policy; residence is opt-in, a single pending transition at a time.
internal sealed class EdgeTransition
{
    internal const int HoverMs=350, LeaveMs=350;
    internal const double CompactWidth=12,CompactHeight=80,LineWidth=4,ShelfWidth=246;
    internal static double ShelfHeight(int count)=>Math.Clamp(56+Math.Min(count,7)*30,94,266);
    internal bool Enabled {get;private set;}
    internal bool Expanded {get;private set;}=true;
    internal bool Full {get;private set;}=true;
    internal long? Due {get;private set;}
    internal bool KeyboardHeld {get;private set;}
    internal bool DragOpened {get;private set;}
    bool next;
    internal void SetEnabled(bool enabled){Enabled=enabled;Expanded=Full=!enabled;Due=null;KeyboardHeld=false;DragOpened=false;}
    internal void Enter(long now){if(!Enabled)return;if(Expanded){Due=null;return;}if(Due==null||!next){next=true;Due=now+HoverMs;}}
    internal void Leave(long now){if(!Enabled)return;if(!Expanded||Full||KeyboardHeld){Due=null;return;}if(Due==null||next){next=false;Due=now+LeaveMs;}}
    internal void Open(bool keyboard=false){Due=null;Expanded=true;Full=!Enabled;KeyboardHeld=keyboard&&Enabled;DragOpened=false;}
    internal void OpenFull(){Due=null;Expanded=Full=true;KeyboardHeld=Enabled;DragOpened=false;}
    internal void OpenByDrag(){Open();DragOpened=Enabled;}
    internal bool FinishDrop(bool accepted){bool swallow=Enabled&&Expanded&&!Full&&accepted;DragOpened=false;if(swallow)Collapse();return swallow;}
    internal void HoldKeyboard(){if(Enabled&&Expanded){KeyboardHeld=true;DragOpened=false;Due=null;}}
    internal void ReleaseKeyboard()=>KeyboardHeld=false;
    internal void Collapse(){Due=null;KeyboardHeld=false;DragOpened=false;if(Enabled){Expanded=false;Full=false;}}
    internal bool Advance(long now){if(Due is not long due||now<due)return false;Due=null;bool changed=Expanded!=next;Expanded=next;if(changed){Full=false;KeyboardHeld=false;DragOpened=false;}return changed;}
    internal void Cancel()=>Due=null;
}

// Separate display preference, not the path-retention profile. No path or file contents are persisted here.
internal sealed class EdgePreference(string file)
{
    internal bool Load(){
        try{return Shelf.Status(file)==ShelfState.File&&new FileInfo(file).Length==16&&File.ReadAllText(file)=="GlassDropEdgeV1!";}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }
    internal bool Save(bool enabled){
        string parent=Path.GetDirectoryName(file)!;string? temp=null;
        try{
            if(Shelf.Status(parent) is not (ShelfState.Folder or ShelfState.Missing))return false;
            var existing=Shelf.Status(file);
            if(!enabled){if(existing==ShelfState.Missing)return true;if(existing!=ShelfState.File||!Load())return false;File.Delete(file);return true;}
            // A valid existing marker already expresses the requested preference; never replace any existing file.
            if(existing==ShelfState.File)return Load();
            if(existing!=ShelfState.Missing)return false;
            Directory.CreateDirectory(parent);
            if(Shelf.Status(parent)!=ShelfState.Folder||Shelf.Status(file)!=ShelfState.Missing)return false;
            string candidate=Path.Combine(parent,Guid.NewGuid().ToString("N")+".tmp");
            using(var output=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None)){temp=candidate;output.Write("GlassDropEdgeV1!"u8);}
            File.Move(temp,file,false);temp=null;return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
        finally{if(temp!=null)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}

internal static class EdgeGeometry
{
    internal static Rect Place(Rect work,double scale,bool expanded,int count=7){
        if(work.IsEmpty||work.Width<1||work.Height<1||scale<=0)return Rect.Empty;
        double hit=Math.Min(EdgeTransition.CompactWidth*scale,work.Width/3);
        double margin=Math.Min(8*scale,Math.Min(work.Width,work.Height)/8);
        double width=expanded?Math.Min(EdgeTransition.ShelfWidth*scale,work.Width-hit):hit;
        double height=Math.Min((expanded?EdgeTransition.ShelfHeight(count):EdgeTransition.CompactHeight)*scale,work.Height-2*margin);
        double y=Math.Clamp(work.Top+work.Height*.32-height/2,work.Top+margin,work.Bottom-margin-height);
        return new Rect(work.Right-width-(expanded?hit:0),y,width,height);
    }
    internal static bool Covers(Rect window,Rect screen,int style,bool zoomed){
        const int caption=0x00c00000,resize=0x00040000;
        if(window.IsEmpty||screen.IsEmpty||(style&caption)==caption||zoomed&&(style&resize)!=0)return false;
        return window.Left<=screen.Left+1&&window.Top<=screen.Top+1&&window.Right>=screen.Right-1&&window.Bottom>=screen.Bottom-1;
    }
}

// Foreground and foreground geometry events, no mouse hook or periodic scan. Only while the edge shelf is enabled.
internal sealed class EdgeMonitor:IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct NativeRect{public int L,T,R,B;public readonly Rect Rect=>new(L,T,Math.Max(0,R-L),Math.Max(0,B-T));}
    [StructLayout(LayoutKind.Sequential)] struct NativePoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo{public int Size;public NativeRect Full,Work;public int Flags;}
    delegate void WinEventProc(nint hook,uint ev,nint hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32")] static extern nint MonitorFromPoint(NativePoint p,uint flags);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd,out NativeRect r);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool IsIconic(nint h);
    [DllImport("user32")] static extern bool IsZoomed(nint h);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern int GetWindowLongW(nint h,int index);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassNameW(nint h,StringBuilder name,int length);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    [DllImport("user32")] static extern nint SetWinEventHook(uint low,uint high,nint module,WinEventProc proc,uint pid,uint thread,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(nint h);
    readonly WinEventProc callback;readonly Dispatcher dispatcher;readonly Action changed;
    nint foregroundHook,locationHook;bool queued,disposed;
    internal EdgeMonitor(Dispatcher dispatcher,Action changed){
        this.dispatcher=dispatcher;this.changed=changed;callback=OnEvent;
        foregroundHook=SetWinEventHook(3,3,0,callback,0,0,2);
        locationHook=SetWinEventHook(0x800B,0x800B,0,callback,0,0,2);
    }
    internal bool Available=>foregroundHook!=0&&locationHook!=0;
    void OnEvent(nint hook,uint ev,nint hwnd,int obj,int child,uint thread,uint time){
        if(disposed||dispatcher.HasShutdownStarted||ev==0x800B&&(obj!=0||child!=0||hwnd!=GetForegroundWindow())||queued)return;
        queued=true;dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{queued=false;if(!disposed)changed();}));
    }
    internal static (Rect Full,Rect Work) Primary(){
        nint monitor=MonitorFromPoint(default,1);var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(monitor!=0&&GetMonitorInfoW(monitor,ref info))return(info.Full.Rect,info.Work.Rect);
        return(Rect.Empty,Rect.Empty);
    }
    internal static bool Fullscreen(){
        nint h=GetForegroundWindow();if(h==0||!IsWindowVisible(h)||IsIconic(h))return false;
        GetWindowThreadProcessId(h,out uint pid);if(pid==Environment.ProcessId)return false;
        var cls=new StringBuilder(128);GetClassNameW(h,cls,cls.Capacity);
        if(cls.ToString() is "WorkerW" or "Progman" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland")return false;
        return GetWindowRect(h,out var window)&&EdgeGeometry.Covers(window.Rect,Primary().Full,GetWindowLongW(h,-16),IsZoomed(h));
    }
    internal static double Scale(nint hwnd){uint dpi=hwnd!=0?GetDpiForWindow(hwnd):0;return dpi>0?dpi/96d:1;}
    internal static void Position(nint hwnd,Rect r){if(hwnd!=0&&!r.IsEmpty)SetWindowPos(hwnd,0,(int)Math.Round(r.X),(int)Math.Round(r.Y),(int)Math.Round(r.Width),(int)Math.Round(r.Height),0x14);}
    public void Dispose(){if(disposed)return;disposed=true;if(foregroundHook!=0)UnhookWinEvent(foregroundHook);if(locationHook!=0)UnhookWinEvent(locationHook);foregroundHook=locationHook=0;}
}
