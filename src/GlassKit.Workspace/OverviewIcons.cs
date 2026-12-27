using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassKit.Workspace;

/// <summary>Same verified WM_GETICON / class-icon fallback as Dock, without executable/resource-file extraction or pixels.</summary>
internal static class OverviewIconNative
{
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetClassNameW(nint hwnd,StringBuilder value,int length);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetWindowTextW(nint hwnd,StringBuilder value,int length);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern nint GetPropW(nint hwnd,string name);
    [DllImport("user32")]static extern nint SendMessageTimeoutW(nint hwnd,uint message,nint w,nint l,uint flags,uint timeout,out nint reply);
    [DllImport("user32")]static extern nint GetClassLongPtrW(nint hwnd,int index);
    [DllImport("user32")]static extern nint CopyIcon(nint icon);
    [DllImport("user32")]static extern bool DestroyIcon(nint icon);
    [DllImport("kernel32")]static extern nint OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32")]static extern bool GetProcessTimes(nint process,out long start,out long exit,out long kernel,out long user);
    [DllImport("kernel32")]static extern bool CloseHandle(nint handle);

    // Independent readback on worker, no apartment-bound Workspace COM used off the UI thread.
    static bool StillIdentity(Live w)
    {
        if(w.H==0||w.Pid==0||w.Thread==0||w.Pid==Environment.ProcessId||
            GetWindowThreadProcessId(w.H,out uint pid)!=w.Thread||pid!=w.Pid)return false;
        var cls=new StringBuilder(160);
        if(GetClassNameW(w.H,cls,cls.Capacity)==0||cls.ToString()!=w.Class)return false;
        if(w.Token!=0)
        {
            if(GetPropW(w.H,Windows.Marker).ToInt64()!=w.Token)return false;
        }
        else
        {
            var title=new StringBuilder(257);
            if(GetWindowTextW(w.H,title,title.Capacity)<=0||title.ToString()!=w.Caption)return false;
        }
        nint process=OpenProcess(0x1000,false,pid);
        if(process==0)return false;
        try{return GetProcessTimes(process,out long start,out _,out _,out _)&&start==w.Start;}
        finally{CloseHandle(process);}
    }

    internal static ImageSource? Read(Live w)
    {
        if(!StillIdentity(w))return null;
        // Exact target only, no broadcast, no hung wait on dispatcher.
        nint borrowed=0;
        if(SendMessageTimeoutW(w.H,0x7f,1,0,0x22,40,out nint reply)!=0)borrowed=reply;
        if(!StillIdentity(w))return null;
        if(borrowed==0)borrowed=GetClassLongPtrW(w.H,-14);
        if(borrowed==0)return null;
        nint own=CopyIcon(borrowed);
        if(own==0)return null;
        try{
            if(!StillIdentity(w))return null;
            var bitmap=Imaging.CreateBitmapSourceFromHIcon(own,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();return bitmap;
        }finally{DestroyIcon(own);} // borrowed window/class icon never destroyed
    }
}

/// <summary>View-scoped queue. Two bounded workers, no persisted icon cache; callbacks revalidate observed HWND.</summary>
internal sealed class OverviewIcons(Windows windows,Dispatcher dispatcher):IDisposable
{
    internal const int WorkerLimit=2;
    readonly record struct IconKey(nint H,uint Pid,uint Thread,long Start,string AppKey,string Class,long Token,string Caption)
    {
        internal static IconKey From(Live w)=>new(w.H,w.Pid,w.Thread,w.Start,w.Key,w.Class,w.Token,w.Token==0?w.Caption:"");
    }
    sealed record Work(Live Window,IconKey Key,int Generation,Action<ImageSource> Ready);
    readonly Queue<Work> waiting=[];
    readonly Dictionary<IconKey,ImageSource?> cache=[];
    int generation,running;
    volatile bool disposed;

    internal void ResetWaiting(){generation++;waiting.Clear();}
    internal void Request(Live window,Action<ImageSource> ready)
    {
        if(disposed)return;
        var key=IconKey.From(window);
        if(cache.TryGetValue(key,out var found))
        {
            if(found!=null&&windows.Read(window.H) is {} current&&Windows.Same(window,current))ready(found);
            return;
        }
        if(waiting.Count>=OverviewPolicy.MaxWindows)return;
        waiting.Enqueue(new(window,key,generation,ready));Pump();
    }
    void Pump()
    {
        while(!disposed&&running<WorkerLimit&&waiting.Count>0)
        {
            var work=waiting.Dequeue();running++;
            _=Task.Run(()=>{
                ImageSource? image=null;
                try{if(!disposed)image=OverviewIconNative.Read(work.Window);}catch(Exception){/* fail to neutral icon */}
                if(disposed||dispatcher.HasShutdownStarted)return;
                try{dispatcher.BeginInvoke(new Action(()=>Complete(work,image)));}
                catch(InvalidOperationException){}
            });
        }
    }
    void Complete(Work work,ImageSource? image)
    {
        running--;
        if(disposed)return;
        if(work.Generation==generation&&windows.Read(work.Window.H) is {} current&&Windows.Same(work.Window,current))
        {
            if(cache.Count>=OverviewPolicy.MaxWindows&&!cache.ContainsKey(work.Key))cache.Remove(cache.Keys.First());
            cache[work.Key]=image;
            if(image!=null)work.Ready(image);
        }
        Pump();
    }
    public void Dispose(){disposed=true;waiting.Clear();cache.Clear();}
}
