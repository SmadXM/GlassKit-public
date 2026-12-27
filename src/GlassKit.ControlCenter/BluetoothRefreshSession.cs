namespace GlassKit.ControlCenter;

// Dispatcher-owned state, but no WPF dependency. The injected provider performs only
// read-only metadata enumeration. One in-flight read; cancelled generations drain
// before starting the latest visible request. Timer lives in Center, not here.
internal sealed class BluetoothRefreshSession(Func<CancellationToken,Task<BluetoothRead>> read,Action changed){
    static BluetoothRead Empty()=>new([],false,false);
    static BluetoothRead Failure()=>new([],false,true);
    CancellationTokenSource? active;
    long generation;
    bool visible,queued;
    internal BluetoothRead Current{get;private set;}=Empty();
    internal bool Loading{get;private set;}

    internal Task SetVisible(bool next){
        if(visible==next)return Task.CompletedTask;
        visible=next;generation++;queued=false;active?.Cancel();
        Current=Empty();Loading=false;
        return next?Refresh(true):Task.CompletedTask;
    }
    internal Task Invalidate(){
        generation++;queued=false;active?.Cancel();Current=Empty();Loading=false;
        // A radio change cannot leave a previous charge displayed as current.
        if(visible)changed();
        return visible?Refresh(true):Task.CompletedTask;
    }
    static bool Same(BluetoothRead old,BluetoothRead next)=>
        old.Partial==next.Partial&&old.Unavailable==next.Unavailable&&old.Rows.SequenceEqual(next.Rows);
    internal async Task Refresh(bool showLoading=false){
        if(!visible)return;
        if(active!=null){
            // A late completion from a cancelled panel/radio generation is
            // drained first. Visible repeated requests never start a second read.
            if(active.IsCancellationRequested){queued=true;if(showLoading&&!Loading){Loading=true;changed();}}
            return;
        }
        var requestGeneration=generation;
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(6));active=cts;
        if(showLoading&&!Loading){Loading=true;changed();}
        BluetoothRead result;
        try{
            var snapshot=await read(cts.Token);
            result=cts.IsCancellationRequested?Failure():snapshot;
        }catch(Exception){result=Failure();}
        active=null;
        if(visible&&generation==requestGeneration){
            bool update=Loading||!Same(Current,result);
            Loading=false;Current=result;
            if(update)changed();
        }
        if(visible&&queued){
            queued=false;
            await Refresh(true);
        }
    }
}
