namespace GlassKit.Dock;

// Exercise the same geometry routines the animated Dock publishes to native
// hit testing, without moving the system pointer or creating a live Dock.
internal static class DockWaveHitFixture
{
    internal static void Run(Action<string,bool> check)
    {
        const float epsilon=.002f;
        bool Near(float a,float b)=>Math.Abs(a-b)<epsilon;
        foreach(bool mac in new[]{false,true})
        foreach(int count in new[]{3,6})
        foreach(int icon in new[]{26,36})
        foreach(int intensity in new[]{0,2})
        foreach(bool paged in new[]{false,true})
        foreach(int scale in new[]{100,150,200})
        {
            int pitch=icon+15,first=mac?10:88,split=count/2;
            int width=first+18+pitch*count+14+(paged?60:0);
            float left=first-4,right=width-(paged?68:4),dpi=scale/100f;
            float[] baseline=Enumerable.Range(0,count).Select(i=>first+(i+.5f)*pitch+(i>=split?14:0)).ToArray();
            int focus=count/2;
            bool contained=true,ordered=true,paintOwnsHit=true,heldStable=true;
            foreach(float progress in new[]{0f,.18f,.48f,.78f,1f})
            foreach(bool reversed in new[]{false,true})
            foreach(bool moving in new[]{false,true})
            {
                // Initial layout, partially grown wave, settled wave, immediate
                // no-motion feedback and reordered list interpolation all share production fit.
                float[] sizes=baseline.Select((c,i)=>icon+Dock.WaveTarget(Math.Abs(c-baseline[focus])/pitch,
                    icon*Dock.MagnifyPeak(intensity))*(moving?progress:1)).ToArray();
                var centers=baseline.Select((c,i)=>reversed?baseline[count-1-i]*(1-progress)+c*progress:c).ToArray();
                Dock.FitWaveGeometry(centers,sizes,focus,left,right);
                float[] tops=sizes.Select(s=>Math.Max(-31,43-s)).ToArray();
                var bounds=Enumerable.Range(0,count).Select(i=>Dock.WaveHitbox(centers,sizes,tops,i,left,right,60)).ToArray();
                contained&=Near(bounds[0].X,left)&&Near(bounds[^1].X+bounds[^1].W,right);
                for(int i=0;i<count;i++){
                    var b=bounds[i];
                    float paintedLeft=centers[i]-sizes[i]/2,paintedRight=centers[i]+sizes[i]/2;
                    contained&=b.W>=0&&b.X<=paintedLeft+epsilon&&b.X+b.W>=paintedRight-epsilon;
                    if(i+1<count){
                        ordered&=centers[i]<centers[i+1]&&Near(b.X+b.W,bounds[i+1].X);
                        float facingLeft=centers[i+1]-sizes[i+1]/2;
                        ordered&=paintedRight<=facingLeft+epsilon&&Near(b.X+b.W,(paintedRight+facingLeft)/2);
                    }
                    // Every full physical pixel centre inside the drawn glyph
                    // resolves to precisely its own app at 96/144/192 DPI.
                    for(int pixel=(int)MathF.Ceiling(paintedLeft*dpi);pixel<paintedRight*dpi-.5f;pixel++){
                        float x=(pixel+.5f)/dpi;
                        if(x<=paintedLeft+epsilon||x>=paintedRight-epsilon)continue;
                        int hits=0,owner=-1;
                        for(int j=0;j<count;j++)if(bounds[j].Contains(x,25)){hits++;owner=j;}
                        paintOwnsHit&=hits==1&&owner==i;
                    }
                    // The held physical gesture still uses its immutable entry,
                    // while a released gesture receives the settled geometry.
                    var previous=new Box(b.X-2,b.Y,b.W,b.H);
                    Control[] items=[new(i+1,Role.Button,"app",previous)];
                    var held=new DockTilePress("app",i+1,previous,10,default,default,0);
                    DockTilePress.UpdateHitbox(items,0,b,held);
                    heldStable&=items[0].Bounds==previous&&held.Confirms("app",i+1,previous.X+.01f,25);
                    DockTilePress.UpdateHitbox(items,0,b,null);
                    heldStable&=items[0].Bounds==b;
                }
            }
            string desc=$"{(mac?"Mac":"Windows")} {count} apps / icon {icon} / intensity {intensity} / {(paged?"paged":"normal")} / {scale}%";
            check("wave visual glyph owns its real physical hit pixels "+desc,paintOwnsHit&&contained);
            check("wave ordered, contiguous and nonoverlapping throughout interpolation "+desc,ordered);
            check("wave frozen press identity and normal release "+desc,heldStable);
        }
    }
}
