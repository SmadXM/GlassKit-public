using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Controls;

namespace GlassKit.Design;

public partial class Kit
{
    private static readonly Dictionary<string,string> Paths = new()
    {
        ["layers"]="M2 8L12 3 22 8 12 13Z M2 12L12 17 22 12 M2 16L12 21 22 16",
        ["bell"]="M5 16L7 13V9A5 5 0 0 1 17 9V13L19 16Z M10 19Q12 22 14 19",
        ["moon"]="M20 15.5A9 9 0 1 1 8.5 4A7.5 7.5 0 0 0 20 15.5Z",
        ["widgets"]="M3 4H12V13H3Z M16 4H21V9H16Z M16 13H21V20H16Z M3 17H12V20H3Z",
        ["link"]="M9 8L11 6Q15 2 19 6Q23 10 18 14L16 16 M15 16L13 18Q9 22 5 18Q1 14 6 10L8 8 M8 16L16 8",
        ["look"]="M2 12Q6 5 12 5Q18 5 22 12Q18 19 12 19Q6 19 2 12Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12Z",
        ["search"]="M16 16L21 21 M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10Z",
        ["audio"]="M3 10V14 M7.5 6V18 M12 2V22 M16.5 8V16 M21 5V19",
        ["sound"]="M3 9H7L12 5V19L7 15H3Z M16 9Q19 12 16 15 M19 6Q25 12 19 18",
        ["mute"]="M3 9H7L12 5V19L7 15H3Z M16 10L21 15 M21 10L16 15",
        ["head"]="M3 14V12A9 9 0 0 1 21 12V14 M3 14Q3 12 7 12V20Q3 20 3 18Z M21 14Q21 12 17 12V20Q21 20 21 18Z",
        ["mic"]="M9 6A3 3 0 0 1 15 6V12A3 3 0 0 1 9 12Z M5 11A7 7 0 0 0 19 11 M12 18V22",
        ["down"]="M6 9L12 15 18 9", ["check"]="M4 13L9 18 20 6", ["close"]="M6 6L18 18 M6 18L18 6",
        ["reset"]="M4 10A8.5 8.5 0 1 1 5 17 M4 4V10H10",
        ["dock"]="M3 12Q3 10 5 10H19Q21 10 21 12V18H3Z M7 14V15 M12 14V15 M17 14V15 M8 5H16",
        ["drop"]="M3 14V19Q3 21 5 21H19Q21 21 21 19V14 M12 3V15 M7 10L12 15 17 10",
        ["island"]="M7 6H17A6 6 0 0 1 17 18H7A6 6 0 0 1 7 6Z M7 11V13 M11 9V15 M15 11V13",
        ["home"]="M3 10L12 3 21 10V20H15V14H9V20H3Z",
        ["modules"]="M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z",
        ["paint"]="M12 3A9 9 0 1 0 21 12A9 9 0 0 0 12 3 M12 3V21 M16 7V17",
        ["performance"]="M3 18V13 M9 18V5 M15 18V10 M21 18V3",
        ["keys"]="M2 5H22V19H2Z M6 10H7 M11 10H12 M16 10H17 M8 15H16",
        ["info"]="M12 3A9 9 0 1 0 21 12A9 9 0 0 0 12 3 M12 11V16 M12 7V7.3",
        ["alert"]="M12 3L22 20H2Z M12 10V13 M12 16V16.3",
        ["network"]="M3 9Q12 1 21 9 M6 13Q12 7 18 13 M9 17Q12 14 15 17 M12 20V20.1",
        ["network-wired"]="M3 5H21V16H3Z M12 16V20 M7 20H17 M8 10H16",
        ["network-off"]="M3 9Q8 5 13 5 M17 6L21 9 M6 13Q9 10 12 10 M9 17Q12 14 15 17 M12 20V20.1 M3 3L21 21",
        ["bluetooth"]="M7 6L17 16 12 21V3L17 8 7 18",
        ["bluetooth-off"]="M7 6L17 16 12 21V3L17 8 7 18 M3 3L21 21",
        ["battery"]="M3 6H20V18H3Z M22 10V14 M7 10V14 M10 10V14 M13 10V14 M16 10V14",
        ["battery-half"]="M3 6H20V18H3Z M22 10V14 M7 10V14 M10 10V14",
        ["battery-low"]="M3 6H20V18H3Z M22 10V14 M7 10V14",
        ["power"]="M12 3V11 M7 5A8 8 0 1 0 17 5",
        ["settings"]="M3 7H7 M12 7H21 M3 17H12 M17 17H21 M7 7A2.5 2.5 0 1 0 12 7A2.5 2.5 0 1 0 7 7 M12 17A2.5 2.5 0 1 0 17 17A2.5 2.5 0 1 0 12 17",
        ["pause"]="M8 5H10V19H8Z M15 5H17V19H15Z", ["play"]="M7 4L20 12 7 20Z",
        ["next"]="M5 6L15 12 5 18Z M18 6V18", ["back"]="M19 6L9 12 19 18Z M6 6V18",
        ["file"]="M5 3H14L19 8V21H5Z M14 3V8H19 M9 13H15 M9 17H13",
        ["photo"]="M3 4H21V20H3Z M3 16L9 10 15 16 18 13 21 16 M15 8H16",
        ["clock"]="M12 3A9 9 0 1 0 21 12A9 9 0 0 0 12 3 M12 7V12L16 14",
        ["folder"]="M2 6H9L12 9H22L20 19H4Z M3 10H21",
        ["logo"]="M3 8L12 3 21 8 12 13Z M3 12L12 17 21 12 M3 16L12 21 21 16",
        ["music"]="M9 17V6L20 3V15 M9 17A3 2.5 0 1 1 3 17A3 2.5 0 1 1 9 17 M20 15A3 2.5 0 1 1 14 15A3 2.5 0 1 1 20 15"
    };

    public Viewbox Icon(string name, double size = 20, Brush? ink = null)
    {
        if(name=="clipboard")return new Viewbox{Width=size,Height=size,Child=new Image{Source=ClipboardMark.Icon(this),Width=24,Height=24}};
        var path = new Path { Data = Geometry.Parse(Paths[name]), Stroke = ink ?? Text,
            StrokeThickness = size <= 18 ? 1.9 : 1.7, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Fill = name is "play" or "pause" or "back" or "next" ? ink ?? Text : null };
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } } };
    }
}
