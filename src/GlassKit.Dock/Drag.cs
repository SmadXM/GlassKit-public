namespace GlassKit.Dock;

sealed partial class Dock
{
    float dragX,dragY;
    int previewSplit;
    bool dropPinned;
    readonly float[] destinations=new float[MaxTiles];
    float SlotCenter(int i,int boundary)=>FirstTile+(i+.5f)*pitch+(boundary>0&&i>=boundary?14:0);
    void MoveDrag(float x,float y){
        if(drag<0){
            drag=Pressed-1;DismissCard();dwell.Stop();hot=-1;
            ResetWave();LayoutWave(false);
        }
        if(GetAsyncKeyState(27)<0)cancelDrag=true;
        dragX=Math.Clamp(x,FirstTile-8,Width-Config.Icon/2f);
        dragY=Math.Clamp(y,Config.Icon/2f-(PaddingPixels>0?24:0),Height-Config.Icon/2f);
        int pins=split<0?slots.Length:split;
        float divider=FirstTile+pins*pitch+(pins==0?10:7);
        // Hysteresis prevents flipping groups when the pointer rests on the separator.
        bool pin=x<divider+(insert<0?0:dropPinned?3:-3);
        if(page*capacity>Config.Pins.Length)pin=false;
        if(page*capacity+slots.Length<Config.Pins.Length||slots[drag].Windows.Length==0)pin=true;
        int next=pins+(pin?1:0)-(slots[drag].Pinned?1:0);
        int lo=pin?0:next,hi=pin?next-1:slots.Length-1;
        int dest=Math.Clamp((int)MathF.Floor((x-FirstTile-(!pin&&next>0?14:0))/pitch),lo,hi);
        if(insert==dest&&pin==dropPinned)return;
        insert=dest;dropPinned=pin;previewSplit=next;
        for(int i=0;i<slots.Length;i++){
            int index=i<drag?i:i-1;
            if(index>=insert)index++;
            destinations[i]=SlotCenter(i==drag?insert:index,next);
        }
        if(Motion)Transition();else StepDrag(1);
    }
    bool StepDrag(float blend){
        bool moving=false;
        for(int i=0;i<slots.Length;i++){
            centers[i]+=(destinations[i]-centers[i])*blend;
            if(Math.Abs(centers[i]-destinations[i])<.1f)centers[i]=destinations[i];else moving=true;
        }
        return moving;
    }
    void FinishDrag(float x,float y){
        var item=slots[drag];
        int target=page*capacity+insert;
        bool pin=dropPinned;
        centers[drag]=dragX;
        drag=insert=-1;ResetWave();
        if(cancelDrag||GetAsyncKeyState(27)<0||y<0||y>Height||x<FirstTile-6||x>Width){
            LayoutWave(false);return;
        }
        var entries=ordered.Where(t=>t.App.Key!=item.App.Key).ToList();
        entries.Insert(Math.Clamp(target,0,entries.Count),item with{Pinned=pin});
        var pins=entries.Where(t=>t.Pinned).Select(t=>t.App).ToArray();
        var running=entries.Where(t=>!t.Pinned).Select(t=>t.App.Key)
            .Concat(local.RunningOrder).Distinct(StringComparer.OrdinalIgnoreCase).Take(256).ToArray();
        Ui.BeginInvoke(()=>Apply(local with{Pins=pins,RunningOrder=running}));
    }
}
