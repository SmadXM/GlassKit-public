namespace GlassKit.Dock;

// Capture actual foreground transitions even when a foreign process briefly
// becomes foreground during a native mouse press. This is evidence, not an
// ownership classification or permission to minimize an unrelated window.
internal struct TaskForegroundTrail
{
    internal const int EvidenceMs=180;
    nint raw;
    TaskForegroundStamp current,departed;
    long departure;
    internal void Observe(nint hwnd,bool ownChrome,long now){
        if(hwnd==raw)return;
        if(current.Current!=0){departed=current;departure=now;}
        else if(now<departure||now-departure>EvidenceMs)departed=default;
        raw=hwnd;current=ownChrome||hwnd==0?default:TaskForegroundStamp.Capture(hwnd);
    }
    internal TaskForegroundStamp Current=>current;
    internal TaskForegroundStamp Recent(long now)=>now>=departure&&now-departure<=EvidenceMs&&departed.Current!=0?departed:default;
    internal static long EventMoment(uint stamp,long now){
        uint elapsed=unchecked((uint)now-stamp);
        return elapsed<=1000?now-elapsed:now;
    }
}

internal readonly record struct TaskActivationEvidence(string? Key,long At,TaskForegroundStamp Current,TaskForegroundStamp Recent)
{
    internal static TaskActivationEvidence Capture(string? key,long at,TaskForegroundTrail trail)=>
        new(key,at,trail.Current,trail.Recent(at));
    bool Fresh(string key,long now)=>Key!=null&&Key.Equals(key,StringComparison.OrdinalIgnoreCase)&&now>=At&&now-At<=TaskForegroundTrail.EvidenceMs;
    internal bool IsCurrent(string key,WindowInfo target,long now)=>Fresh(key,now)&&Current.Matches(target);
    internal TaskForegroundStamp Match(string key,WindowInfo target,long now){
        if(!Fresh(key,now))return default;
        return Current.Matches(target)?Current:Recent.Matches(target)?Recent:default;
    }
}

internal readonly record struct DockTilePress(string Key,int Id,Box Bounds,long At,TaskForegroundStamp Direct,TaskForegroundStamp Preactivation,nint RawDown,long ReleasedAt=0,bool PreactivationExact=false)
{
    internal bool Confirms(string? key,int id,float x,float y)=>id==Id&&
        string.Equals(Key,key,StringComparison.OrdinalIgnoreCase)&&Bounds.Contains(x,y);
    internal static void UpdateHitbox(Control[] items,int index,Box desired,DockTilePress? held){
        // Paint may continue to animate while a physical gesture is held, but
        // its original targets cannot drift beneath the stationary pointer.
        if(held==null&&items[index].Bounds!=desired)items[index]=items[index] with{Bounds=desired};
    }
}

internal enum TaskReturnDecision { Wait,Minimize,MinimizeWithoutActivation,Activate,Cancel }
internal static class TaskClickReturn
{
    internal const int WaitMs=120;
    internal static (TaskReturnDecision Decision,TaskForegroundStamp Before,nint Interruption) Initial(
        WindowInfo target,DockTilePress press,nint foreground,Func<nint,bool> ownChrome,long now,bool toggleActive=true){
        if(!Desktop.Valid(target))return(TaskReturnDecision.Cancel,default,0);
        if(!toggleActive)return(TaskReturnDecision.Activate,default,0);
        bool direct=press.Direct.Matches(target);
        var pre=direct?press.Direct:press.Preactivation;
        // A window that independently minimized during an exact active-task
        // press has already reached the intended state; don't restore it.
        if(IsIconic(target.Handle)&&(press.Direct.Identifies(target)||press.PreactivationExact&&press.Preactivation.Identifies(target)))
            return(TaskReturnDecision.Cancel,default,0);
        if(!pre.Matches(target))return(TaskReturnDecision.Activate,default,0);
        bool exact=direct||press.PreactivationExact;
        bool expired=press.ReleasedAt<=0||now<press.ReleasedAt||now-press.ReleasedAt>=WaitMs;
        if(Desktop.NormalizeAppWindow(foreground)==target.Handle||exact&&ownChrome(foreground))
            return(!direct&&expired?TaskReturnDecision.Cancel:TaskReturnDecision.Minimize,pre,0);
        // A third application changes the meaning of the held gesture.
        // Compare normalised owners, not raw popup HWNDs of one app.
        if(press.RawDown!=0&&!ownChrome(press.RawDown)&&Desktop.NormalizeAppWindow(press.RawDown)!=target.Handle&&
            foreground!=0&&!ownChrome(foreground)&&Desktop.NormalizeAppWindow(foreground)!=Desktop.NormalizeAppWindow(press.RawDown))
            return(TaskReturnDecision.Cancel,default,0);
        // Exact task foreground at down or this tile's native preactivation
        // is causal evidence of the requested toggle, not merely a recently
        // departed app. Minimize only that clicked HWND without reactivating
        // it or stealing the still-foreground interruption. Do not wait for
        // a foreground return that might be caused by our own activation.
        if(exact)return(expired?TaskReturnDecision.Cancel:TaskReturnDecision.MinimizeWithoutActivation,pre,0);
        // Recent-only evidence is intentionally weaker: keep waiting for a
        // genuine return, then fail closed to normal activation on expiry.
        return(expired?TaskReturnDecision.Activate:TaskReturnDecision.Wait,pre,foreground);
    }
    internal static TaskReturnDecision Decide(WindowInfo target,TaskForegroundStamp before,nint interruption,nint foreground,
        bool ownChrome,bool expired){
        if(!before.Matches(target)||!Desktop.Valid(target))return TaskReturnDecision.Cancel;
        // An unknown foreign foreground is never *declared* our chrome. The
        // verified task itself must actually return before any SetForegroundWindow.
        if(Desktop.NormalizeAppWindow(foreground)==target.Handle)return expired?TaskReturnDecision.Cancel:TaskReturnDecision.Minimize;
        if(foreground!=0&&foreground!=interruption&&!ownChrome)return TaskReturnDecision.Cancel;
        return expired?TaskReturnDecision.Activate:TaskReturnDecision.Wait;
    }
}
