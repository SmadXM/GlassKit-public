namespace GlassKit.Dock;

// Plain middle-button gesture only. The original slot, app key and launch
// identity are immutable. Never promote down, leave, stale or crossed input.
internal sealed class MiddleTaskGesture
{
    const int MiddleButton=0x10;
    const int MaxHoldMs=3000;
    sealed record Mark(string Key,string Launch,int Id,Box Bounds,long At);
    Mark? press;
    internal void Begin(bool allowed,Pin? app,int id,Box bounds,int flags,long now)
    {
        press=allowed&&app!=null&&id>0&&flags==MiddleButton?
            new(app.Key,app.Launch,id,bounds,now):null;
    }
    internal bool Release(bool allowed,Pin? app,int id,float x,float y,int flags,long now)
    {
        var before=press;
        press=null;
        return allowed&&app!=null&&flags==0&&before!=null&&
            id==before.Id&&now>=before.At&&now-before.At<=MaxHoldMs&&
            before.Bounds.Contains(x,y)&&
            app.Key.Equals(before.Key,StringComparison.OrdinalIgnoreCase)&&
            app.Launch.Equals(before.Launch,StringComparison.OrdinalIgnoreCase);
    }
    internal void Move(float x,float y,int flags)
    {
        if(press is {} before&&(flags!=MiddleButton||!before.Bounds.Contains(x,y)))Cancel();
    }
    internal void Cancel()=>press=null;
}
