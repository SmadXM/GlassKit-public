using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using GlassKit.Core;

internal static class AudioLookupCheck
{
    // Pure synthetic hot-loop fixture; no Audio service, devices, IPC, HWND,
    // settings, timing of real frames, or process enumeration.
    readonly record struct Sample(long Bytes,double Ms,int Checksum,int Gen0);
    delegate AudioLevel? Lookup(string path);

    // Same instance-property/method-group call envelope as the actual AudioState.
    // Avoid comparing a static wrapper's inlined predicate against an instance wrapper.
    sealed record LegacySnapshot(AudioLevel[] Apps){
        public AudioLevel? Find(string path)=>Array.Find(Apps,a=>string.Equals(a.Path,path,StringComparison.OrdinalIgnoreCase));
    }
    static AudioLevel Make(string path,int level)=>new(path,level,false,true,"fixture-output",null);
    sealed class Scenario{
        public readonly int Tiles,Sessions,Frames;
        public readonly string[] Paths;
        public readonly Lookup Previous,Control,Production;
        public readonly List<(Sample Old,Sample New)> AB=[];
        public readonly List<(Sample First,Sample Second)> AA=[];
        public int Queries=>Tiles*Frames;
        public Scenario(int tileCount,int sessionCount,int frames){
            Tiles=tileCount;Sessions=sessionCount;Frames=frames;
            var apps=Enumerable.Range(0,sessionCount).Select(i=>Make($@"X:\Fixture\Session{i:00}.exe",i)).ToArray();
            var state=new AudioState(apps,[]);var legacy=new LegacySnapshot(apps);
            // All three calls traverse the same immutable array and use the same
            // prebuilt query sequence, with matched early/later hits and misses.
            Previous=legacy.Find;Control=legacy.Find;Production=state.Find;
            Paths=Enumerable.Range(0,tileCount).Select(i=>i%4==0?$@"X:\Fixture\Silent{i:00}.exe":
                i%2==0?apps[(i*7)%sessionCount].Path.ToUpperInvariant():apps[(i*7)%sessionCount].Path).ToArray();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Sample Measure(Lookup lookup,string[] paths,int frames)
    {
        int checksum=0;int gen0=GC.CollectionCount(0);long started=Stopwatch.GetTimestamp();
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int frame=0;frame<frames;frame++)
            foreach(string path in paths)
                checksum=unchecked(checksum*31+(lookup(path)?.Level??-1));
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        double ms=Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return new(bytes,ms,checksum,GC.CollectionCount(0)-gen0);
    }
    static double Median(IEnumerable<double> items){var ordered=items.Order().ToArray();return ordered[ordered.Length/2];}

    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var lines=new List<string>();bool all=true;
        void Check(string title,bool ok){lines.Add((ok?"PASS ":"FAIL ")+title);all&=ok;}
        (Type? Type,string? Parameter) Failure(Action test){
            try{test();return(default,default);}
            catch(Exception e){return(e.GetType(),(e as ArgumentException)?.ParamName);}
        }
        var a=Make(@"X:\Fixture\App.exe",10);var duplicate=Make(@"x:\fixture\app.exe",91);
        var last=Make(@"X:\Fixture\Last.exe",35);var nullPath=Make(null!,22);
        var sample=new AudioState([a,duplicate,last,nullPath],[]);
        Check("case-insensitive first match preserves object identity",ReferenceEquals(sample.Find(@"x:\FIXTURE\APP.EXE"),a));
        Check("late match and missing return original object or null",ReferenceEquals(sample.Find(last.Path),last)&&sample.Find("missing")==null);
        Check("null path semantics preserved",ReferenceEquals(sample.Find(null!),nullPath));
        Check("empty snapshot returns null",new AudioState([],[]).Find(a.Path)==null);
        var fresh=sample with{Apps=[duplicate,last]};
        Check("replaced snapshot never uses a stale lookup",ReferenceEquals(fresh.Find(a.Path),duplicate));
        var invalid=new AudioState(null!,[]);
        Check("invalid null array keeps previous exception type and parameter",Failure(()=>invalid.Find("fixture"))==Failure(()=>new LegacySnapshot(invalid.Apps).Find("fixture")));
        var invalidEntry=new AudioState([null!,last],[]);
        Check("invalid null entry keeps previous exception",Failure(()=>invalidEntry.Find(last.Path))==Failure(()=>new LegacySnapshot(invalidEntry.Apps).Find(last.Path)));

        Scenario[] cases=[new(18,12,6000),new(34,48,3000)];
        // Warm both sizes and every equivalent method-group target before any timing.
        for(int warm=0;warm<8;warm++)foreach(var s in (warm%2==0?cases:cases.Reverse())){
            if(warm%2==0){_=Measure(s.Previous,s.Paths,500);_=Measure(s.Production,s.Paths,500);_=Measure(s.Control,s.Paths,500);}
            else{_=Measure(s.Control,s.Paths,500);_=Measure(s.Production,s.Paths,500);_=Measure(s.Previous,s.Paths,500);}
        }
        // Interleave scenarios, alternate A/B order, and include an A/A same-body
        // control pair in the same process. No forced collections or process affinity.
        for(int round=0;round<9;round++)
            foreach(var s in round%2==0?cases:cases.Reverse()){
                void AB(){
                    if(round%2==0){var a1=Measure(s.Previous,s.Paths,s.Frames);var b=Measure(s.Production,s.Paths,s.Frames);s.AB.Add((a1,b));}
                    else{var b=Measure(s.Production,s.Paths,s.Frames);var a1=Measure(s.Previous,s.Paths,s.Frames);s.AB.Add((a1,b));}
                }
                void AA(){
                    if(round%2==0){var x=Measure(s.Previous,s.Paths,s.Frames);var y=Measure(s.Control,s.Paths,s.Frames);s.AA.Add((x,y));}
                    else{var y=Measure(s.Control,s.Paths,s.Frames);var x=Measure(s.Previous,s.Paths,s.Frames);s.AA.Add((x,y));}
                }
                if(round%2==0){AB();AA();}else{AA();AB();}
            }
        lines.Add("METHOD: bound instance-method delegates, warmed both sizes/all targets, 9 interleaved AB and 9 AA control pairs; DOTNET_TieredCompilation="+(Environment.GetEnvironmentVariable("DOTNET_TieredCompilation")??"default"));
        foreach(var s in cases){
            int queries=s.Queries;
            var oldBytes=Median(s.AB.Select(pair=>(double)pair.Old.Bytes));
            var newBytes=Median(s.AB.Select(pair=>(double)pair.New.Bytes));
            var oldMs=Median(s.AB.Select(pair=>pair.Old.Ms));
            var newMs=Median(s.AB.Select(pair=>pair.New.Ms));
            var ratios=s.AB.Select(pair=>100*(pair.New.Ms/pair.Old.Ms-1)).ToArray();
            var noise=s.AA.Select(pair=>100*(pair.Second.Ms/pair.First.Ms-1)).ToArray();
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"MEASURE tiles={s.Tiles}, sessions={s.Sessions}, queries/round={queries}, previous median bytes={oldBytes:F0}, production median bytes={newBytes:F0}, previous median ms={oldMs:F3}, production median ms={newMs:F3}"));
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"PAIRED A/B median delta={Median(ratios):F2}% range={ratios.Min():F2}..{ratios.Max():F2}%; A/A same-method control median delta={Median(noise):F2}% range={noise.Min():F2}..{noise.Max():F2}%; AB Gen0 total old={s.AB.Sum(pair=>pair.Old.Gen0)}, new={s.AB.Sum(pair=>pair.New.Gen0)}"));
            for(int i=0;i<s.AB.Count;i++){
                var (old,current)=s.AB[i];var (one,two)=s.AA[i];
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"PAIR {i+1}: A={old.Ms:F3} B={current.Ms:F3} delta={ratios[i]:F2}% / AA={one.Ms:F3},{two.Ms:F3} delta={noise[i]:F2}%"));
            }
            Check($"{s.Tiles}/{s.Sessions}: same checksum across both lookup implementations and control",
                s.AB.All(p=>p.Old.Checksum==s.AB[0].Old.Checksum&&p.New.Checksum==s.AB[0].Old.Checksum)&&
                s.AA.All(p=>p.First.Checksum==s.AB[0].Old.Checksum&&p.Second.Checksum==s.AB[0].Old.Checksum));
            Check($"{s.Tiles}/{s.Sessions}: production lookup allocations <=256 bytes per {queries} queries",newBytes<=256);
        }
        lines.Add("LIMIT: synthetic single-thread lookup kernel only; not a measured real desktop frame time or CPU percentage.");
        lines.Add(all?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(directory,"AudioLookup.txt"),lines);
        foreach(var line in lines)Console.WriteLine(line);
        return all?0:6;
    }
}
