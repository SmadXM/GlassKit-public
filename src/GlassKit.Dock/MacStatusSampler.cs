namespace GlassKit.Dock;

// The first sample can be requested before Dock enters its native/WPF message loop.
// Treat the owner dispatcher, not the caller's SynchronizationContext, as authority.
internal sealed class MacStatusSampler(Dispatcher owner,Func<bool> active,Func<Task<MacStatusSnapshot>> read,Action<MacStatusSnapshot> publish):IDisposable
{
    bool sampled,disposed;
    long epoch;
    internal Task SampleAsync(){
        owner.VerifyAccess();
        if(disposed||sampled||!active())return Task.CompletedTask;
        sampled=true;
        return Fetch(epoch);
    }
    async Task Fetch(long expected){
        MacStatusSnapshot next;
        try{next=await read().ConfigureAwait(false);}
        catch(Exception){next=default;} // Unknown observations, never misleading "on" states.
        // Work after the await may run on any thread. State, UI and Active's HWND are
        // all dispatcher-owned, including the pending flag and stale-generation guard.
        if(owner.HasShutdownStarted||owner.HasShutdownFinished)return;
        try{
            await owner.InvokeAsync(()=>{
                if(disposed||epoch!=expected)return;
                sampled=false;
                if(active())publish(next);
            },DispatcherPriority.Background).Task.ConfigureAwait(false);
        }catch(OperationCanceledException) when(owner.HasShutdownStarted||owner.HasShutdownFinished){}
        catch(InvalidOperationException) when(owner.HasShutdownStarted||owner.HasShutdownFinished){}
    }
    internal void Invalidate(){owner.VerifyAccess();epoch++;sampled=false;}
    public void Dispose(){owner.VerifyAccess();if(disposed)return;disposed=true;Invalidate();}
}
