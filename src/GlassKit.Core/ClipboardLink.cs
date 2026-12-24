using System.Diagnostics;

namespace GlassKit.Core;

/// <summary>Launch only a co-shipped, local module after a user action. No clipboard access here.</summary>
public static class ClipboardLink
{
    internal static string? Locate(string directory){
        const string filename="GlassKit.Clipboard.exe";
        string[] candidates=[
            Path.Combine(directory,"..","Clipboard",filename),
            Path.Combine(directory,"..","..","..","..","GlassKit.Clipboard","bin","Release","net10.0-windows10.0.22621.0",filename)
        ];
        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }
    public static bool Show(){
        try{
            if(Locate(AppContext.BaseDirectory) is not {} executable)return false;
            using var child=Process.Start(new ProcessStartInfo(executable){UseShellExecute=false,
                WorkingDirectory=Path.GetDirectoryName(executable)!,ArgumentList={"--show"}});
            return child!=null;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException){return false;}
    }
}
