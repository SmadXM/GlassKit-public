using System.Windows;
using System.Windows.Media;

namespace GlassKit.Design;

/// <summary>Original 32-unit clipboard mark. Layers are shared with the authored multi-size ICO.</summary>
public static class ClipboardMark
{
    public const string DisplayName="Glass Clipboard";
    // x, y, width, height, radius, ink (0 board, 1 paper, 2 clip & lettering).
    // Behind the separate sheet, the rounded board meets the domed spring clip.
    static readonly (int X,int Y,int W,int H,int R,int Ink)[] Parts=[
        (4,5,24,26,4,0),
        (7,8,18,20,2,1),
        (12,1,8,8,4,2),
        (9,4,14,6,2,2),
        (15,3,2,2,1,1),
        (10,14,12,2,1,2),
        (10,19,8,2,1,2)
    ];

    public static DrawingImage Icon(Kit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        // Freeze copies only; never freeze another component's theme brushes.
        Brush[] inks=[kit.Text.CloneCurrentValue(),kit.Raised.CloneCurrentValue(),
            (kit.Contrast?kit.Text:kit.Accent).CloneCurrentValue()];
        var group=new DrawingGroup();
        using(var dc=group.Open()){
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
            foreach(var p in Parts)
                dc.DrawRoundedRectangle(inks[p.Ink],null,new Rect(p.X,p.Y,p.W,p.H),p.R,p.R);
        }
        var image=new DrawingImage(group);image.Freeze();return image;
    }
}
