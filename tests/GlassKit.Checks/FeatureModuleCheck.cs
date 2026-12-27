using GlassKit.Core;
using GlassKit.Hub;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

// Pure metadata and actual offscreen Hub controls only. Never invoke production Show or open a real module.
internal static class FeatureModuleCheck
{
    static void Check(bool success,string label){if(!success)throw new InvalidOperationException(label);}
    static IEnumerable<Button> Buttons(DependencyObject root){if(root is Button b)yield return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Buttons(VisualTreeHelper.GetChild(root,i)))yield return child;}
    const string Config="""{"runtimeOptions":{"tfm":"net10.0","frameworks":[{"name":"Microsoft.NETCore.App","version":"10.0.0"},{"name":"Microsoft.WindowsDesktop.App","version":"10.0.0"}]}}""";
    static string Deps(FeatureModule module,string name,string version)
    {
        var libraries=new Dictionary<string,object>();var targetEntries=new Dictionary<string,object>();
        string key=name+"/"+version;
        object Files(params string[] files)=>files.ToDictionary(file=>file,_=>new object());
        libraries.Add(key,new{type="project"});targetEntries.Add(key,new{dependencies=new Dictionary<string,string>{{"GlassKit.Core","1.0.0"},{"GlassKit.Design","1.0.0"}},runtime=Files(name+".dll")});
        foreach(string other in new[]{"GlassKit.Core","GlassKit.Design"}){
            libraries.Add(other+"/1.0.0",new{type="project"});targetEntries.Add(other+"/1.0.0",new{runtime=Files(other+".dll")});}
        if(module is FeatureModule.Actions or FeatureModule.WorkspacePro){const string sdk="runtimepack.Microsoft.Windows.SDK.NET.Ref/10.0.22621.57";
            libraries.Add(sdk,new{type="runtimepack"});targetEntries.Add(sdk,new{runtime=Files("Microsoft.Windows.SDK.NET.dll","WinRT.Runtime.dll")});}
        const string target=".NETCoreApp,Version=v10.0";
        return JsonSerializer.Serialize(new{runtimeTarget=new{name=target},libraries,targets=new Dictionary<string,object>{{target,targetEntries}}});
    }
    internal static void RunBundle(string path)
    {
        string expected=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"artifacts","async28-candidate"));
        string folder=Path.GetFullPath(path);
        Check(string.Equals(Path.GetDirectoryName(folder),expected,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(folder).StartsWith("review-",StringComparison.Ordinal)&&Directory.Exists(folder),"Fresh artifact bundle only.");
        string origin=Path.Combine(folder,"Hub");
        foreach(var module in Enum.GetValues<FeatureModule>()){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            Check(FeatureModuleLink.VerifyBundle(module,origin),"Actual extracted "+module+" bundle capability/metadata/hash verification failed.");
            Console.WriteLine($"PASS actual {module} pinned metadata/hash verification elapsed {timer.Elapsed.TotalMilliseconds:F1} ms (not UI/physical launch latency).");
        }
        Console.WriteLine("PASS actual extracted Studio + Actions + Workspace Pro pinned local bundle metadata/hash; no executable launch.");
    }
    internal static void RunOldBundle(string path)
    {
        string expected=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"artifacts","previous-preview"));
        string folder=Path.GetFullPath(path);
        Check(string.Equals(Path.GetDirectoryName(folder),expected,StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(folder).StartsWith("review-",StringComparison.Ordinal)&&Directory.Exists(folder),"Frozen artifact bundle only.");
        foreach(var module in Enum.GetValues<FeatureModule>())Check(!FeatureModuleLink.VerifyBundle(module,Path.Combine(folder,"Hub")),"Frozen predecessor falsely accepted: "+module);
        Console.WriteLine("PASS all three 0.9.28 routes reject actual extracted 0.9.27 predecessor manifest; no executable launch.");
    }
    internal static void Run(Hub window)
    {
        Check(FeatureModuleLink.PackageRoot(@"E:\Glass acceptance\Hub\")==@"E:\Glass acceptance"&&
            FeatureModuleLink.PackageRoot(@"\\example.invalid\share\Hub")==null&&
            FeatureModuleLink.PackageRoot(@"E:\Glass acceptance\Other")==null&&
            FeatureModuleLink.PackageRoot(@"E:\Glass acceptance\..\Hub")==null&&
            FeatureModuleLink.PackageRoot(@"E:\Glass acceptance\Hub:stream")==null&&
            FeatureModuleLink.PackageRoot(@"E:\Hub")==null&&
            !FeatureModuleLink.LocalNtfsOrigin(@"\\example.invalid\share\Actions"),"Feature module root must be one exact local portable Hub sibling root; no remote probe.");
        foreach(var module in Enum.GetValues<FeatureModule>()){
            string folder=module.ToString(),name="GlassKit."+folder,version=module==FeatureModule.Studio?"1.0.1":"0.1.0";
            var identity=new AssemblyName(name+", Version="+version+".0");string deps=Deps(module,name,version);
            Check(FeatureModuleLink.Metadata(module,identity,deps,Config)&&
                !FeatureModuleLink.Metadata(module,new AssemblyName(name+", Version=9.9.9.0"),deps,Config)&&
                !FeatureModuleLink.Metadata(module,new AssemblyName("GlassKit.Other, Version="+version+".0"),deps,Config)&&
                !FeatureModuleLink.Metadata(module,identity,deps.Replace("\"libraries\":{","\"libraries\":{},\"libraries\":{",StringComparison.Ordinal),Config)&&
                !FeatureModuleLink.Metadata(module,identity,deps.Replace("\"runtimeTarget\":{","\"runtimeTarget\":{},\"runtimeTarget\":{",StringComparison.Ordinal),Config)&&
                !FeatureModuleLink.Metadata(module,identity,deps.Replace("GlassKit.Core.dll","External.dll",StringComparison.Ordinal),Config)&&
                !FeatureModuleLink.Metadata(module,identity,deps,Config.Replace("\"tfm\":","\"additionalProbingPaths\":[],\"tfm\":",StringComparison.Ordinal))&&
                !FeatureModuleLink.Metadata(module,identity,deps,Config.Replace("\"tfm\":","\"tfm\":\"net9.0\",\"tfm\":",StringComparison.Ordinal))&&
                !FeatureModuleLink.Metadata(module,identity,"broken",Config),"Feature metadata accepted unknown/partial/duplicate/extra runtime.");
            var files=FeatureModuleLink.RuntimeFiles(module);string hash=new string('A',64),source=new string('b',40);
            var hashes=Enum.GetValues<FeatureModule>().SelectMany(m=>FeatureModuleLink.RuntimeFiles(m).Select(file=>new KeyValuePair<string,string>(m+"/"+file,FeatureModuleLink.ExpectedRetainedHash(m,file)??hash))).ToDictionary(x=>x.Key,x=>x.Value,StringComparer.Ordinal);
            string Manifest(Dictionary<string,string> values)=>JsonSerializer.Serialize(new{Version="0.9.28-async-capability-optin",SourceCommit=source,
                BasePackageSha256=FeatureModuleLink.RetainedPackageSha256,
                RebuiltModules=new Dictionary<string,string>{{"Hub","0.9.28"},{"Studio","1.0.1"},{"WorkspacePro","0.1.0"}},
                RetainedModuleSources=new{Actions=new{Version="0.1.0",SourceCommit=FeatureModuleLink.RetainedSource}},
                RetainedModules=new[]{"Dock","ControlCenter","Audio","Clipboard","Look","Workspace","Drop","Actions"},RuntimeSha256=values});
            string manifest=Manifest(hashes);var proof=FeatureModuleLink.ParseManifest(module,manifest);
            Check(proof!=null&&proof.Commit==(module==FeatureModule.Actions?FeatureModuleLink.RetainedSource:source)&&proof.PackageCommit==source&&proof.Sha256.Count==files.Count&&proof.Sha256.All(x=>hashes[folder+"/"+x.Key]==x.Value),"Exact co-shipped manifest rejected.");
            var missing=new Dictionary<string,string>(hashes,StringComparer.Ordinal);missing.Remove(folder+"/"+files[0]);
            var extra=new Dictionary<string,string>(hashes,StringComparer.Ordinal){{folder+"/External.dll",hash}};
            var changed=new Dictionary<string,string>(hashes,StringComparer.Ordinal);changed["Actions/GlassKit.Actions.exe"]=hash;
            Check(FeatureModuleLink.ParseManifest(module,Manifest(missing))==null&&FeatureModuleLink.ParseManifest(module,Manifest(extra))==null&&
                FeatureModuleLink.ParseManifest(module,Manifest(changed))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace("0.9.28-async-capability-optin","0.9.27-studio-actions-optin",StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace(FeatureModuleLink.RetainedPackageSha256,hash,StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace(FeatureModuleLink.RetainedSource,source,StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace(source,FeatureModuleLink.RetainedSource,StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace("\"RuntimeSha256\":{","\"RuntimeSha256\":{},\"RuntimeSha256\":{",StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace(hash,"bad",StringComparison.Ordinal))==null&&
                FeatureModuleLink.ParseManifest(module,manifest.Replace(source,"not-a-commit",StringComparison.Ordinal))==null,"Feature manifest accepted stale, duplicate, partial, extra or malformed payload.");
            string executable=Path.Combine(@"E:\Glass acceptance",folder,name+".exe");
            string exactProof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executable+"|"+hash)));
            Check(FeatureModuleLink.MatchesPinnedProof(executable,hash,exactProof)&&!FeatureModuleLink.MatchesPinnedProof(executable,new string('B',64),exactProof)&&
                !FeatureModuleLink.MatchesPinnedProof(executable+".other",hash,exactProof),"Feature file hash/path proof mismatch accepted.");
            var command=FeatureModuleLink.Command(module,executable);
            Check(!command.UseShellExecute&&command.FileName==executable&&command.WorkingDirectory==Path.GetDirectoryName(executable)&&
                command.ArgumentList.SequenceEqual(module==FeatureModule.Studio?Array.Empty<string>():new[]{"--show"}),"Feature launch argument not exact opt-in route.");
            FeatureRouteAsyncCheck.Run(window,module);
            Console.WriteLine("PASS "+name+" strict metadata/manifest/hash, exact opt-in args, independent actual Hub WPF button with unavailable/revocation/debounce; no executable launch.");
        }
        Check(FeatureModuleLink.ParseManifest((FeatureModule)999,"{}")==null&&FeatureModuleLink.RuntimeFiles((FeatureModule)999).Count==0,"Unknown module accepted.");
    }
}
