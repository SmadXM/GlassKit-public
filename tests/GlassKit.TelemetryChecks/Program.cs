using System.Diagnostics;
using System.Runtime.InteropServices;
using GlassKit.ControlCenter;

static void Check(bool good,string name){if(!good)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);}
using(var buffer=new PdhBuffer()){
    var a=buffer.Get(1024,out bool temp);Marshal.WriteInt32(a,123);
    var b=buffer.Get(512,out bool temp2);
    Check(a==b&&!temp&&!temp2&&Marshal.ReadInt32(b)==123,"sequential smaller counter reuses native block");
    var c=buffer.Get(24000,out bool temp3);Marshal.WriteInt32(c,456);
    Check(c!=0&&!temp3&&buffer.Capacity>=24000&&buffer.Capacity<=PdhBuffer.RetainedLimit,"capacity safely grows within limit");
    var large=buffer.Get(PdhBuffer.RetainedLimit+1024,out bool temporary);
    Check(temporary&&large!=0&&large!=c&&buffer.Capacity<=PdhBuffer.RetainedLimit,"rare large counter is temporary, not retained");
    buffer.Release(large,temporary);Check(buffer.Get(1024,out _)==c&&Marshal.ReadInt32(c)==456,"temporary release leaves retained block valid");
    Check(buffer.Get(0,out _)==0&&buffer.Get(PdhBuffer.MaxLength+1,out _)==0,"invalid requested sizes rejected");
    buffer.Dispose();Check(buffer.Capacity==0,"dispose returns retained memory");
    bool closed=false;try{buffer.Get(1024,out _);}catch(ObjectDisposedException){closed=true;}Check(closed,"disposed sampler cannot rent again");
}
const int rounds=20000;
int[] sizes=[512,4096,24000,65536];
static (double Millis,int Allocs,long Sum) Old(int rounds,int[] sizes){
    int calls=0;long sum=0;var sw=Stopwatch.StartNew();
    for(int tick=0;tick<rounds;tick++)foreach(int size in sizes){var h=Marshal.AllocHGlobal(size);calls++;try{Marshal.WriteInt32(h,tick);Marshal.WriteInt32(h,size-4,size);sum+=Marshal.ReadInt32(h)+Marshal.ReadInt32(h,size-4);}finally{Marshal.FreeHGlobal(h);}}
    return(sw.Elapsed.TotalMilliseconds,calls,sum);
}
static (double Millis,int Allocs,long Sum) New(int rounds,int[] sizes){
    long sum=0;var sw=Stopwatch.StartNew();using var buffer=new PdhBuffer();
    for(int tick=0;tick<rounds;tick++)foreach(int size in sizes){var h=buffer.Get(size,out var temporary);try{Marshal.WriteInt32(h,tick);Marshal.WriteInt32(h,size-4,size);sum+=Marshal.ReadInt32(h)+Marshal.ReadInt32(h,size-4);}finally{buffer.Release(h,temporary);}}
    return(sw.Elapsed.TotalMilliseconds,buffer.AllocationCalls,sum);
}
Old(100,sizes);New(100,sizes);var old=new List<double>();var fresh=new List<double>();
for(int pass=0;pass<7;pass++){
    var a=pass%2==0?Old(rounds,sizes):default;var b=New(rounds,sizes);if(pass%2!=0)a=Old(rounds,sizes);
    if(a.Sum!=b.Sum||a.Allocs!=rounds*sizes.Length||b.Allocs>sizes.Length)throw new InvalidOperationException("allocation/result regression");
    old.Add(a.Millis);fresh.Add(b.Millis);Console.WriteLine($"Run {pass+1}: former {a.Millis:F2}ms/{a.Allocs} alloc; reuse {b.Millis:F2}ms/{b.Allocs} alloc");
}
old.Sort();fresh.Sort();Console.WriteLine($"Median synthetic 80,000 counter-buffer operations: former {old[3]:F2}ms; reuse {fresh[3]:F2}ms. No hardware counters, real adapter or UI accessed.");
Console.WriteLine(fresh[3]<old[3]?"Measured synthetic median improved (diagnostic, not a CI timing gate).":"Measured synthetic median did not improve (diagnostic). ");
