using System.Windows.Media;

namespace GlassKit.Dock.Search;

// Dispatcher-owned queue: only current visible row callbacks are retained.
// Native extraction cannot be interrupted safely once begun; at most two calls
// run, and all not-yet-started requests from an older frame are discarded.
sealed class LauncherIconQueue(Func<Hit,ImageSource?> extract):IDisposable{
    readonly record struct Key(string Source,string Target,nint Handle,int Pid,int Thread,bool Directory,long Session);
    sealed class KeyComparer:IEqualityComparer<Key>{
        public bool Equals(Key a,Key b)=>a.Source==b.Source&&StringComparer.OrdinalIgnoreCase.Equals(a.Target,b.Target)&&
            (a.Handle,a.Pid,a.Thread,a.Directory,a.Session)==(b.Handle,b.Pid,b.Thread,b.Directory,b.Session);
        public int GetHashCode(Key k)=>HashCode.Combine(k.Source,StringComparer.OrdinalIgnoreCase.GetHashCode(k.Target),k.Handle,k.Pid,k.Thread,k.Directory,k.Session);
    }
    sealed record Wanted(Hit Hit,List<Action<ImageSource>> Listeners);
    sealed record Cached(ImageSource? Image,long Expires);
    readonly Dictionary<Key,Wanted> wanted=new(new KeyComparer());
    readonly HashSet<Key> running=new(new KeyComparer());
    readonly Dictionary<Key,Cached> cache=new(new KeyComparer());
    long session=1;
    bool disposed;
    const int WorkerLimit=2,CacheLimit=80;

    Key Identity(Hit hit)=>new(hit.Source,hit.Target,hit.Window?.Handle??0,hit.Window?.Pid??0,hit.Window?.OwnerThread??0,hit.IsDirectory,
        hit.Window!=null||hit.Source=="windows"?session:0);
    public void BeginFrame()=>wanted.Clear();
    public void EndSession(){
        BeginFrame();session++;
        // Window-backed fallback HICONs are only reusable within this opening;
        // a recycled HWND on the next search cannot borrow the previous image.
        foreach(var key in cache.Keys.Where(k=>k.Session!=0).ToArray())cache.Remove(key);
    }
    public void Request(Hit hit,Action<ImageSource> publish){
        if(disposed)return;
        var key=Identity(hit);
        if(cache.TryGetValue(key,out var stored)){
            if(Environment.TickCount64<stored.Expires){
                if(stored.Image!=null)publish(stored.Image);
                return;
            }
            cache.Remove(key);
        }
        if(!wanted.TryGetValue(key,out var work))wanted.Add(key,work=new(hit,[]));
        work.Listeners.Add(publish);
    }
    public void Pump(){
        if(disposed)return;
        while(running.Count<WorkerLimit){
            var pair=wanted.FirstOrDefault(p=>!running.Contains(p.Key));
            if(pair.Value==null)return;
            running.Add(pair.Key);
            _=Load(pair.Key,pair.Value.Hit);
        }
    }
    async Task Load(Key key,Hit hit){
        ImageSource? image=null;
        try{image=await Task.Run(()=>extract(hit));}catch(Exception){}
        running.Remove(key);
        if(disposed)return;
        if(key.Session==0||key.Session==session){
            if(cache.Count>=CacheLimit&&!cache.ContainsKey(key))cache.Remove(cache.Keys.First());
            // Short negative lifetime prevents repeated failed extraction during
            // navigation; successful file/app icons remain reusable but bounded.
            long age=image==null?1500:key.Session==0?300000:15000;
            cache[key]=new(image,Environment.TickCount64+age);
        }
        if(wanted.Remove(key,out var current)&&image!=null)
            foreach(var publish in current.Listeners)publish(image);
        Pump();
    }
    public void Dispose(){disposed=true;wanted.Clear();cache.Clear();}
}
