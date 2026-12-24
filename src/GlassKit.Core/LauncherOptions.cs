using System.Text.Json;

namespace GlassKit.Core;

public record LauncherOptions
{
    public const string Change=@"Local\GlassKit.Launcher.Change.1",Toggle=@"Local\GlassKit.Launcher.Open.1",
        Conflict=@"Local\GlassKit.Launcher.Conflict.1";
    public static readonly string[] Sources=["apps","windows","files","settings","glass","math","actions","commands","web"];
    public static readonly string[] Engines=["Bing","Google","DuckDuckGo","Яндекс"];
    public int Version {get;init;}=1;
    public bool Enabled {get;init;}=true;
    public int Modifiers {get;init;}=3;
    public int Key {get;init;}=32;
    public int Width {get;init;}=664;
    public int Limit {get;init;}=12;
    public int Engine {get;init;}
    public string[] Hidden {get;init;}=[];
    public bool History {get;init;}=true;
    public bool Has(string source)=>!Hidden.Contains(source);
    public string Shortcut=>(Modifiers==0?"Нет":((Modifiers&2)>0?"Ctrl + ":"")+((Modifiers&1)>0?"Alt + ":"")+
        ((Modifiers&4)>0?"Shift + ":"")+(Key==32?"Space":((char)Key).ToString()));
    public static string Log(string root)=>Path.Combine(root,"launcher-history-v1.json");
    static string FileName(string root)=>Path.Combine(root,"launcher-v1.json");
    public static LauncherOptions Load(string root){
        try{
            var value=JsonSerializer.Deserialize<LauncherOptions>(File.ReadAllText(FileName(root)));
            if(value is {Version:1,Modifiers:>=0 and <=7,Key:32 or >=65 and <=90 or >=48 and <=57,
                Width:>=620 and <=700,Limit:>=4 and <=24,Engine:>=0 and <4,Hidden:not null})return value;
        }catch(Exception){}
        return new();
    }
    public void Save(string root){
        Directory.CreateDirectory(root);
        var path=FileName(root);
        File.WriteAllText(path+".tmp",JsonSerializer.Serialize(this));File.Move(path+".tmp",path,true);
    }
}
