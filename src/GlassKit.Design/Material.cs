using GlassKit.Core;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;

namespace GlassKit.Design;

public enum Material { Optical, Frosted, Obsidian, Hybrid }
public enum AccentMode { Neutral, Windows, Custom }

public partial class Kit
{
    public static bool Preference(string name) =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1) is 1;

    public static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString("#"+hex);
    public static SolidColorBrush Ink(string hex) => new(ColorOf(hex));
    public static LinearGradientBrush Fade(string a, string b, double angle = 90) =>
        new(ColorOf(a), ColorOf(b), angle);

    public readonly bool Dark, Motion, Solid, Contrast;
    public readonly Material Finish;
    public readonly Effects Profile;
    public Brush Text { get; private set; }
    public Brush Secondary { get; private set; }
    public Brush Muted { get; private set; }
    public readonly Brush Accent, Inset, Track, Raised, Edge, Success, Warning, Error, Info;
    readonly Brush normalText,normalSecondary;
    public bool LiquidReadingInk {get;private set;}
    public static uint ReadingSecondaryRgb(bool dark)=>dark?0xE7E4EAu:0x3C3742u;
    // Explicit, local opt-in by the Center renderer only. Every other Kit
    // consumer retains its original brushes; mode changes restore references.
    public void SetLiquidReadingInk(bool requested){
        bool enabled=requested&&Style==GlassStyle.Liquid&&!Solid&&!Contrast;
        if(enabled==LiquidReadingInk)return;
        LiquidReadingInk=enabled;
        Text=normalText;
        Secondary=enabled?ColorInk(ReadingSecondaryRgb(Dark)):normalSecondary;
        Muted=Secondary;
    }
    public readonly double Transparency;
    public readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI Variable, Segoe UI");
    public Action<Border>? Backdrop;
    public bool NativeBackdrop, NativeWindow;
    public Kit(Theme theme, Effects effects, Material material, bool animate = true,
        double transparency = 85, AccentMode accent = AccentMode.Neutral, string custom = "DA875C", bool highContrast = false, GlassStyle style = GlassStyle.Liquid)
    {
        Style = Enum.IsDefined(style) ? style : GlassStyle.Liquid;
        Contrast = SystemParameters.HighContrast || highContrast;
        Dark = Contrast ? SystemColors.WindowColor.R < 128 : theme == Theme.Dark ||
            (theme == Theme.System && !Preference("AppsUseLightTheme"));
        Profile = effects;
        Finish = material;
        Transparency = transparency / 100;
        Motion = animate && SystemParameters.ClientAreaAnimation && effects != Effects.Eco && !Contrast;
        Solid = Contrast || effects == Effects.Eco || !Preference("EnableTransparency") ||
            !OperatingSystem.IsWindowsVersionAtLeast(10,0,22621) || SystemParameters.IsRemoteSession ||
            RenderCapability.Tier < 0x20000 || transparency == 0;
        Brush Tone(string dark, string light, Brush hc) => Contrast ? hc : Ink(Dark ? dark : light);
        var ink=SurfaceInk.For(Style,!Dark);
        Text=Contrast?SystemColors.WindowTextBrush:ColorInk(ink.Text);
        Secondary=Contrast?Text:ColorInk(ink.Subtle);
        Muted=Secondary;normalText=Text;normalSecondary=Secondary;
        Accent = Contrast ? SystemColors.HighlightBrush : accent switch {
            AccentMode.Windows => new SolidColorBrush(SystemParameters.WindowGlassColor with { A = 255 }),
            AccentMode.Custom => Ink(custom),
            _ => ColorInk(ink.Accent)
        };
        Edge = Tone("28F7F2F5","283A343C",Text);
        Inset = Tone("12FAF7F9","0D322C34",SystemColors.WindowBrush);
        Raised = Contrast ? SystemColors.WindowBrush : ColorInk(ink.Base);
        Track = Tone("62CCC6CF","55494150",Text);
        Success = Tone("A1CEAD","34644A",Text);
        Warning = Tone("F2BBAC","89412F",Text);
        Error = Tone("F5A7AD","9D3847",Text);
        Info = Accent;
        (Shell,CardFill,Selection,Rim,ContentPlate)=Layers();
    }

    public Grid GlassSurface(FrameworkElement content, double width, double radius = Tokens.PanelRadius, double padding = Tokens.Padding)
    {
        if(NativeWindow)radius=0;
        var grid=new Grid{Width=width};var shape=new CornerRadius(Math.Max(0,radius));
        if(!Solid&&Backdrop!=null){
            var shadow=new Border{CornerRadius=shape,Background=Brushes.Black,Opacity=Dark?.21:.12,
                Effect=new DropShadowEffect{BlurRadius=20,Direction=270,ShadowDepth=4,Opacity=.8,Color=Colors.Black}};
            grid.Children.Add(shadow);
            var host=new Border{CornerRadius=shape};Backdrop(host);grid.Children.Add(host);
        }
        grid.Children.Add(new Border{CornerRadius=shape,Background=Solid||(Backdrop==null&&!NativeBackdrop)?Raised:Shell,
            BorderBrush=NativeWindow?null:Rim,BorderThickness=new Thickness(NativeWindow?0:1),
            Padding=new Thickness(Math.Max(0,padding-(NativeWindow?0:1))),Child=content});
        return grid;
    }

    public void Tween(Animatable target, DependencyProperty prop, double value, int ms, bool close = false)
    {
        double start = (double)target.GetValue(prop);
        target.BeginAnimation(prop, null);
        target.SetValue(prop, value);
        if (Motion) target.BeginAnimation(prop, Curve(start, value, ms, close));
    }

    public static DoubleAnimation Curve(double from, double to, int ms, bool close = false) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { FillBehavior = FillBehavior.Stop,
            EasingFunction = new CubicEase { EasingMode = close ? EasingMode.EaseIn : EasingMode.EaseOut } };
}
