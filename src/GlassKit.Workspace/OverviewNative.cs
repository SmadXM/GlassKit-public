using System.Runtime.InteropServices;
using System.Windows;

namespace GlassKit.Workspace;

internal sealed class OverviewNative:IOverviewThumbnailApi
{
    [StructLayout(LayoutKind.Sequential)] struct Pt {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int L,T,R,B;public Rect(OverviewRect r){L=r.L;T=r.T;R=r.R;B=r.B;}}
    [StructLayout(LayoutKind.Sequential)] struct Props
    {
        public uint Flags;
        public Rect Destination,Source;
        public byte Opacity;
        public int Visible,ClientOnly;
    }
    [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(nint dest,nint source,out nint thumbnail);
    [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(nint thumbnail,out Pt size);
    [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(nint thumbnail,in Props properties);
    [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("user32")] static extern bool ScreenToClient(nint hwnd,ref Pt point);
    [DllImport("user32")] static extern bool GetWindowDisplayAffinity(nint hwnd,out uint affinity);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd,nint order,int x,int y,int w,int h,uint flags);

    public bool Register(nint dest,nint source,out nint value)=>DwmRegisterThumbnail(dest,source,out value)==0;
    public bool Size(nint handle,out int width,out int height)
    {
        bool ok=DwmQueryThumbnailSourceSize(handle,out Pt size)==0;width=size.X;height=size.Y;return ok;
    }
    public bool Update(nint handle,OverviewRect rect)
    {
        var p=new Props{Flags=1|4|8,Destination=new(rect),Opacity=255,Visible=1};
        return DwmUpdateThumbnailProperties(handle,in p)==0;
    }
    public void Release(nint handle)=>ReleaseNative(handle);
    internal int ReleaseNative(nint handle)=>DwmUnregisterThumbnail(handle);
    // Some applications expose an affinity, many do not. Don't bypass known protected surfaces.
    internal static bool KnownProtected(nint hwnd)=>GetWindowDisplayAffinity(hwnd,out uint affinity)&&affinity!=0;
    internal static OverviewRect ClientRect(nint host,FrameworkElement visual)
    {
        if(host==0||!visual.IsVisible||visual.ActualWidth<=1||visual.ActualHeight<=1)return default;
        try{
            var a=visual.PointToScreen(new System.Windows.Point(0,0));
            var b=visual.PointToScreen(new System.Windows.Point(visual.ActualWidth,visual.ActualHeight));
            if(!double.IsFinite(a.X)||!double.IsFinite(a.Y)||!double.IsFinite(b.X)||!double.IsFinite(b.Y))return default;
            var l=new Pt{X=(int)Math.Ceiling(a.X),Y=(int)Math.Ceiling(a.Y)};
            var r=new Pt{X=(int)Math.Floor(b.X),Y=(int)Math.Floor(b.Y)};
            if(!ScreenToClient(host,ref l)||!ScreenToClient(host,ref r))return default;
            return new(l.X,l.Y,r.X,r.Y);
        }catch(InvalidOperationException){return default;}
    }
    internal static void Center(nint host,nint original,Screen? screen)
    {
        if(host==0||screen is not {} s||!s.Work.Valid)return;
        var dpi=original!=0?GetDpiForWindow(original):GetDpiForWindow(host);
        double scale=dpi>0?dpi/96d:1d;
        var work=s.Work;var rect=OverviewPolicy.Center(new(work.L,work.T,work.R,work.B),scale);
        if(!rect.Valid)return;
        // Change only our own normal HWND, never reserve an appbar/work area.
        SetWindowPos(host,0,rect.L,rect.T,rect.W,rect.H,0x0014); // no activate, no z-order
    }
}
