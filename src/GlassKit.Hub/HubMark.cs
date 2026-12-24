using System.Windows;
using System.Windows.Media;

namespace GlassKit.Hub;

// An open G folded from three panes; the native .ico uses these very same outlines.
internal static class HubMark
{
    internal static readonly string[] Faces=[
        "M2,9 L16,1 27,7.3 21.8,10.3 16,7 7.3,12 Z",
        "M2,10.2 L7,13.1 7,20.8 15.1,25.5 15.1,31.2 2,23.5 Z",
        "M16.2,25.5 L25,20.4 25,16 19.2,19.4 14.3,16.5 30,7.5 30,23.5 16.2,31.5 Z"
    ];
    internal static DrawingImage Icon(Kit kit)
    {
        Brush[] colors=kit.Contrast?[kit.Text,kit.Text,kit.Text]:
            kit.Dark?[Kit.Ink("D4CFFF"),Kit.Ink("ADA0E8"),Kit.Ink("9383CF")]:
                     [Kit.Ink("A89AD9"),Kit.Ink("7866AE"),Kit.Ink("594D89")];
        var g=new DrawingGroup();using(var dc=g.Open()){
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,32,32));
            for(int i=0;i<Faces.Length;i++)dc.DrawGeometry(colors[i].CloneCurrentValue(),null,Geometry.Parse(Faces[i]));
        }
        var image=new DrawingImage(g);image.Freeze();return image;
    }
}
