using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace GlassKit.Core;

/// <summary>Separate opt-in Overview launch; v1 Workspace chooser stays unchanged.</summary>
public static class OverviewLink
{
    const string Module="GlassKit.Workspace";
    const string Library="GlassKit.Workspace/0.1.2";
    const int MaxDepsBytes=1024*1024;
    static readonly Version OverviewVersion=new Version(0,1,2,0);

    static bool LocalDrivePath(string path)=>path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2]=='\\';
    static bool LocalRuntimeOrigin(string path)=>LocalDrivePath(path)&&(new DriveInfo(path[..3]).DriveType is DriveType.Fixed or DriveType.Removable);
    internal static string? Locate(string origin,Func<string,bool> exists,Func<string,bool> capability)
    {
        // Reject nonlocal origins before even probing for existence of sibling files.
        if(!LocalDrivePath(origin)||WorkspaceLink.Locate(origin,exists) is not {} exe||!LocalDrivePath(exe))return null;
        string? dir=Path.GetDirectoryName(exe);
        if(dir==null||!exists(Path.Combine(dir,"GlassKit.Workspace.dll"))||
            !exists(Path.Combine(dir,"GlassKit.Workspace.deps.json"))||!exists(Path.Combine(dir,"GlassKit.Workspace.runtimeconfig.json")))return null;
        return capability(exe)?exe:null;
    }

    static bool Obj(JsonElement parent,string key,out JsonElement value)
    {
        value=default;
        return parent.ValueKind==JsonValueKind.Object&&parent.TryGetProperty(key,out value)&&value.ValueKind==JsonValueKind.Object;
    }
    static bool SingleWorkspaceVersion(JsonElement entries)=>entries.EnumerateObject().Count(x=>x.Name.StartsWith(Module+"/",StringComparison.Ordinal))==1;
    // Metadata-only compatibility check, not a package signature. Exact package hashes are checked by release tooling.
    internal static bool Metadata(AssemblyName assembly,string deps)
    {
        if(assembly.Name!=Module||assembly.Version!=OverviewVersion||deps.Length==0||deps.Length>MaxDepsBytes)return false;
        try{
            using var doc=JsonDocument.Parse(deps,new JsonDocumentOptions{MaxDepth=32,AllowDuplicateProperties=false});var root=doc.RootElement;
            if(!Obj(root,"libraries",out var libraries)||!SingleWorkspaceVersion(libraries)||!Obj(libraries,Library,out var lib)||
                !lib.TryGetProperty("type",out var type)||type.ValueKind!=JsonValueKind.String||!(type.GetString()=="project"))return false;
            if(!Obj(root,"runtimeTarget",out var rt)||!rt.TryGetProperty("name",out var target)||target.ValueKind!=JsonValueKind.String||
                target.GetString() is not {} targetName||!Obj(root,"targets",out var targets)||!Obj(targets,targetName,out var entries)||
                !SingleWorkspaceVersion(entries)||!Obj(entries,Library,out var project)||!Obj(project,"runtime",out var runtime))return false;
            return runtime.TryGetProperty("GlassKit.Workspace.dll",out var file)&&file.ValueKind==JsonValueKind.Object;
        }catch(JsonException){return false;}
    }
    static bool Supports(string exe)
    {
        string dir=Path.GetDirectoryName(exe)!;
        var assembly=AssemblyName.GetAssemblyName(Path.Combine(dir,"GlassKit.Workspace.dll"));
        using var stream=new FileStream(Path.Combine(dir,"GlassKit.Workspace.deps.json"),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <=0 or >MaxDepsBytes)return false;
        using var reader=new StreamReader(stream);
        return Metadata(assembly,reader.ReadToEnd());
    }
    static bool RuntimeFailure(Exception e)=>e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or
        InvalidOperationException or ArgumentException or NotSupportedException or BadImageFormatException or System.Security.SecurityException;
    public static bool Available()
    {
        try{return LocalRuntimeOrigin(AppContext.BaseDirectory)&&Locate(AppContext.BaseDirectory,File.Exists,Supports)!=null;}
        catch(Exception e) when(RuntimeFailure(e)){return false;}
    }
    internal static ProcessStartInfo OverviewCommand(string executable)=>new(executable){UseShellExecute=false,
        WorkingDirectory=Path.GetDirectoryName(executable)!,ArgumentList={"--overview"}};
    public static bool Show()
    {
        try{
            if(!LocalRuntimeOrigin(AppContext.BaseDirectory)||Locate(AppContext.BaseDirectory,File.Exists,Supports) is not {} exe)return false;
            using var child=Process.Start(OverviewCommand(exe));return child!=null;
        }catch(Exception e) when(RuntimeFailure(e)){return false;}
    }
}
