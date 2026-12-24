namespace GlassKit.Dock;

// Shared finite tween for the fixed Start/Search targets. Mouse movement only
// retargets it; the existing Dock timer stops once the two controls settle.
internal struct UtilityHover
{
    internal const int TransitionMs=145;
    private int target;
    private long started;
    private float fromStart,fromSearch;
    public float Start,Search;
    public bool Running{get;private set;}
    public bool Aim(int id,long now,bool animate){
        int next=id==0?1:id==89?2:0;
        if(!animate){
            bool changed=Start!=(next==1?1:0)||Search!=(next==2?1:0)||Running;
            target=next;Running=false;
            Start=next==1?1:0;Search=next==2?1:0;
            return changed;
        }
        if(next==target)return false;
        Step(now);fromStart=Start;fromSearch=Search;started=now;target=next;Running=true;
        return true;
    }
    public bool Step(long now){
        if(!Running)return false;
        float t=Math.Clamp((now-started)/(float)TransitionMs,0,1);
        float u=1-(1-t)*(1-t)*(1-t);
        Start=fromStart+((target==1?1:0)-fromStart)*u;
        Search=fromSearch+((target==2?1:0)-fromSearch)*u;
        if(t==1){
            Start=target==1?1:0;Search=target==2?1:0;Running=false;
        }
        return Running;
    }
}

sealed partial class Dock
{
    UtilityHover toolsHover;
    internal static Box UtilityHitbox(int id,int height)=>id==0?new(5,3,39,height-6):new(44,3,38,height-6);
    internal static int UtilityAt(float x,float y,int height)=>UtilityHitbox(0,height).Contains(x,y)?0:
        UtilityHitbox(89,height).Contains(x,y)?89:-1;
    internal static float MagnifyPeak(int intensity)=>intensity switch{0=>.45f,2=>.60f,_=>.53f};
    internal static Box StartTile(int tile,int height,float progress,float peak,float dpiScale=1){
        // A single symmetric 2x2 grid in physical pixels: all four quads have
        // identical integer dimensions and spacing throughout the hover tween.
        // No raster resampling or rounded corners on the Windows mark.
        float dpi=float.IsFinite(dpiScale)&&dpiScale>0?dpiScale:1;
        float growth=Math.Clamp(progress,0,1)*peak,s=1+growth;
        // A recognizable single window, not four separated tiles. Keep the
        // thin cross while enlarging the mark; hover opens it by at most one
        // physical pixel on the supported DPI range, without softening edges.
        int cell=Math.Max(1,(int)MathF.Round(9f*s*dpi));
        int gap=Math.Max(1,(int)MathF.Round((1.3f+growth*.8f)*dpi));
        int span=cell*2+gap;
        int left=(int)MathF.Round(24.5f*dpi-span/2f);
        int top=(int)MathF.Round(height*.5f*dpi-span/2f);
        int col=tile%2,row=tile/2;
        return new((left+col*(cell+gap))/dpi,(top+row*(cell+gap))/dpi,cell/dpi,cell/dpi);
    }
    internal static (Box Lens,float StemX,float StemY,float EndX,float EndY,float Scale) SearchGlyph(int height,float progress,float peak){
        float mid=height*.5f,scale=1+progress*peak;
        // Shape.Outline has a fixed 1.5-DIP stroke; Shape.Line has round
        // caps. Start the handle at the ring's outer 45-degree edge so its
        // cap overlaps the ring without intruding into the clear aperture.
        float tangent=(6*scale+.75f)/MathF.Sqrt(2);
        return (new(61-6*scale,mid-2-6*scale,12*scale,12*scale),
            61+tangent,mid-2+tangent,61+10*scale,mid-2+10*scale,scale);
    }
    static uint MixInk(uint a,uint b,float t){
        uint Channel(int shift)=>(uint)Math.Round((int)((a>>shift)&255)+((int)((b>>shift)&255)-(int)((a>>shift)&255))*t);
        return (Channel(16)<<16)|(Channel(8)<<8)|Channel(0);
    }
    static uint WindowsTile(int index)=>index switch{0=>0xf25022,1=>0x7fba00,2=>0x00a4ef,_=>0xffb900};
    internal static void PaintUtilities(ref Canvas c,int height,float start,float search,float peak,uint ink,uint accent,uint inset,
        int focused=-1,int pressed=-1,bool contrast=false,float dpiScale=1){
        float cy=height*.5f;
        c.Add(Shape.Fill,new(6,7,76,height-14),12,inset,.12f);
        // The shared utility island is sufficient: only the glyph grows and
        // changes color on hover. Keep an unfilled outline for keyboard focus.
        void FocusOutline(ref Canvas draw,int id,int x){
            if(focused==id)draw.Add(Shape.Outline,new(x,cy-15,33,30),10,accent,pressed==id?1f:.8f);
        }
        FocusOutline(ref c,0,8);
        FocusOutline(ref c,89,45);
        for(int i=0;i<4;i++){
            Box tile=StartTile(i,height,start,peak,dpiScale);
            c.Add(Shape.Fill,tile,0,contrast?ink:MixInk(ink,WindowsTile(i),start));
        }
        var g=SearchGlyph(height,search,peak);
        uint searchInk=contrast?ink:MixInk(ink,accent,.63f*search);
        c.Add(Shape.Outline,g.Lens,6*g.Scale,searchInk);
        c.Line(g.StemX,g.StemY,g.EndX,g.EndY,searchInk,1.8f*g.Scale);
    }
    void AimUtilities(int id){
        if(!toolsHover.Aim(id,Environment.TickCount64,Motion))return;
        if(Motion)Transition();else Redraw();
    }
}
