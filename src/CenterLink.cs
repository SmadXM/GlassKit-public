using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace GlassKit;

internal record NotificationOptions(bool Indicator=true,bool Calendar=true,bool CalendarFirst=true,bool Group=true,bool Newest=true)
{
    static string FileName=>Path.Combine(SharedLook.Root,"notifications-v1.json");
    internal static string Seen=>Path.Combine(SharedLook.Root,"notifications-seen.txt");
    public static NotificationOptions Load(){
        try{return JsonSerializer.Deserialize<NotificationOptions>(File.ReadAllText(FileName))??new();}
        catch(Exception){return new();}
    }
    public void Save(){
        Directory.CreateDirectory(SharedLook.Root);
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));
        File.Move(FileName+".tmp",FileName,true);
        CenterLink.Signal(CenterLink.Badge);
    }
}

internal record CenterOptions
{
    internal static readonly string[] Blocks=["network","bluetooth","quiet","night","brightness","volume","media"];
    public string[] Order {get;init;}=Blocks;
    public string[] Hidden {get;init;}=[];
    public int Version {get;init;}=1;
    public bool Has(string id)=>!Hidden.Contains(id);
    static string FileName=>Path.Combine(SharedLook.Root,"control-center-v1.json");
    public static CenterOptions Load(){
        try{
            var o=JsonSerializer.Deserialize<CenterOptions>(File.ReadAllText(FileName));
            if(o is {Version:1,Order:not null,Hidden:not null}&&o.Order.Order().SequenceEqual(Blocks.Order()))return o;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }
    public void Save(){
        Directory.CreateDirectory(SharedLook.Root);
        File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));File.Move(FileName+".tmp",FileName,true);
    }
}

// One-shot notifications, scoped to the current desktop session. No resident broker.
internal static class CenterLink
{
    public const string MacBarTitle=MacShellIdentity.Title,MacAnchorProperty=MacShellIdentity.Anchor,MacBarSentinel=MacShellIdentity.Sentinel;
    public const string Widgets=@"Local\GlassKit.Widgets.Toggle.1",WidgetChange=@"Local\GlassKit.Widgets.Change.1",
        WidgetSettings=@"Local\GlassKit.Widgets.Hub.1",ForecastReady=@"Local\GlassKit.Widgets.Forecast.1";
    public static bool OpenWidgets(){
        CloseAudio();
        var h=FindWindowW(null,"Glass Control Center");
        if(h!=0&&GetWindowThreadProcessId(h,out int pid)!=0)AllowSetForegroundWindow(pid);
        return Signal(Widgets)||Launch("ControlCenter","--widgets");
    }
    public const string Notices=@"Local\GlassKit.Notifications.Toggle.1",Badge=@"Local\GlassKit.Notifications.Badge.1";
    public static bool OpenNotices(){
        CloseAudio();
        var h=FindWindowW(null,"Glass Control Center");
        if(h!=0&&GetWindowThreadProcessId(h,out int pid)!=0)AllowSetForegroundWindow(pid);
        return Signal(Notices)||Launch("ControlCenter","--notifications");
    }
    public const string Toggle=@"Local\GlassKit.Center.Toggle.1",Dismiss=@"Local\GlassKit.Center.Close.1",Settings=@"Local\GlassKit.Center.Hub.1";
    [DllImport("user32",CharSet=CharSet.Unicode)] internal static extern nint FindWindowW(string? cls,string? title);
    [DllImport("user32")] static extern bool PostMessageW(nint h,int m,nint a,nint b);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int id);
    public static bool Signal(string name){
        if(!EventWaitHandle.TryOpenExisting(name,out var e))return false;
        using(e)return e.Set();
    }
    public static void CloseAudio(){
        var h=FindWindowW("GlassKit023","Glass Audio");
        if(h!=0)PostMessageW(h,16,0,0);
    }
    public static bool Launch(string module,string arg=""){
        var file=$"GlassKit.{module}.exe";
        string[] paths=[Path.Combine(AppContext.BaseDirectory,"..",module,file),
            Path.Combine(AppContext.BaseDirectory,"../../../../GlassKit."+module+"/bin/Release",
                module=="ControlCenter"?"net10.0-windows10.0.22621.0":"net10.0-windows",file)];
        try{
            var path=paths.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
            if(path==null)return false;
            using var p=Process.Start(new ProcessStartInfo(path,arg){UseShellExecute=false});
            if(p==null)return false;
            AllowSetForegroundWindow(p.Id);return true;
        }catch(Exception){return false;}
    }
    [DllImport("user32")] static extern int GetWindowThreadProcessId(nint h,out int pid);
    public static void Open(){
        CloseAudio();
        var h=FindWindowW(null,"Glass Control Center");
        if(h!=0&&GetWindowThreadProcessId(h,out int pid)!=0)AllowSetForegroundWindow(pid);
        if(!Signal(Toggle)&&!Launch("ControlCenter"))try{
            Process.Start(new ProcessStartInfo("ms-settings:network-status"){UseShellExecute=true})?.Dispose();
        }catch(Exception){}
    }
}
