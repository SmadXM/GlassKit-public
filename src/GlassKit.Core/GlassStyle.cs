namespace GlassKit.Core;

/// <summary>Finish (density) is independent of the Pearl/Twilight luminance theme and effect cost.</summary>
public enum GlassStyle { Liquid = 0, Frosted = 1, Graphite = 2 }

public readonly record struct SurfaceInk(uint Text, uint Subtle, uint Accent, uint Recess, uint Base)
{
    public static SurfaceInk For(GlassStyle style,bool light){
        uint surface=(style,light) switch{
            (GlassStyle.Frosted,true)=>0xF0EFF0,(GlassStyle.Frosted,false)=>0x2B292D,
            (GlassStyle.Graphite,true)=>0xDFDDE0,(GlassStyle.Graphite,false)=>0x252427,
            (_,true)=>0xF6F4F5,_=>0x242226
        };
        return light?new(0x26232B,0x5A555E,0x6355AA,0x342E38,surface):
            new(0xF8F6F5,0xC9C4C6,0xBCB8FD,0xF2EEF2,surface);
    }
    public static double Density(GlassStyle style,bool light,Effects effects)=>effects==Effects.Eco?1:
        (style,effects==Effects.Glass,light) switch{
            (GlassStyle.Frosted,true,true)=>.80,(GlassStyle.Frosted,true,false)=>.81,
            (GlassStyle.Frosted,false,true)=>.86,(GlassStyle.Frosted,false,false)=>.87,
            (GlassStyle.Graphite,true,true)=>.91,(GlassStyle.Graphite,true,false)=>.92,
            (GlassStyle.Graphite,false,true)=>.94,(GlassStyle.Graphite,false,false)=>.95,
            (_,true,true)=>.63,(_,true,false)=>.67,(_,false,true)=>.72,_=>.74
        };
}
