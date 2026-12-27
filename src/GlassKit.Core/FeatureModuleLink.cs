using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GlassKit.Core;

public enum FeatureModule { Studio=1, Actions=2, WorkspacePro=3 }

/// <summary>Explicit compatible portable-bundle launch. No process lookup, auto-start, IPC, or arbitrary route.</summary>
public static class FeatureModuleLink
{
    const int MaxJson=1024*1024;
    const string Candidate="0.9.28-async-capability-optin";
    internal const string RetainedSource="9a8cf5c2c0e4c78a36dc4abd5898319b14108e87";
    internal const string RetainedPackageSha256="FD4B9A17FCC1C934293A719B4B9A44AEA6F29AB0DFD51D644D7E185BD3101897";
    // Exact 8 retained Actions runtime bytes from independently verified 0.9.27 ZIP. Not relabeled as this Hub build.
    static readonly IReadOnlyDictionary<string,string> FrozenRuntimeSha256=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(new Dictionary<string,string>(StringComparer.Ordinal){
        ["Actions/GlassKit.Actions.deps.json"]="40D05DCF5C27752402B7400E5F978AED673E01C8168C569B5EFD9D532BF8548F",
        ["Actions/GlassKit.Actions.dll"]="E6ACEA406C4F28CA81DA8C97A41A81C6D91BE00336CC54949231A136D57EFE04",
        ["Actions/GlassKit.Actions.exe"]="76906E07C80B83EE7A791EF4523132FCCD7E877FA586E7AEE7A56777F64EFB2D",
        ["Actions/GlassKit.Actions.runtimeconfig.json"]="96BC2946DFF8790400D652EC7F8DE7BB043E954980D59470C112788B68A1FBD3",
        ["Actions/GlassKit.Core.dll"]="ED978FCAD1DF62869B7878FC7511088683A0FB5D80D494046DDA0E6640752D78",
        ["Actions/GlassKit.Design.dll"]="D0AA26A37A5D04B1F83D5AD243D67FE67CEBC7249B6DE919D1BFB1B27041A4F0",
        ["Actions/Microsoft.Windows.SDK.NET.dll"]="2891AEE0893BC66CA2D9D781F1EA84017BBB7D80700E31FB6E8C0BC48490FA09",
        ["Actions/WinRT.Runtime.dll"]="BCF3A14E8712A90837FC5C0D8C8A24696AF2BD7F74E9767597EC81EDEDFB23DB"
    });
    static readonly string[] RetainedModules=["Dock","ControlCenter","Audio","Clipboard","Look","Workspace","Drop","Actions"];
    sealed record Spec(string Folder,string Name,string Version,string[] Files);
    static readonly Spec Studio=new("Studio","GlassKit.Studio","1.0.1",[
        "GlassKit.Studio.exe","GlassKit.Studio.dll","GlassKit.Studio.deps.json","GlassKit.Studio.runtimeconfig.json","GlassKit.Core.dll","GlassKit.Design.dll"]);
    static readonly Spec Actions=new("Actions","GlassKit.Actions","0.1.0",[
        "GlassKit.Actions.exe","GlassKit.Actions.dll","GlassKit.Actions.deps.json","GlassKit.Actions.runtimeconfig.json","GlassKit.Core.dll","GlassKit.Design.dll","Microsoft.Windows.SDK.NET.dll","WinRT.Runtime.dll"]);
    static readonly Spec WorkspacePro=new("WorkspacePro","GlassKit.WorkspacePro","0.1.0",[
        "GlassKit.WorkspacePro.exe","GlassKit.WorkspacePro.dll","GlassKit.WorkspacePro.deps.json","GlassKit.WorkspacePro.runtimeconfig.json","GlassKit.Core.dll","GlassKit.Design.dll","Microsoft.Windows.SDK.NET.dll","WinRT.Runtime.dll"]);
    static Spec? For(FeatureModule module)=>module switch{FeatureModule.Studio=>Studio,FeatureModule.Actions=>Actions,FeatureModule.WorkspacePro=>WorkspacePro,_=>null};
    internal static IReadOnlyList<string> RuntimeFiles(FeatureModule module)=>For(module) is {} spec?Array.AsReadOnly(spec.Files):Array.Empty<string>();
    internal static string? ExpectedRetainedHash(FeatureModule module,string file)=>For(module) is {} spec&&FrozenRuntimeSha256.TryGetValue(spec.Folder+"/"+file,out var sha)?sha:null;

    static bool LocalDrivePath(string path)=>path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2] is ('\\' or '/')&&
        !path.AsSpan(2).Contains(':')&&Path.IsPathFullyQualified(path)&&path.Length<32760&&
        path[3..].Split(['\\','/'],StringSplitOptions.RemoveEmptyEntries).All(part=>part is not ("." or "..")&&!part.EndsWith(' ')&&!part.EndsWith('.')&&part.IndexOfAny(Path.GetInvalidFileNameChars())<0);
    internal static bool LocalNtfsOrigin(string path)
    {
        if(!OperatingSystem.IsWindows()||!LocalDrivePath(path))return false;
        var drive=new DriveInfo(path[..3]);
        return (drive.DriveType is DriveType.Fixed or DriveType.Removable)&&string.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase);
    }
    // Lexical check before any filesystem call; portable Hub is the only normal origin.
    internal static string? PackageRoot(string origin)
    {
        if(!LocalDrivePath(origin))return null;
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(origin));
        if(!string.Equals(full,Path.TrimEndingDirectorySeparator(origin.Replace('/','\\')),StringComparison.OrdinalIgnoreCase))return null;
        var hub=new DirectoryInfo(full);
        return string.Equals(hub.Name,"Hub",StringComparison.OrdinalIgnoreCase)&&hub.Parent is {Parent:not null} root?root.FullName:null;
    }
    static JsonDocument Parse(string text)=>JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=32,AllowDuplicateProperties=false});
    static bool Obj(JsonElement parent,string key,out JsonElement result){result=default;return parent.ValueKind==JsonValueKind.Object&&parent.TryGetProperty(key,out result)&&result.ValueKind==JsonValueKind.Object;}
    static bool Str(JsonElement parent,string key,out string value){value="";if(parent.ValueKind!=JsonValueKind.Object||!parent.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.String)return false;value=v.GetString()!;return true;}
    static bool KnownString(JsonElement parent,string key,string expected)=>Str(parent,key,out var v)&&v==expected;
    static bool Sha(string value)=>value.Length==64&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    static bool GitSha(string value)=>value.Length==40&&value.All(char.IsAsciiHexDigit);
    static bool Small(string value)=>value.Length is >0 and <=MaxJson;
    internal sealed record ManifestEvidence(string Commit,string PackageCommit,IReadOnlyDictionary<string,string> Sha256);
    static bool RetainedWitness(JsonElement sources,Spec spec)=>Obj(sources,spec.Folder,out var row)&&
        KnownString(row,"Version",spec.Version)&&KnownString(row,"SourceCommit",RetainedSource);
    internal static ManifestEvidence? ParseManifest(FeatureModule module,string text)
    {
        if(For(module) is not {} spec||!Small(text))return null;
        try{
            using var doc=Parse(text);var root=doc.RootElement;
            if(!KnownString(root,"Version",Candidate)||!Str(root,"SourceCommit",out var source)||!GitSha(source)||source==RetainedSource||
                !KnownString(root,"BasePackageSha256",RetainedPackageSha256)||!Obj(root,"RebuiltModules",out var versions)||
                versions.EnumerateObject().Count()!=3||!KnownString(versions,"Hub","0.9.28")||!KnownString(versions,Studio.Folder,Studio.Version)||!KnownString(versions,WorkspacePro.Folder,WorkspacePro.Version)||
                !Obj(root,"RetainedModuleSources",out var witnesses)||witnesses.EnumerateObject().Count()!=1||!RetainedWitness(witnesses,Actions)||
                !root.TryGetProperty("RetainedModules",out var retained)||retained.ValueKind!=JsonValueKind.Array||retained.GetArrayLength()!=RetainedModules.Length||
                !retained.EnumerateArray().All(v=>v.ValueKind==JsonValueKind.String)||
                !retained.EnumerateArray().Select(v=>v.GetString()!).ToHashSet(StringComparer.Ordinal).SetEquals(RetainedModules)||
                !Obj(root,"RuntimeSha256",out var runtime))return null;
            var all=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var item in runtime.EnumerateObject().Where(p=>p.Name.StartsWith("Actions/",StringComparison.OrdinalIgnoreCase))){
                if(!FrozenRuntimeSha256.TryGetValue(item.Name,out var frozen)||item.Value.ValueKind!=JsonValueKind.String||item.Value.GetString() is not {} hash||!Sha(hash)||hash!=frozen)return null;
                all.Add(item.Name,hash);
            }
            if(all.Count!=FrozenRuntimeSha256.Count)return null;
            Dictionary<string,string>? Fresh(Spec fresh){
                var hashes=new Dictionary<string,string>(StringComparer.Ordinal);string prefix=fresh.Folder+"/";
                foreach(var item in runtime.EnumerateObject().Where(p=>p.Name.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))){
                    if(!item.Name.StartsWith(prefix,StringComparison.Ordinal))return null;
                    string file=item.Name[prefix.Length..];
                    if(!fresh.Files.Contains(file,StringComparer.Ordinal)||item.Value.ValueKind!=JsonValueKind.String||item.Value.GetString() is not {} hash||!Sha(hash))return null;
                    hashes.Add(file,hash);
                }
                return hashes.Count==fresh.Files.Length?hashes:null;
            }
            var studio=Fresh(Studio);var pro=Fresh(WorkspacePro);
            if(studio==null||pro==null)return null;
            var selected=module switch{FeatureModule.Studio=>studio,FeatureModule.WorkspacePro=>pro,
                _=>spec.Files.ToDictionary(file=>file,file=>all[spec.Folder+"/"+file],StringComparer.Ordinal)};
            return new(module==FeatureModule.Actions?RetainedSource:source,source,new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(selected));
        }catch(JsonException){return null;}
    }
    static bool SingleVersion(JsonElement entries,string name)=>entries.EnumerateObject().Count(p=>p.Name.StartsWith(name+"/",StringComparison.Ordinal))==1;
    internal static bool Metadata(FeatureModule module,AssemblyName assembly,string deps,string config)
    {
        if(For(module) is not {} spec||assembly.Name!=spec.Name||assembly.Version!=new Version(spec.Version+".0")||!Small(deps)||!Small(config))return false;
        try{
            using var d=Parse(deps);using var c=Parse(config);var root=d.RootElement;
            string library=spec.Name+"/"+spec.Version;
            if(!Obj(root,"libraries",out var libs)||!SingleVersion(libs,spec.Name)||!Obj(libs,library,out var lib)||!KnownString(lib,"type","project")||
                !Obj(libs,"GlassKit.Core/1.0.0",out var core)||!KnownString(core,"type","project")||
                !Obj(libs,"GlassKit.Design/1.0.0",out var design)||!KnownString(design,"type","project")||
                !Obj(root,"runtimeTarget",out var rt)||!Str(rt,"name",out var target)||!Obj(root,"targets",out var targets)||!Obj(targets,target,out var entries)||
                !SingleVersion(entries,spec.Name)||!Obj(entries,library,out var entry)||!Obj(entry,"dependencies",out var dependencies)||
                !KnownString(dependencies,"GlassKit.Core","1.0.0")||!KnownString(dependencies,"GlassKit.Design","1.0.0")||
                !Obj(entry,"runtime",out var runtime)||!Obj(runtime,spec.Name+".dll",out _))return false;
            var expectedLibraries=new HashSet<string>(StringComparer.Ordinal){library,"GlassKit.Core/1.0.0","GlassKit.Design/1.0.0"};
            if(module is FeatureModule.Actions or FeatureModule.WorkspacePro)expectedLibraries.Add("runtimepack.Microsoft.Windows.SDK.NET.Ref/10.0.22621.57");
            if(!expectedLibraries.SetEquals(libs.EnumerateObject().Select(p=>p.Name))||!expectedLibraries.SetEquals(entries.EnumerateObject().Select(p=>p.Name)))return false;
            var runtimeFiles=new HashSet<string>(StringComparer.Ordinal);
            foreach(var package in entries.EnumerateObject()){
                if(!Obj(package.Value,"runtime",out var files))return false;
                foreach(var file in files.EnumerateObject())if(file.Value.ValueKind!=JsonValueKind.Object||!runtimeFiles.Add(file.Name))return false;
            }
            if(!runtimeFiles.SetEquals(spec.Files.Where(file=>file.EndsWith(".dll",StringComparison.Ordinal))))return false;
            if(!Obj(c.RootElement,"runtimeOptions",out var options)||options.EnumerateObject().Any(p=>p.Name is not ("tfm" or "frameworks" or "configProperties"))||!KnownString(options,"tfm","net10.0")||
                !options.TryGetProperty("frameworks",out var frameworks)||frameworks.ValueKind!=JsonValueKind.Array||frameworks.GetArrayLength()!=2)return false;
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var framework in frameworks.EnumerateArray())if(!Str(framework,"name",out var name)||!KnownString(framework,"version","10.0.0")||!names.Add(name))return false;
            return names.SetEquals(new[]{"Microsoft.NETCore.App","Microsoft.WindowsDesktop.App"});
        }catch(JsonException){return false;}
    }
    // The pinned adapter's proof binds canonical local path + actual SHA256. Comparing the
    // exact manifest hash without re-reading its large DLLs avoids redundant IO on this explicit page.
    internal static bool MatchesPinnedProof(string path,string sha,string proof)=>Sha(sha)&&string.Equals(
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path+"|"+sha))),proof,StringComparison.Ordinal);
    static string ReadSmall(string file){
        using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <=0 or >MaxJson)throw new IOException("Invalid bundle metadata length.");
        using var reader=new StreamReader(stream,new UTF8Encoding(false,true),detectEncodingFromByteOrderMarks:false);
        return reader.ReadToEnd();
    }
    internal sealed class Bundle(string executable,List<PinnedRecipeFile> files):IDisposable
    {
        internal string Executable{get;}=executable;
        internal bool Verify(CancellationToken token){
            foreach(var file in files){token.ThrowIfCancellationRequested();if(!file.VerifySamePath(file.PathName))return false;}
            return true;
        }
        public void Dispose(){foreach(var file in Enumerable.Reverse(files))file.Dispose();}
    }
    static Bundle? OpenVerified(FeatureModule module,string origin,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(For(module) is not {} spec||PackageRoot(origin) is not {} root||!LocalNtfsOrigin(origin))return null;
        var held=new List<PinnedRecipeFile>();bool transferred=false;
        PinnedRecipeFile? Pin(string path){
            token.ThrowIfCancellationRequested();var lease=PinnedRecipeFile.Open(path);if(lease!=null)held.Add(lease);
            token.ThrowIfCancellationRequested();return lease;
        }
        try{
            if(Pin(Path.Combine(root,"BUILD_INFO.json")) is not {} manifest||ParseManifest(module,ReadSmall(manifest.PathName)) is not {} evidence)return null;
            string directory=Path.Combine(root,spec.Folder);
            foreach(string file in spec.Files){
                if(Pin(Path.Combine(directory,file)) is not {} pinned||!MatchesPinnedProof(pinned.PathName,evidence.Sha256[file],pinned.Proof))return null;
            }
            token.ThrowIfCancellationRequested();string assemblyPath=Path.Combine(directory,spec.Name+".dll");
            // Metadata only; no loading/executing an untrusted assembly to discover capability.
            if(!Metadata(module,AssemblyName.GetAssemblyName(assemblyPath),ReadSmall(Path.Combine(directory,spec.Name+".deps.json")),ReadSmall(Path.Combine(directory,spec.Name+".runtimeconfig.json")))||
                FileVersionInfo.GetVersionInfo(assemblyPath).ProductVersion!=spec.Version+"+"+evidence.Commit)return null;
            var bundle=new Bundle(Path.Combine(directory,spec.Name+".exe"),held);
            if(!bundle.Verify(token))return null;
            token.ThrowIfCancellationRequested();transferred=true;return bundle;
        }finally{if(!transferred)foreach(var file in Enumerable.Reverse(held))file.Dispose();}
    }
    static bool RuntimeFailure(Exception e)=>e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException or BadImageFormatException or System.Security.SecurityException;
    internal static bool VerifyBundle(FeatureModule module,string origin,CancellationToken token=default){
        try{using var bundle=OpenVerified(module,origin,token);return bundle!=null;}
        catch(Exception e) when(RuntimeFailure(e)){return false;}
    }
    public static bool Available(FeatureModule module)=>Available(module,CancellationToken.None);
    public static bool Available(FeatureModule module,CancellationToken token)=>VerifyBundle(module,AppContext.BaseDirectory,token);
    internal static ProcessStartInfo Command(FeatureModule module,string executable){
        if(For(module)==null)throw new ArgumentException("Unknown feature module.",nameof(module));
        var info=new ProcessStartInfo(executable){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(executable)!};
        if(module is FeatureModule.Actions or FeatureModule.WorkspacePro)info.ArgumentList.Add("--show"); // Studio exact zero arguments
        return info;
    }
    /// <summary>One fresh, exact typed permission with all verified file/ancestor handles retained.
    /// Call Prepare on a worker; only a still-current explicit owner may consume this short lease.
    /// No generic command, alternate path, or cache. This is not a publisher signature.</summary>
    public sealed class PreparedLaunch:IDisposable
    {
        readonly FeatureModule module;
        Bundle? bundle;
        readonly long verifiedAt=Stopwatch.GetTimestamp();
        internal PreparedLaunch(FeatureModule module,Bundle bundle){this.module=module;this.bundle=bundle;}
        public bool RequestLaunch(CancellationToken token)
        {
            var held=Interlocked.Exchange(ref bundle,null);if(held==null)return false;
            using(held){
                // The worker has just revalidated every pinned file; keep all handles until request.
                // No expensive rehash or filesystem discovery on the owning Dispatcher.
                if(token.IsCancellationRequested||Stopwatch.GetElapsedTime(verifiedAt).TotalMilliseconds>1000)return false;
                try{using var child=Process.Start(Command(module,held.Executable));return child!=null;}
                catch(Exception e) when(RuntimeFailure(e)){return false;}
            }
        }
        public void Dispose()=>Interlocked.Exchange(ref bundle,null)?.Dispose();
    }
    public static PreparedLaunch? Prepare(FeatureModule module,CancellationToken token)
    {
        Bundle? bundle=null;
        try{
            bundle=OpenVerified(module,AppContext.BaseDirectory,token);
            if(bundle==null||!bundle.Verify(token))return null;
            token.ThrowIfCancellationRequested();
            var permission=new PreparedLaunch(module,bundle);bundle=null;return permission;
        }catch(Exception e) when(RuntimeFailure(e)){return null;}
        finally{bundle?.Dispose();}
    }
    // Retain typed compatibility for non-UI callers; Hub uses background Prepare and owner commit.
    public static bool Show(FeatureModule module){using var prepared=Prepare(module,CancellationToken.None);return prepared?.RequestLaunch(CancellationToken.None)==true;}
}
