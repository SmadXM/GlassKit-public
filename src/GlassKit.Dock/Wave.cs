namespace GlassKit.Dock;

sealed partial class Dock
{
    // One finite timer drives layout and hit testing. No polling on a stationary pointer.
    const int MaxTiles=DockLayout.MaxMacTiles;
    readonly float[] growth=new float[MaxTiles],centers=new float[MaxTiles],sizes=new float[MaxTiles],tops=new float[MaxTiles];
    readonly Dictionary<string,float> previousCenters=new(StringComparer.OrdinalIgnoreCase);
    readonly List<(Tile Tile,float X)> leaving=[];
    float pointer=float.NaN,layout=1;
    long lastFrame,pressTime,layoutTime;
    int press=-1;
    bool ticking;

    void ResetWave(){
        AnimateList(false);ticking=false;pointer=float.NaN;
        Array.Clear(growth);toolsHover=default;layout=1;press=launch=-1;
        leaving.Clear();previousCenters.Clear();
    }
    void CaptureLayout(){
        ResetWave();
        if(!Motion||!Visible||hiding)return;
        for(int i=0;i<slots.Length;i++){
            previousCenters[slots[i].App.Key]=centers[i]-Width/2f;
            leaving.Add((slots[i],centers[i]-Width/2f));
        }
        layoutTime=Environment.TickCount64;layout=0;
    }
    void Aim(float x){
        if(!Config.Bar.Magnify||pointer.Equals(x))return;
        pointer=x;
        if(Motion)Transition();
        else{
            SetGrowth(1);
            LayoutWave(false);
            Redraw();
        }
    }
    void Transition(){
        if(!Motion||Handle==0){press=launch=-1;return;}
        if(ticking)return;
        lastFrame=Environment.TickCount64;ticking=true;AnimateList(true);
    }
    protected override bool AnimationFrame(){
        if(!Motion||hiding){ResetWave();LayoutWave(false);return false;}
        long now=Environment.TickCount64;
        float blend=1-MathF.Exp(-Math.Clamp(now-lastFrame,1,80)/34f);
        lastFrame=now;
        bool utilityMoving=toolsHover.Step(now);
        if(drag>=0)return ticking=StepDrag(blend)|utilityMoving;
        if(layout<1){
            float remaining=Math.Clamp(1-(now-layoutTime)/165f,0,1);
            layout=1-remaining*remaining*remaining;
            if(layout==1){previousCenters.Clear();leaving.Clear();}
        }
        if(now-pressTime>=155)press=-1;
        if(now-launchTime>=235)launch=-1;
        bool moving=utilityMoving||layout<1||press>=0||launch>=0;
        moving|=SetGrowth(blend);
        LayoutWave(false);
        ticking=moving;
        return moving;
    }
    internal static float WaveTarget(float distance,float peak)=>
        distance>=3?0:peak*MathF.Exp(-1.22f*MathF.Pow(distance,1.22f))*(distance<=2?1:3-distance);

    // Keep actual painted icons in the same contiguous strip and order as
    // their input targets, including the list interpolation, not just rest.
    internal static void FitWaveGeometry(Span<float> centers,Span<float> sizes,int focus,float left,float right){
        int n=centers.Length;
        if(n==0)return;
        float available=Math.Max(0,right-left),sum=0;
        for(int i=0;i<n;i++)sum+=sizes[i];
        // Real Dock widths contain all base icons and their pitch. If a
        // smaller transient budget cannot contain the magnified wave, shrink
        // the drawn sizes rather than publishing unreachable/clipped glyphs.
        float gap=Math.Min(3,available/(2*n));
        float budget=Math.Max(0,available-gap*(n-1));
        if(sum>budget&&sum>0)for(int i=0;i<n;i++)sizes[i]*=budget/sum;
        focus=Math.Clamp(focus,0,n-1);
        for(int i=focus-1;i>=0;i--)
            centers[i]=Math.Min(centers[i],centers[i+1]-(sizes[i]+sizes[i+1])/2-gap);
        for(int i=focus+1;i<n;i++)
            centers[i]=Math.Max(centers[i],centers[i-1]+(sizes[i]+sizes[i-1])/2+gap);
        centers[0]=Math.Max(centers[0],left+sizes[0]/2);
        for(int i=1;i<n;i++)
            centers[i]=Math.Max(centers[i],centers[i-1]+(sizes[i]+sizes[i-1])/2+gap);
        centers[n-1]=Math.Min(centers[n-1],right-sizes[n-1]/2);
        for(int i=n-2;i>=0;i--)
            centers[i]=Math.Min(centers[i],centers[i+1]-(sizes[i]+sizes[i+1])/2-gap);
    }

    // Midpoint of the unpainted facing edges, not of unequal icon centres.
    // The old centre bisector claimed visible pixels of larger magnified apps.
    static float FacingBoundary(float c0,float s0,float c1,float s1)=>(c0+s0/2+c1-s1/2)/2;
    internal static Box WaveHitbox(ReadOnlySpan<float> centers,ReadOnlySpan<float> sizes,ReadOnlySpan<float> tops,
        int i,float stripLeft,float stripRight,int height){
        float left=i==0?stripLeft:FacingBoundary(centers[i-1],sizes[i-1],centers[i],sizes[i]);
        float right=i==centers.Length-1?stripRight:FacingBoundary(centers[i],sizes[i],centers[i+1],sizes[i+1]);
        float top=Math.Min(1,tops[i]);
        return new(left,top,Math.Max(0,right-left),height-top-1);
    }

    bool SetGrowth(float blend){
        bool moving=false;
        float peak=layoutIcon*MagnifyPeak(Config.Bar.Intensity);
        if(PaddingPixels==0)peak=Math.Min(peak,Math.Max(0,Height-layoutIcon-10));
        for(int i=0;i<slots.Length;i++){
            float distance=float.IsNaN(pointer)?3:Math.Abs(pointer-(StartX(i)+pitch/2f))/pitch;
            float target=WaveTarget(distance,peak);
            growth[i]+=(target-growth[i])*blend;
            if(Math.Abs(target-growth[i])<.08f)growth[i]=target;
            else moving=true;
        }
        return moving;
    }
    void LayoutWave(bool changed){
        if(changed)leaving.RemoveAll(old=>slots.Any(t=>t.App.Key==old.Tile.App.Key));
        long now=Environment.TickCount64;
        // Redistribute the existing inter-icon space around the wave, keeping both ends fixed.
        for(int i=0;i<slots.Length;i++){
            float baseX=StartX(i)+pitch/2f;
            float size=layoutIcon+growth[i];
            if(layout<1){
                if(previousCenters.TryGetValue(slots[i].App.Key,out float old))
                    baseX+=(old+Width/2f-baseX)*(1-layout);
                else size*=layout;
            }
            if(i==press)size*=1-.09f*MathF.Sin(Math.Clamp((now-pressTime)/155f,0,1)*MathF.PI);
            sizes[i]=size;
            centers[i]=baseX;
        }
        int count=slots.Length,focus=0;
        for(int i=1;i<count;i++)if(growth[i]>growth[focus])focus=i;
        float stripLeft=FirstTile-4,stripRight=Width-(total>capacity?68:4);
        FitWaveGeometry(centers.AsSpan(0,count),sizes.AsSpan(0,count),focus,stripLeft,stripRight);
        for(int i=0;i<count;i++){
            float bounce=i==launch?4*MathF.Sin(Math.Clamp((now-launchTime)/235f,0,1)*MathF.PI):0;
            float bottom=Math.Min(Height-8,(Height+layoutIcon)/2f-2);
            tops[i]=Math.Max(PaddingPixels==0?1:-31,bottom-sizes[i]-bounce-growth[i]*.15f);
        }
        for(int i=0;i<count;i++){
            var bounds=WaveHitbox(centers.AsSpan(0,count),sizes.AsSpan(0,count),tops.AsSpan(0,count),i,stripLeft,stripRight,Height);
            DockTilePress.UpdateHitbox(Items,i+UtilityOffset,bounds,mousePress);
        }
    }
    void PaintDepartures(ref Canvas c){
        float size=layoutIcon*(1-layout);
        if(size<1)return;
        foreach(var old in leaving){
            float x=Math.Clamp(old.X+Width/2f,Utilities?48:FirstTile,Width-8);
            DrawIcon(ref c,old.Tile,new(x-size/2,Height/2f-2-size/2,size,size));
        }
    }
}
