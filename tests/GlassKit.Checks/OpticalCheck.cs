using GlassKit.Core;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Design;

internal static class OpticalCheck
{
    static double[] RGB(uint x)=>new[]{(double)(byte)(x>>16),(double)(byte)(x>>8),(double)(byte)x};
    static double[] Mix(uint color,double opacity,double[] back)=>RGB(color).Select((v,i)=>opacity*v+(1-opacity)*back[i]).ToArray();
    static double Lum(double[] x){
        static double F(double v){v/=255;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}
        return F(x[0])*.2126+F(x[1])*.7152+F(x[2])*.0722;
    }
    static double Contrast(double[] a,double[] b){double x=Lum(a),y=Lum(b);return(Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
    internal static void Require(bool good,string message){if(!good)throw new InvalidOperationException(message);}
    internal static void Run(string output){
        Directory.CreateDirectory(output);
        var report=new List<string>();
        double worstMain=100,worstPlate=100,worstNative=100;
        foreach(var style in Enum.GetValues<GlassStyle>())
        foreach(bool light in new[]{true,false}){
            var palette=SurfaceInk.For(style,light);
            Require(palette.Text==(light?0x26232Bu:0xF8F6F5u)&&palette.Accent==(light?0x6355AAu:0xBCB8FDu),
                "Legacy blue material, missing approved Pearl/Twilight tokens: "+style+"/"+light);
            var theme=light?Theme.Light:Theme.Dark;
            foreach(var effect in new[]{Effects.Glass,Effects.Balanced,Effects.Eco}){
                var k=new Kit(theme,effect,Material.Hybrid,false,style:style);
                bool opaque=k.Solid;int main=k.BackdropType(GlassWindowRole.Main),fly=k.BackdropType(GlassWindowRole.Transient);
                Require(main==(opaque?1:2)&&fly==(opaque?1:3),"Backdrop role/fallback.");
                var density=SurfaceInk.Density(style,light,effect);
                var actual=((SolidColorBrush)k.Shell).Color;
                Require(k.Contrast||opaque&&actual.A==255||!opaque&&Math.Abs(actual.A/255d-density)<.005,"Shell density mismatch.");
                foreach(uint backdrop in new[]{0x000000u,0xFFFFFFu,0x8A7B91u,0xC8B3A1u,0x68818Au}){
                    var baseColor=Mix(palette.Base,density,RGB(backdrop));
                    var plate=Mix(light?0xFCFAFCu:0x1C1A1Du,light?.64:.54,baseColor);
                    var native=Kit.NativeInk(style,light,false);
                    double a=Contrast(RGB(palette.Text),baseColor),b=Contrast(RGB(palette.Subtle),plate),c=Contrast(RGB(native.Subtle),baseColor);
                    worstMain=Math.Min(worstMain,a);worstPlate=Math.Min(worstPlate,b);worstNative=Math.Min(worstNative,c);
                    Require(a>=4.5&&b>=4.5&&c>=4.5,$"Contrast {style}/{theme}/{effect}: primary {a:F3}, plate {b:F3}, native {c:F3}");
                }
                report.Add($"{style}/{theme}/{effect}: shell {density:F2}; Mica/Acrylic requested {main}/{fly}; fallback {opaque}");
            }
            var hc=new Kit(theme,Effects.Glass,Material.Hybrid,false,highContrast:true,style:style);
            Require(hc.Solid&&!hc.Motion&&hc.ContentPlate==SystemColors.WindowBrush&&hc.BackdropType(GlassWindowRole.Transient)==1,"HC fallback.");
        }
        report.Add($"PASS minimum modeled text contrast: shell {worstMain:F2}, content plate {worstPlate:F2}, native compact {worstNative:F2}. WCAG sRGB composition on extreme and palette backgrounds; not a claim about actual desktop pixels.");
        File.WriteAllLines(Path.Combine(output,"optical-checks.txt"),report);
        Console.WriteLine(report[^1]);
    }
}
