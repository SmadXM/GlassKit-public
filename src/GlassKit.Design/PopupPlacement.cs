using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace GlassKit.Design;

public partial class Kit
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public NativeRect Screen,Work; public int Flags; }
    [DllImport("user32.dll")]
    static extern nint MonitorFromRect(ref NativeRect rect,int flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")]
    static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);

    // All layout coordinates here are DIPs. Only monitor lookup uses device pixels.
    public static Point Place(Rect anchor, Size panel, Rect work, bool above)
    {
        double top=anchor.Top-panel.Height-8, bottom=anchor.Bottom+6;
        double x=anchor.X+(anchor.Width-panel.Width)/2;
        double y=(above && top>=work.Top) || bottom+panel.Height>work.Bottom ? top : bottom;
        return new Point(Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-panel.Width)),
            Math.Clamp(y,work.Top,Math.Max(work.Top,work.Bottom-panel.Height)));
    }

    static CustomPopupPlacement[] Positions(FrameworkElement anchor, Size panel, Size target, bool above)
    {
        var origin=anchor.PointToScreen(new Point());
        var dpi=VisualTreeHelper.GetDpi(anchor);
        var rect=new NativeRect { Left=(int)origin.X, Top=(int)origin.Y,
            Right=(int)(origin.X+target.Width*dpi.DpiScaleX), Bottom=(int)(origin.Y+target.Height*dpi.DpiScaleY) };
        var mi=new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if(!GetMonitorInfo(MonitorFromRect(ref rect,2),ref mi))
            return [new CustomPopupPlacement(new Point(0,target.Height),PopupPrimaryAxis.Horizontal)];
        var area=new Rect((mi.Work.Left-origin.X)/dpi.DpiScaleX,(mi.Work.Top-origin.Y)/dpi.DpiScaleY,
            (mi.Work.Right-mi.Work.Left)/dpi.DpiScaleX,(mi.Work.Bottom-mi.Work.Top)/dpi.DpiScaleY);
        return [new CustomPopupPlacement(Place(new Rect(target),panel,area,above),PopupPrimaryAxis.Horizontal)];
    }
}
