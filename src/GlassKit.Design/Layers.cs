using GlassKit.Core;
using System.Windows;
using System.Windows.Media;

namespace GlassKit.Design;

public enum GlassWindowRole { Main, Transient }

public partial class Kit
{
    // One immutable, neutral shell film. Ordinary groups are flat; only the outer edge catches light.
    public GlassStyle Style { get; }
    public Brush Shell { get; }
    // Clear is an optical chrome role, not a second translucent reading panel.
    // Only the Liquid finish with a real native backdrop uses the lighter film.
    // Eco/Graphite/Frosted and accessibility retain their existing coverage.
    public static double ChromeDensity(GlassStyle style,bool light,Effects effects){
        double regular=SurfaceInk.Density(style,light,effects);
        return style==GlassStyle.Liquid&&effects==Effects.Glass?Math.Max(light?.52:.57,regular-.10):regular;
    }
    public Brush ClearChrome=>Solid?Raised:ColorInk(SurfaceInk.For(Style,!Dark).Base,
        1-(1-ChromeDensity(Style,!Dark,Profile))*Math.Clamp(Transparency/.85,0,1));
    public Brush CardFill { get; }
    public Brush Selection { get; }
    public Brush Rim { get; }
    public Brush ContentPlate { get; }
    public int BackdropType(GlassWindowRole role)=>Solid?1:role==GlassWindowRole.Transient?3:2;

    public static SurfaceInk NativeInk(GlassStyle style,bool light,bool? contrast=null){
        if(!(contrast??SystemParameters.HighContrast)){
            var palette=SurfaceInk.For(style,light);
            // Tiny native edge panels have no text plate: keep secondary and accent visible over an extreme wallpaper.
            return style switch{
                GlassStyle.Liquid=>palette with{Subtle=light?0x322D35u:0xF5F2F1u,Accent=light?0x463978u:0xD5D1FFu},
                GlassStyle.Frosted=>palette with{Subtle=light?0x504B54u:0xD4CED2u},
                GlassStyle.Graphite when light=>palette with{Subtle=0x565159},_=>palette};
        }
        static uint RGB(Color c)=>(uint)((c.R<<16)|(c.G<<8)|c.B);
        uint text=RGB(SystemColors.WindowTextColor);
        return new(text,text,RGB(SystemColors.HighlightColor),text,RGB(SystemColors.WindowColor));
    }
    static SolidColorBrush ColorInk(uint rgb,double coverage=1){
        var b=new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(Math.Round(coverage*255),0,255),(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        b.Freeze();return b;
    }
    (Brush Shell,Brush Card,Brush Selection,Brush Rim,Brush Plate) Layers(){
        if(Contrast)return(SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.ControlBrush,SystemColors.WindowTextBrush,SystemColors.WindowBrush);
        var ink=SurfaceInk.For(Style,!Dark);
        if(Solid)return(Raised,ColorInk(Dark?0x353236u:0xF4F2F4u),ColorInk(Dark?0x48424Fu:0xE5DEECu),Edge,Raised);
        var density=SurfaceInk.Density(Style,!Dark,Profile);
        // Keep the readable floor at the default setting; lowering transparency increases coverage.
        density=1-(1-density)*Math.Clamp(Transparency/.85,0,1);
        var shell=ColorInk(ink.Base,density);
        var plane=ColorInk(Dark?0x1C1A1Du:0xFCFAFCu,Dark?.54:.64);
        var card=ColorInk(Dark?0x272429u:0xFDFBFDu,Dark?.50:.60);
        var selected=ColorInk(Dark?0x625B70u:0xD9D0E3u,Dark?.63:.73);
        var rim=new LinearGradientBrush{StartPoint=new(.08,0),EndPoint=new(.93,1)};
        rim.GradientStops.Add(new(Color.FromArgb((byte)(Dark?67:166),255,255,255),0));
        rim.GradientStops.Add(new(Color.FromArgb((byte)(Dark?21:48),249,247,247),.27));
        rim.GradientStops.Add(new(Color.FromArgb((byte)(Dark?29:32),Dark?(byte)228:(byte)79,Dark?(byte)226:(byte)70,Dark?(byte)230:(byte)83),1));
        rim.Freeze();return(shell,card,selected,rim,plane);
    }
}
