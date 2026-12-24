using System.Windows.Media.Effects;

namespace GlassKit.DesignGallery;

static class Wallpaper
{
    public static ImageSource Create(int id)
    {
        var photo = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web/Wallpaper/ThemeC/img29.jpg");
        if (id == 3 && File.Exists(photo)) return new BitmapImage(new Uri(photo));
        var tones = id switch {
            0 => "FCF8F1 B2C7D6 DAE7EE 95A9BB FFFFFF C2CBD5 EDF2F5 BACCD9 FFFFFF",
            1 => "101A2D 395064 728FA0 142337 182131 446782 08101F 28394A 091422",
            4 => string.Join(" ",Enumerable.Repeat("717C87",9)),
            _ => "174060 76D6D1 FFB699 D46351 F9D6A9 338CA4 123551 397A92 0B253D"
        };
        var p = tones.Split();
        var group = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(0,0,1200,800)) };
        using (var d = group.Open())
        {
            d.DrawRectangle(Fade(p[0],p[1],28),null,new Rect(0,0,1200,800));
            void Layer(string data,int a,int b,double angle)
            {
                var gradient = Fade(p[a],p[b],angle);
                d.DrawGeometry(gradient,null,Geometry.Parse(data));
            }
            Layer("M-5 630 C330 250 530 500 775 126 Q900 -72 1205 -70 V805 H-5Z",2,3,68);
            Layer("M-5 680 C400 410 558 660 856 142 Q990 -80 1205 -40 V805 H-5Z",4,2,18);
            Layer("M-5 395 C300 176 465 731 843 385 Q1030 174 1205 210 V805 H-5Z",5,6,56);
            Layer("M-5 448 C265 233 470 740 857 405 Q1080 205 1205 243 V805 H-5Z",7,8,90);
            Layer("M-5 817 Q288 575 632 598 C965 630 983 288 1205 290 V810Z",8,5,-25);
        }
        group.Freeze();
        return new DrawingImage(group);
    }

    // One static soft-focus copy per scene. No screen readback or frame callback.
    public static void Install(Grid stage, Kit kit, int id)
    {
        var original = Create(id);
        var wallpaper = new ImageBrush(original) { Stretch = Stretch.Fill };
        stage.Background = wallpaper;
        if (kit.Solid) return;
        var blur = kit.Finish switch { Material.Optical => 9, Material.Hybrid => 24, Material.Frosted => 37, _ => 18 };
        var sample = new Border { Background = wallpaper, Effect = new BlurEffect { Radius = blur } };
        sample.Measure(new Size(720,480));
        sample.Arrange(new Rect(0,0,720,480));
        var bitmap = new RenderTargetBitmap(720,480,96,96,PixelFormats.Pbgra32);
        bitmap.Render(sample);
        bitmap.Freeze();
        kit.Backdrop = target =>
        {
            void Align()
            {
                if (!target.IsDescendantOf(stage) || stage.ActualWidth == 0) return;
                var r = target.TransformToAncestor(stage).TransformBounds(new Rect(target.RenderSize));
                target.Background = new ImageBrush(bitmap) { Viewbox = new Rect(r.X/stage.ActualWidth,r.Y/stage.ActualHeight,
                    r.Width/stage.ActualWidth,r.Height/stage.ActualHeight), Stretch = Stretch.Fill };
            }
            target.Loaded += (_,_) => Align();
            target.SizeChanged += (_,_) => Align();
            stage.SizeChanged += (_,_) => Align();
        };
    }
}
