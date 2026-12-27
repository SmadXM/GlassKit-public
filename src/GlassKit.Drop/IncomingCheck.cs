using System.Diagnostics;
using System.Windows;

namespace GlassKit.Drop;

// The OLE data object is accessed by the UI before taking this immutable,
// bounded snapshot. Only copied path strings reach the metadata worker.
internal sealed record IncomingBatch(string[] Paths,int Total,string[] Existing){
    internal bool Same(IncomingBatch other)=>Total==other.Total&&Paths.SequenceEqual(other.Paths,StringComparer.Ordinal)&&Existing.SequenceEqual(other.Existing,Shelf.Match);
}
internal sealed class IncomingCheck(Action ready,Func<string,bool> allow,Func<string,ShelfState>? status=null):IDisposable
{
    internal const int DropBudgetMs=250;
    readonly Func<string,ShelfState> observe=status??Shelf.Status;
    Task<string[]>? work;CancellationTokenSource? lifetime;
    IncomingBatch? cached;bool preview;long started;
    // At most one metadata worker for incoming paths, even when moving
    // between different source objects or an unhealthy removable device.
    void Launch(IncomingBatch batch,bool hover){
        lifetime?.Dispose();lifetime=new();var token=lifetime.Token;
        cached=hover?batch:null;preview=hover;started=Environment.TickCount64;
        work=Task.Run(()=>Inspect(batch,hover,token));
        _=work.ContinueWith(_=>ready(),TaskScheduler.Default);
    }
    string[] Inspect(IncomingBatch batch,bool one,CancellationToken cancel){
        var seen=batch.Existing.ToHashSet(Shelf.Match);var result=new List<string>();
        foreach(var path in batch.Paths.Take(Shelf.Limit*2)){
            cancel.ThrowIfCancellationRequested();
            if(seen.Count>=Shelf.Limit)break;
            if(Shelf.Local(path) is not {} p||!allow(p)||!seen.Add(p))continue;
            if(!Shelf.Available(observe(p))){seen.Remove(p);continue;}
            result.Add(p);if(one)break;
        }
        cancel.ThrowIfCancellationRequested();return result.ToArray();
    }
    bool Wait(int millis){
        if(work==null||work.IsCompleted)return true;
        if(millis<=0)return false;
        try{return work.Wait(millis);}catch(AggregateException){return true;}
    }
    internal bool Hover(IncomingBatch batch,bool settleFixture=false){
        if(batch.Existing.Length>=Shelf.Limit||batch.Paths.Length==0)return false;
        if(preview&&cached?.Same(batch)==true&&Environment.TickCount64-started<1500){
            if(settleFixture)Wait(DropBudgetMs);
            return work?.IsCompletedSuccessfully==true&&work.Result.Length>0;
        }
        if(work?.IsCompleted==false){
            // A different drag invalidates the old answer but does not start
            // another worker until any in-progress filesystem call returns.
            if(!preview||cached?.Same(batch)!=true){lifetime?.Cancel();cached=null;}
            return false;
        }
        Launch(batch,true);
        if(settleFixture)Wait(DropBudgetMs);
        return work!.IsCompletedSuccessfully&&work.Result.Length>0;
    }
    // Never use a hover observation to accept a drop. Recheck all actual
    // paths including every ancestor, then return immutable validated paths.
    // The WPF Drop event must synchronously report its OLE effect; a strict
    // bounded wait fails closed rather than mutating the shelf later.
    internal string[]? Drop(IncomingBatch batch){
        var clock=Stopwatch.StartNew();
        cached=null;preview=false;lifetime?.Cancel();
        if(batch.Paths.Length==0||batch.Existing.Length>=Shelf.Limit)return [];
        if(!Wait(DropBudgetMs))return null;
        int remaining=DropBudgetMs-(int)clock.ElapsedMilliseconds;
        if(remaining<=0)return null;
        Launch(batch,false);
        if(!Wait(remaining)){lifetime?.Cancel();return null;}
        return work!.IsCompletedSuccessfully?work.Result:null;
    }
    public void Dispose(){cached=null;lifetime?.Cancel();lifetime?.Dispose();}
}
