namespace GlassKit.Dock;

sealed partial class Dock
{
    // One finite timer drives layout and hit testing. No polling on a stationary pointer.
    const int MaxTiles=29;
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
    bool SetGrowth(float blend){
        bool moving=false;
        float peak=Config.Icon*MagnifyPeak(Config.Bar.Intensity);
        if(PaddingPixels==0)peak=Math.Min(peak,Math.Max(0,Height-Config.Icon-10));
        for(int i=0;i<slots.Length;i++){
            float distance=float.IsNaN(pointer)?3:Math.Abs(pointer-(StartX(i)+pitch/2f))/pitch;
            float target=distance>=3?0:peak*MathF.Exp(-1.22f*MathF.Pow(distance,1.22f))*(distance<=2?1:3-distance);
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
            float size=Config.Icon+growth[i];
            if(layout<1){
                if(previousCenters.TryGetValue(slots[i].App.Key,out float old))
                    baseX+=(old+Width/2f-baseX)*(1-layout);
                else size*=layout;
            }
            if(i==press)size*=1-.09f*MathF.Sin(Math.Clamp((now-pressTime)/155f,0,1)*MathF.PI);
            float bounce=i==launch?4*MathF.Sin(Math.Clamp((now-launchTime)/235f,0,1)*MathF.PI):0;
            sizes[i]=size;
            float bottom=Math.Min(Height-8,(Height+Config.Icon)/2f-2);
            tops[i]=Math.Max(PaddingPixels==0?1:-31,bottom-size-bounce-growth[i]*.15f);
            centers[i]=baseX;
        }
        if(layout==1){
            int focus=0;
            for(int i=1;i<slots.Length;i++)if(growth[i]>growth[focus])focus=i;
            float Gap(int i)=>(sizes[i]+sizes[i+1])/2+3;
            for(int i=focus-1;i>=0;i--)centers[i]=Math.Min(centers[i],centers[i+1]-Gap(i));
            for(int i=focus+1;i<slots.Length;i++)centers[i]=Math.Max(centers[i],centers[i-1]+Gap(i-1));
            if(slots.Length>0){
                float shift=Math.Max(0,FirstTile-4+sizes[0]/2-centers[0]);
                for(int i=0;i<slots.Length&&shift>0;i++){
                    centers[i]+=shift;
                    if(i+1<slots.Length)shift=Math.Max(0,centers[i]+Gap(i)-centers[i+1]);
                }
                shift=Math.Max(0,centers[slots.Length-1]+sizes[slots.Length-1]/2+3-Width+(total>capacity?68:0));
                for(int i=slots.Length-1;i>=0&&shift>0;i--){
                    centers[i]-=shift;
                    if(i>0)shift=Math.Max(0,centers[i-1]+Gap(i-1)-centers[i]);
                }
            }
        }
        for(int i=0;i<slots.Length;i++){
            float left=i==0?FirstTile-4:(centers[i-1]+centers[i])/2;
            float right=i+1==slots.Length?Width-(total>capacity?68:4):(centers[i]+centers[i+1])/2;
            float top=Math.Min(1,tops[i]);
            var bounds=new Box(left,top,Math.Max(0,right-left),Height-top-1);
            DockTilePress.UpdateHitbox(Items,i+1,bounds,mousePress);
        }
    }
    void PaintDepartures(ref Canvas c){
        float size=Config.Icon*(1-layout);
        if(size<1)return;
        foreach(var old in leaving){
            float x=Math.Clamp(old.X+Width/2f,48,Width-8);
            DrawIcon(ref c,old.Tile,new(x-size/2,Height/2f-2-size/2,size,size));
        }
    }
}
