using System.Windows.Threading;

namespace GlassKit.Hub;

internal enum FeaturePageState { Loading, Ready, Verifying, Unavailable, Requested, Failed }
internal interface IFeatureLaunchLease:IDisposable{bool Commit(CancellationToken token);}
internal sealed class FeatureModuleLease(FeatureModuleLink.PreparedLaunch prepared):IFeatureLaunchLease
{
    public bool Commit(CancellationToken token)=>prepared.RequestLaunch(token);
    public void Dispose()=>prepared.Dispose();
}

/// <summary>Owned by exactly one feature page. All state/UI changes and one-shot launch commit occur on its Dispatcher.</summary>
internal sealed class FeaturePageOperation(Dispatcher owner,Func<CancellationToken,bool> available,
    Func<CancellationToken,IFeatureLaunchLease?> prepare,Action<FeaturePageState> publish):IDisposable
{
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? active;
    FeaturePageState state=FeaturePageState.Loading;
    long generation,lastRequest;
    bool started,disposed;

    void Set(FeaturePageState next){owner.VerifyAccess();state=next;publish(next);}
    void CancelActive(){var old=active;active=null;if(old!=null){old.Cancel();old.Dispose();}}
    (long Revision,CancellationToken Token) Begin(FeaturePageState next)
    {
        owner.VerifyAccess();CancelActive();long revision=++generation;
        var source=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);active=source;Set(next);return(revision,source.Token);
    }
    bool Current(long revision,CancellationToken token)=>!disposed&&revision==generation&&!token.IsCancellationRequested;
    async Task OnOwner(long revision,CancellationToken token,Action completion)
    {
        if(token.IsCancellationRequested||owner.HasShutdownStarted||owner.HasShutdownFinished)return;
        try{
            await owner.InvokeAsync(()=>{owner.VerifyAccess();if(Current(revision,token))completion();},DispatcherPriority.Normal).Task.ConfigureAwait(false);
        }catch(OperationCanceledException){}catch(InvalidOperationException) when(owner.HasShutdownStarted||owner.HasShutdownFinished){}
    }
    internal void Start()
    {
        owner.VerifyAccess();if(disposed||started)return;started=true;
        var next=Begin(FeaturePageState.Loading);_=CheckAvailability(next.Revision,next.Token);
    }
    async Task CheckAvailability(long revision,CancellationToken token)
    {
        bool ready;
        try{ready=await Task.Run(()=>available(token),token).ConfigureAwait(false);}
        catch(OperationCanceledException){return;}catch(Exception){ready=false;}
        await OnOwner(revision,token,()=>Set(ready?FeaturePageState.Ready:FeaturePageState.Unavailable)).ConfigureAwait(false);
    }
    internal void Click()
    {
        owner.VerifyAccess();if(disposed||state is not (FeaturePageState.Ready or FeaturePageState.Requested or FeaturePageState.Failed))return;
        if(lastRequest!=0&&Stopwatch.GetElapsedTime(lastRequest).TotalMilliseconds<400)return;
        var next=Begin(FeaturePageState.Verifying);_=PrepareAndRequest(next.Revision,next.Token);
    }
    async Task PrepareAndRequest(long revision,CancellationToken token)
    {
        IFeatureLaunchLease? lease=null;
        try{
            // Every explicit click gets fresh complete pinned validation on the worker, never initial readiness as authority.
            lease=await Task.Run(()=>prepare(token),token).ConfigureAwait(false);
            await OnOwner(revision,token,()=>{
                if(lease==null){Set(FeaturePageState.Unavailable);return;}
                bool accepted;
                try{accepted=lease.Commit(token);}catch(Exception){accepted=false;}
                if(accepted)lastRequest=Stopwatch.GetTimestamp();
                Set(accepted?FeaturePageState.Requested:FeaturePageState.Failed);
            }).ConfigureAwait(false);
        }catch(OperationCanceledException){}
        catch(Exception){await OnOwner(revision,token,()=>Set(FeaturePageState.Failed)).ConfigureAwait(false);}
        finally{lease?.Dispose();}
    }
    public void Dispose()
    {
        owner.VerifyAccess();if(disposed)return;disposed=true;generation++;lifetime.Cancel();CancelActive();lifetime.Dispose();
    }
}
