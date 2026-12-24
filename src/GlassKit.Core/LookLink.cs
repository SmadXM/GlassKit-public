using System.Diagnostics;
using System.Globalization;

namespace GlassKit.Core;

/// <summary>Start the first-party viewer, never the selected file or its association.</summary>
public static class LookLink
{
    // Lexical gate only. Disk type, final handle, attributes and format are checked by Glass Look.
    public static bool IsLocalCandidate(string? path)=>path is {Length:>=4}&&char.IsAsciiLetter(path[0])&&path[1]==':'&&
        (path[2]=='\\'||path[2]=='/')&&path.AsSpan(2).IndexOfAny(':','\0')<0&&path.IndexOf('"')<0&&Path.IsPathFullyQualified(path);

    internal static ProcessStartInfo Command(string executable,string file,int x,int y)=>new(executable){
        UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(executable)!,
        ArgumentList={"--preview",file,"--anchor",x.ToString(CultureInfo.InvariantCulture),y.ToString(CultureInfo.InvariantCulture)}
    };
    public static bool Open(string path,int x,int y){
        if(!IsLocalCandidate(path))return false;
        try{
            const string name="GlassKit.Look.exe";
            var origin=AppContext.BaseDirectory;
            var here=new DirectoryInfo(origin);
            bool buildTree=here.Parent?.Name=="Release"&&here.Parent.Parent?.Name=="bin"&&
                here.Parent.Parent.Parent?.Name is "GlassKit.Dock" or "GlassKit.Hub"&&here.Parent.Parent.Parent.Parent?.Name=="src";
            // Do not search PATH, registry app associations, the selected file's directory or working directory.
            var installed=Path.GetFullPath(Path.Combine(origin,"..","Look",name));
            var debugLayout=Path.GetFullPath(Path.Combine(origin,"..","..","..","..","GlassKit.Look","bin","Release","net10.0-windows10.0.22621.0",name));
            var exe=File.Exists(installed)?installed:buildTree&&File.Exists(debugLayout)?debugLayout:null;
            if(exe==null)return false;
            using var child=Process.Start(Command(exe,path,x,y));
            return child!=null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException or NotSupportedException){return false;}
    }
}
