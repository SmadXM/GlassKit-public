using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassKit.Hub;
sealed partial class Hub
{
    [StructLayout(LayoutKind.Sequential)] struct GlassMargins{public int Left,Right,Top,Bottom;}
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(nint hwnd,in GlassMargins margins);
    internal static (int Fill,int Text) CaptionColors(Kit k){
        if(k.Contrast)return(-1,-1); // DWMWA_COLOR_DEFAULT: system high-contrast palette.
        int ColorRef(uint rgb)=>(int)(((rgb&255)<<16)|(rgb&0xff00)|((rgb>>16)&255));
        var ink=SurfaceInk.For(k.Style,!k.Dark);return(ColorRef(ink.Base),ColorRef(ink.Text));
    }
    internal (int Fill,int Text) CaptionSetStatus{get;private set;}
    bool ApplyCaption(nint hwnd)
    {
        // Standard WS_CAPTION remains non-client: no WPF tint or hit-testable overlay can cover these controls.
        int night=kit.Dark&&!kit.Contrast?1:0;var colors=CaptionColors(kit);int fill=colors.Fill,ink=colors.Text;
        DwmSetWindowAttribute(hwnd,20,night,4); // DWMWA_USE_IMMERSIVE_DARK_MODE
        CaptionSetStatus=(DwmSetWindowAttribute(hwnd,35,fill,4),DwmSetWindowAttribute(hwnd,36,ink,4)); // CAPTION_COLOR / TEXT_COLOR
        int back=kit.BackdropType(GlassWindowRole.Main);
        bool applied=DwmSetWindowAttribute(hwnd,38,back,4)>=0&&!kit.Solid;
        var margins=new GlassMargins{Left=applied?-1:0};
        bool glass=DwmExtendFrameIntoClientArea(hwnd,margins)>=0&&applied;
        if(HwndSource.FromHwnd(hwnd) is {} source)source.CompositionTarget.BackgroundColor=
            glass?Colors.Transparent:kit.Raised is SolidColorBrush brush?brush.Color:SystemColors.WindowColor;
        return glass;
    }
}