namespace GlassKit.Dock;

// A single request survives across the asynchronous UIA invocation and the
// Explorer SHOW event. No extra GlassKit popup or native window relocation.
sealed class OverflowHandoff{
    readonly object sync=new();
    const int PendingMs=1500,CloseDebounceMs=280;
    long generation,working,until,shown;
    long? hidden;
    internal long Begin(long now){lock(sync){
        if(working!=0||now<until||hidden is {} at&&now>=at&&now-at<CloseDebounceMs)return 0;
        until=0;shown=0;
        return working=++generation;
    }}
    internal bool Current(long token){lock(sync)return token!=0&&generation==token&&working==token;}
    internal void Cancel(){lock(sync){++generation;until=0;}}
    internal bool Complete(long token,long now,bool invoked){lock(sync){
        if(working!=token)return true;
        working=0;
        bool revoked=generation!=token;
        if(!revoked&&invoked&&shown!=token)until=now+PendingMs;
        return revoked;
    }}
    internal void Show(){lock(sync){if(working==generation)shown=working;until=0;}}
    internal void Hide(long now){lock(sync){hidden=now;until=0;if(working==generation)shown=working;}}
    internal static void Review(Action<string,bool> check){
        var handoff=new OverflowHandoff();
        long a=handoff.Begin(1000);
        check("native handoff is singular while UIA is running",a!=0&&handoff.Begin(1001)==0);
        check("completed UIA suppresses second handoff until native SHOW or bounded expiry",!handoff.Complete(a,1005,true)&&handoff.Begin(1006)==0);
        handoff.Show();
        long b=handoff.Begin(1010);
        check("verified native SHOW releases pending handoff",b!=0);
        handoff.Cancel();
        check("mode change or dismissal invalidates running UIA and blocks concurrent request",!handoff.Current(b)&&handoff.Begin(1011)==0);
        check("late invocation is reported revoked; no stale fallback",handoff.Complete(b,1012,true));
        long c=handoff.Begin(1013);
        check("new handoff after cancelled invocation finishes",c!=0&&handoff.Current(c));
        handoff.Complete(c,1014,false);
        handoff.Hide(1020);
        check("mouse-down native HIDE blocks immediate reopening",handoff.Begin(1021)==0);
        long d=handoff.Begin(1301);handoff.Complete(d,1302,true);
        check("missing native SHOW expires and does not permanently lock tray",d!=0&&handoff.Begin(2905)!=0);
    }
}
