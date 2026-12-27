namespace GlassKit.ControlCenter;

// The session epoch prevents publishing after close; generation also prevents
// a slower earlier read within the same open session from winning.
sealed class ProviderRequests{
    int generation;
    internal int Begin()=>++generation;
    internal bool IsCurrent(int request,int capturedEpoch,int currentEpoch,bool opened)=>
        opened&&capturedEpoch==currentEpoch&&request==generation;
}

// Serialise actual writes, coalesce queued updates per endpoint, retain only the
// latest result. Closing drops unstarted writes and waits for an in-flight call
// before disposing its native handle. All events run off the UI thread.
sealed class LatestValueWriter<T>(Action<T,int> apply,Action<T,long,Exception?> completed) where T:class{
    readonly object gate=new();
    readonly Dictionary<T,(int Value,long Request)> pending=new();
    readonly Dictionary<T,long> latest=new();
    long sequence;
    bool closed,running;
    Task worker=Task.CompletedTask;
    internal long Enqueue(T endpoint,int value){
        lock(gate){
            if(closed)return 0;
            var request=++sequence;pending[endpoint]=(value,request);latest[endpoint]=request;
            if(!running){running=true;worker=Task.Run(Drain);}
            return request;
        }
    }
    internal bool IsLatest(T endpoint,long request){lock(gate)return !closed&&latest.TryGetValue(endpoint,out var value)&&value==request;}
    internal Task Close(){lock(gate){closed=true;pending.Clear();latest.Clear();return worker;}}
    void Drain(){
        while(true){
            KeyValuePair<T,(int Value,long Request)> next;
            lock(gate){
                if(closed||pending.Count==0){running=false;return;}
                next=pending.First();pending.Remove(next.Key);
            }
            Exception? error=null;
            try{apply(next.Key,next.Value.Value);}catch(Exception e){error=e;}
            if(IsLatest(next.Key,next.Value.Request))try{completed(next.Key,next.Value.Request,error);}catch(Exception){}
        }
    }
}
