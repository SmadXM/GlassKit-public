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
    internal TaskForegroundStamp Match(string key,WindowInfo target,long now){
        if(Key==null||!Key.Equals(key,StringComparison.OrdinalIgnoreCase)||now<At||now-At>TaskForegroundTrail.EvidenceMs)return default;
        return Current.Matches(target)?Current:Recent.Matches(target)?Recent:default;
    }
}

internal readonly record struct DockTilePress(string Key,int Id,Box Bounds,long At,TaskForegroundStamp Direct,TaskForegroundStamp Preactivation,nint RawDown,long ReleasedAt=0)
{
    internal bool Confirms(string? key,int id,float x,float y)=>id==Id&&
        string.Equals(Key,key,StringComparison.OrdinalIgnoreCase)&&Bounds.Contains(x,y);
    internal static void UpdateHitbox(Control[] items,int index,Box desired,DockTilePress? held){
        // Paint may continue to animate while a physical gesture is held, but
        // its original targets cannot drift beneath the stationary pointer.
        if(held==null&&items[index].Bounds!=desired)items[index]=items[index] with{Bounds=desired};
    }
}

internal enum TaskReturnDecision { Wait,Minimize,Activate,Cancel }
internal static class TaskClickReturn
{
    internal const int WaitMs=120;
    internal static (TaskReturnDecision Decision,TaskForegroundStamp Before,nint Interruption) Initial(
        WindowInfo target,DockTilePress press,nint foreground,Func<nint,bool> ownChrome,long now){
        bool direct=press.Direct.Matches(target);
        var pre=direct?press.Direct:press.Preactivation;
        if(!pre.Matches(target))return(TaskReturnDecision.Activate,default,0);
        bool expired=press.ReleasedAt<=0||now<press.ReleasedAt||now-press.ReleasedAt>=WaitMs;
        if(Desktop.NormalizeAppWindow(foreground)==target.Handle||direct&&ownChrome(foreground))
            return(!direct&&expired?TaskReturnDecision.Cancel:TaskReturnDecision.Minimize,pre,0);
        if(!press.Preactivation.Matches(target))return(TaskReturnDecision.Activate,default,0);
        // A genuine change to a third application while the user holds the
        // button is not a transient attributable to that native activation.
        if(press.RawDown!=target.Handle&&press.RawDown!=0&&!ownChrome(press.RawDown)&&
            foreground!=0&&foreground!=press.RawDown&&!ownChrome(foreground))
            return(TaskReturnDecision.Cancel,default,0);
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
