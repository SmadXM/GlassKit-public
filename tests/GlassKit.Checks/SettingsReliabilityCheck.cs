using System.IO;
using GlassKit.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class SettingsReliabilityCheck
{
    internal record Nested(bool Mac=false,int Height=52);
    internal record Profile(int Icon=30,string[] Pins=null!,Nested? Bar=null);
    static Profile Read(string json)
    {
        var p=JsonSerializer.Deserialize<Profile>(json)??throw new InvalidDataException();
        if(p.Icon is <26 or >36||p.Pins==null||p.Bar==null||p.Bar.Height is <48 or >60)
            throw new InvalidDataException();
        return p;
    }
    static void Check(bool condition,string text)
    {
        if(!condition)throw new InvalidOperationException(text);
        Console.WriteLine("PASS "+text);
    }
    internal static void Run()
    {
        var folder=Path.Combine(Path.GetTempPath(),"GlassKit-settings-check-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,"options.json");
        try{
            const string initial="""{"Icon":30,"Pins":["a","b"],"Bar":{"Mac":false,"Height":52,"Future":9},"Future":{"Enabled":true}}""";
            File.WriteAllText(path,initial);
            var baseline=Read(initial);
            var a=Task.Run(()=>SettingsTransaction.Update(path,baseline,baseline with{Icon=34},Read));
            var b=Task.Run(()=>SettingsTransaction.Update(path,baseline,baseline with{Bar=baseline.Bar! with{Mac=true}},Read));
            Task.WaitAll(a,b);
            var both=Read(File.ReadAllText(path));
            Check(both.Icon==34&&both.Bar!.Mac,"disjoint concurrent edits");
            var document=JsonNode.Parse(File.ReadAllText(path))!;
            Check(document["Future"]!["Enabled"]!.GetValue<bool>()&&document["Bar"]!["Future"]!.GetValue<int>()==9,"unknown root and nested JSON fields retained");
            var pins=SettingsTransaction.Update(path,baseline,baseline with{Pins=["a","c"]},Read);
            Check(pins.Icon==34&&pins.Bar!.Mac&&pins.Pins.SequenceEqual(["a","c"]),"stale dialog patches only changed settings");
            var target=baseline with{Bar=baseline.Bar! with{Height=56}};
            var merged=SettingsTransaction.Merge(pins,baseline,target);
            Check(merged.Bar!.Height==56&&merged.Bar.Mac&&merged.Icon==34,"IPC baseline patch preserves other modes and fields");
            Check(SettingsTransaction.Confirmed(merged,baseline,target),"IPC confirmation ignores unrelated changes");
            Check(!SettingsTransaction.Confirmed(pins,baseline,target),"IPC confirmation detects unapplied change");
            var slider=merged with{Bar=merged.Bar with{Height=58}};
            Check(SettingsTransaction.Merge(merged,merged,slider).Bar!.Height==58,"next in-flight slider baseline accepted");
            var before=File.ReadAllText(path);
            try{SettingsTransaction.Update(path,baseline,baseline with{Icon=32},Read);throw new Exception("expected conflict");}
            catch(IOException){}
            Check(File.ReadAllText(path)==before,"same-field stale edit blocked, last good retained");
            File.WriteAllText(path,"{");
            try{SettingsTransaction.Update(path,pins,pins with{Icon=36},Read);throw new Exception("expected malformed refusal");}
            catch(JsonException){}
            Check(File.ReadAllText(path)=="{","malformed persisted file not overwritten, last good in caller remains");
            File.WriteAllText(path,before);
            try{SettingsTransaction.Update(path,pins,pins with{Icon=100},Read);throw new Exception("expected validation refusal");}
            catch(InvalidDataException){}
            Check(File.ReadAllText(path)==before,"invalid candidate leaves persisted profile intact");
            Check(!StartupOwnership.CanChange("\"C:\\Old\\GlassKit.Dock.exe\"","\"C:\\New\\GlassKit.Dock.exe\""),"different version refused");
            Check(StartupOwnership.CanChange("\"C:\\NEW\\GlassKit.Dock.exe\"","\"C:\\New\\GlassKit.Dock.exe\""),"same command case-insensitive");
            Check(StartupOwnership.CanChange(null,"\"C:\\New\\GlassKit.Dock.exe\""),"no owner can register");
        }finally{
            foreach(var file in Directory.EnumerateFiles(folder))File.Delete(file);
            Directory.Delete(folder);
        }
    }
}
