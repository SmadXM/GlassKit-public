using System.Diagnostics;

namespace GlassKit.Core;

/// <summary>Open the bundled Workspace chooser. Merely launching does not apply a layout.</summary>
public static class WorkspaceLink
{
    internal static string? Locate(string origin,Func<string,bool> exists)=>LocateStandalone(origin,exists,"Workspace");
    internal static string? LocateStandalone(string origin,Func<string,bool> exists,string module){
        if(module is not ("Workspace" or "Drop"))return null;
        string executable="GlassKit."+module+".exe";
        var here=new DirectoryInfo(origin);
        var bundled=Path.GetFullPath(Path.Combine(origin,"..",module,executable));
        if(exists(bundled))return bundled;
        if(here.Parent?.Name!="Release"||here.Parent.Parent?.Name!="bin"||
            here.Parent.Parent.Parent?.Name is not ("GlassKit.Dock" or "GlassKit.Hub")||here.Parent.Parent.Parent.Parent?.Name!="src")return null;
        var project=Path.Combine(here.Parent.Parent.Parent.Parent.FullName,"GlassKit."+module,"bin","Release");
        foreach(var target in new[]{"net10.0-windows10.0.22621.0","net10.0-windows"}){
            var file=Path.Combine(project,target,executable);if(exists(file))return file;
        }
        return null;
    }
    internal static ProcessStartInfo Command(string executable)=>new(executable){UseShellExecute=false,
        WorkingDirectory=Path.GetDirectoryName(executable)!,ArgumentList={"--show"}};
    public static bool Show()=>ShowStandalone(Locate);
    internal static bool ShowStandalone(Func<string,Func<string,bool>,string?> locate){
        try{
            if(locate(AppContext.BaseDirectory,File.Exists) is not {} exe)return false;
            using var child=Process.Start(Command(exe));return child!=null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException){return false;}
    }
}
