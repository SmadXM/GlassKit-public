global using System.IO;
global using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Compression;

using System.Security.Cryptography;
using System.Text.Json;

namespace GlassKit.Hub;
// Link the actual validator; its profile root and trusted catalog are isolated to the test process.
static class SharedLook { internal static string Root {get;}=Path.Combine(AppContext.BaseDirectory,"fixture-profile-"+Guid.NewGuid().ToString("N")); }
static class Program {
    static int checks;
    static void Check(bool ok,string label) { Console.WriteLine((ok?"PASS ":"FAIL ")+label);if(!ok)throw new Exception(label);checks++; }
    static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    static string[] Names=["GlassKit.Dock.exe","GlassKit.Dock.dll","GlassKit.Dock.runtimeconfig.json","GlassKit.Dock.deps.json","GlassKit.Core.dll","GlassKit.Design.dll","GlassKit.Rendering.Native.dll","GlassKit.Rendering.Interop.dll"];
    static string Build(string dir, string mode) {
        string p=Path.Combine(dir,"GlassKit."+mode+".zip");byte[] bytes=new byte[768*1024];
        for(int i=0;i<bytes.Length;i++)bytes[i]=(byte)(i%239);
        bool modern=mode.StartsWith("modern",StringComparison.Ordinal);string[] names=modern?[..Names,"Microsoft.Windows.SDK.NET.dll","WinRT.Runtime.dll"]:Names;
        if(mode=="modern-half")names=names[..^1];
        if(mode=="modern-other")names[^1]="Other.dll";
        var dig=Hash(bytes);var header=JsonSerializer.SerializeToUtf8Bytes(new Manifest("Dock","0.1.0","x64","0.5.2",Names[0],"Microsoft.WindowsDesktop.App 10.0",names.ToDictionary(x=>x,x=>dig)));
        if(mode!="untrusted")File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"trusted.txt"),Hash(header));
        else header=[..header,32];
        using var z=ZipFile.Open(p,ZipArchiveMode.Create);
        void Add(string name,byte[] data){using var s=z.CreateEntry(name,CompressionLevel.Fastest).Open();s.Write(data);}
        Add("manifest.json",header);
        for(int i=0;i<names.Length;i++){
            if(mode=="missing"&&i==7)break;
            if(mode=="altered"&&i==7)bytes[42]^=1;
            Add(mode=="duplicate"&&i==7?Names[0]:names[i],bytes);
        }
        return p;
    }
    static Manifest Offer(string p)=>Packages.InspectOffer(p,CancellationToken.None);
    static (double ms,long alloc) Sample(Action run) {
        run();List<double> t=[];List<long> a=[];
        for(int i=0;i<5;i++){long b=GC.GetAllocatedBytesForCurrentThread();var sw=Stopwatch.StartNew();run();sw.Stop();a.Add(GC.GetAllocatedBytesForCurrentThread()-b);t.Add(sw.Elapsed.TotalMilliseconds);}
        t.Sort();a.Sort();return(t[2],a[2]);
    }
    static void Bench(string label,string[] paths,bool applyBudget) {
        var old=Sample(()=>{foreach(var p in paths)_=Packages.Inspect(p).Info;});var next=Sample(()=>{foreach(var p in paths)_=Offer(p);});
        Console.WriteLine($"{label}: 5x median full {old.ms:F2}ms {old.alloc} B; offer {next.ms:F2}ms {next.alloc} B");
        if(applyBudget)Check(next.alloc<old.alloc/4,"offer scan allocates under one quarter of eager inspection");
    }
    static int Main(string[] args) {
        var root=Path.Combine(AppContext.BaseDirectory,"fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var good=Build(root,"valid");Check(Offer(good).Version=="0.1.0"&&Packages.Inspect(good).Bytes.Count==8,"valid full import and offer agree");
            foreach(string mode in new[]{"altered","duplicate","missing","untrusted"}){
                string p=Build(root,mode);bool fullRejected=false,offerRejected=false;
                try{_=Packages.Inspect(p);}catch(InvalidDataException){fullRejected=true;}
                try{_=Offer(p);}catch(InvalidDataException){offerRejected=true;}
                Check(fullRejected&&offerRejected,mode+" rejected by both paths");
            }
            int caller=Environment.CurrentManagedThreadId;int errors=0,callerWasBlocked=0;
            using(var ready=new ManualResetEventSlim())using(var resume=new ManualResetEventSlim()){
                var scan=OfferCatalog.ScanAsync(root,CancellationToken.None,_=>{
                    if(Environment.CurrentManagedThreadId==caller)Interlocked.Increment(ref callerWasBlocked);
                    Interlocked.Increment(ref errors);ready.Set();if(!resume.Wait(TimeSpan.FromSeconds(4)))Interlocked.Increment(ref callerWasBlocked);
                });
                bool entered=ready.Wait(TimeSpan.FromSeconds(4));resume.Set();var found=scan.GetAwaiter().GetResult();
                Check(entered&&callerWasBlocked==0,"scan releases the calling thread immediately; worker can pause independently");
                Check(errors==4&&found.Count==1&&found["Dock"]=="0.1.0","only verified offers published despite invalid neighbors");
            }
            using(var c=new CancellationTokenSource()){
                c.Cancel();bool cancelled=false;
                try{OfferCatalog.ScanAsync(root,c.Token,_=>{}).GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"cancel before scan");
                bool cancelledPayload=false;try{Packages.InspectOffer(good,c.Token);}catch(OperationCanceledException){cancelledPayload=true;}
                Check(cancelledPayload,"validator observes cancellation");
            }
            Bench("fixture 6 MiB", [good],true);
            var modern=Build(root,"modern");
            bool modernOk=false;try{modernOk=Packages.Inspect(modern).Bytes.Count==10&&Offer(modern).Files.Count==10;}catch(InvalidDataException){}
            Check(modernOk,"bundled Dock format: core files and both WinRT dependencies accepted by import and offer");
            var sample=Packages.Inspect(modern);var stage=Packages.Folder("Dock",sample.Info.Version);
            Directory.CreateDirectory(stage);
            try{
                foreach(var part in sample.Bytes)File.WriteAllBytes(Path.Combine(stage,part.Key),part.Value);
                File.WriteAllBytes(Path.Combine(stage,"manifest.json"),sample.ManifestBytes);
                Packages.Verify("Dock",sample.Info.Version);Check(true,"installed-folder validator accepts ten synthetic payloads in isolated fixture root");
                File.WriteAllBytes(Path.Combine(stage,"WinRT.Runtime.dll"),[42]);
                bool refused=false;try{Packages.Verify("Dock",sample.Info.Version);}catch(InvalidDataException){refused=true;}
                Check(refused,"installed-folder validator rejects changed WinRT payload");
            }finally{
                foreach(var name in sample.Bytes.Keys.Append("manifest.json"))File.Delete(Path.Combine(stage,name));
                Directory.Delete(stage);Directory.Delete(Path.GetDirectoryName(stage)!);Directory.Delete(Packages.Root);Directory.Delete(SharedLook.Root);
            }
            foreach(string mode in new[]{"modern-half","modern-other"}){
                string p=Build(root,mode);bool fullRejected=false,offerRejected=false;
                try{_=Packages.Inspect(p);}catch(InvalidDataException){fullRejected=true;}
                try{_=Offer(p);}catch(InvalidDataException){offerRejected=true;}
                Check(fullRejected&&offerRejected,mode+" not a supported manifest shape");
            }
            if(args is [var packageDir,var trusted]) {
                // Supplied release artifacts only, never inspect a user's home/profile or launch modules.
                File.Copy(trusted,Path.Combine(AppContext.BaseDirectory,"trusted.txt"),true);
                var paths=Directory.GetFiles(packageDir,"GlassKit.*.zip");Check(paths.Length>0,"release bundles supplied");var valid=new List<string>();
                foreach(var path in paths){
                    bool full=true,offer=true;
                    try{_=Packages.Inspect(path);}catch(InvalidDataException){full=false;}
                    try{_=Offer(path);}catch(InvalidDataException){offer=false;}
                    Check(full&&offer,Path.GetFileName(path)+": distributed archive accepted by import and offer");
                    if(full)valid.Add(path);
                }
                if(valid.Count>0)Bench("accepted shipped ZIP(s) "+valid.Count,valid.ToArray(),true);
            }
            Console.WriteLine($"{checks} checks passed.");return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        finally{foreach(var file in Directory.EnumerateFiles(root))File.Delete(file);Directory.Delete(root);}
    }
}