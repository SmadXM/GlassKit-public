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
    internal static CenterOptions Load(string root,bool mac){
        try{return CenterLayouts.Read(root).For(mac);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){return new();}
    }
    internal CenterOptions Save(string root,bool mac,CenterOptions original)=>CenterLayouts.Save(root,mac,original,this);
    internal bool Valid=>Version==1&&Order is not null&&Hidden is not null&&
        Order.Length==Blocks.Length&&Order.Order().SequenceEqual(Blocks.Order())&&
        Hidden.Length<=Blocks.Length&&Hidden.Distinct().Count()==Hidden.Length&&Hidden.All(Blocks.Contains);
}

// V1 remains byte-for-byte available to an older installation. Opening a panel never migrates;
// the first explicit edit seeds *both* independent modes from the old user's layout.
internal record CenterLayouts(int Version,CenterOptions Windows,CenterOptions Mac){
    internal CenterOptions For(bool mac)=>mac?Mac:Windows;
    CenterLayouts With(bool mac,CenterOptions o)=>mac?this with{Mac=o}:this with{Windows=o};
    static string FileName(string root)=>Path.Combine(root,"control-center-layouts-v2.json");
    static InvalidDataException Invalid()=>new("Не удалось прочитать раскладки пункта управления. Исходный файл сохранён.");
    static CenterLayouts Parse(string json)=>JsonSerializer.Deserialize<CenterLayouts>(json) is
        {Version:2,Windows:{Valid:true},Mac:{Valid:true}} value?value:throw Invalid();
    internal static CenterLayouts Read(string root){
        try{return Parse(File.ReadAllText(FileName(root)));}
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){}
        CenterOptions v1;
        try{v1=JsonSerializer.Deserialize<CenterOptions>(File.ReadAllText(Path.Combine(root,"control-center-v1.json"))) is
            {Valid:true} o?o:throw Invalid();}
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException){v1=new();}
        return new(2,v1,v1);
    }
    internal static CenterOptions Save(string root,bool mac,CenterOptions original,CenterOptions requested){
        if(!original.Valid||!requested.Valid)throw Invalid();
        var latest=Read(root); // strict for writes, including malformed/future legacy or new profiles
        var next=GlassKit.Core.SettingsTransaction.Merge(latest.For(mac),original,requested);
        return GlassKit.Core.SettingsTransaction.Update(FileName(root),latest,latest.With(mac,next),Parse).For(mac);
    }
}

// One-shot notifications, scoped to the current desktop session. No resident broker.
internal static class CenterLink
{
    public const string MacBarTitle=MacShellIdentity.Title,MacAnchorProperty=MacShellIdentity.Anchor,MacBarSentinel=MacShellIdentity.Sentinel;
    public const string Widgets=@"Local\GlassKit.Widgets.Toggle.1",WidgetChange=@"Local\GlassKit.Widgets.Change.1",
        WidgetSettings=@"Local\GlassKit.Widgets.Hub.1",ForecastReady=@"Local\GlassKit.Widgets.Forecast.1";
    public const string Bluetooth=@"Local\GlassKit.Center.Bluetooth.1";
    public static bool OpenBluetooth(){
        CloseAudio();
        var h=FindWindowW(null,"Glass Control Center");
        if(h!=0&&GetWindowThreadProcessId(h,out int pid)!=0)AllowSetForegroundWindow(pid);
        return Signal(Bluetooth)||Launch("ControlCenter","--bluetooth");
    }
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
