using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GlassKit.Core;
using GlassKit.Core.Studio;

static class Program
{
    static int checks;
    static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks++;Console.WriteLine("PASS "+label);}
    static void Reject(Action action,string label){try{action();}catch(ArgumentException){Check(true,label);return;}Check(false,label);}
    static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static int Main(){
        string parent=Path.GetFullPath(Path.GetTempPath());
        string root=Path.Combine(parent,"GlassKit-StudioObserved-"+Guid.NewGuid().ToString("N"));
        var reader=new StudioReadOnlyLayoutReader(root);
        Check(reader.Capture().Status==StudioObservedStatus.Unavailable&&!Directory.Exists(root),"Missing reader root does not create directory/defaults");
        Directory.CreateDirectory(root);
        string center=Path.Combine(root,"control-center-layouts-v2.json"),widgets=Path.Combine(root,"widgets-v1.json");
        var c=JsonSerializer.SerializeToUtf8Bytes(new{Version=2,
            Windows=new{Version=1,Order=StudioLayout.CenterIds,Hidden=new[]{"night"}},
            Mac=new{Version=1,Order=StudioLayout.CenterIds,Hidden=new[]{"brightness"}}});
        var w=JsonSerializer.SerializeToUtf8Bytes(new WidgetOptions{Enabled=false,City="PRIVATE-FIXTURE",Point="10,20",Drive="X:",
            Hidden=["disk","weather"],Wide=["cpu"]});
        File.WriteAllBytes(center,c);
        Check(reader.Capture().Status==StudioObservedStatus.Unavailable,"Missing widgets file never substituted");
        File.WriteAllBytes(widgets,w);
        var result=reader.Capture();
        Check(result.Status==StudioObservedStatus.Available&&result.Observed is not null,"Exact real schema fixture captured");
        var observed=result.Observed!;
        Check(observed.CenterSha256==Hash(c)&&observed.WidgetsSha256==Hash(w)&&observed.Values.Center.Windows.Hidden.SequenceEqual(new[]{"night"})&&
            observed.Values.Center.MacOS.Hidden.SequenceEqual(new[]{"brightness"}),"Exact readback hashes and separate center");
        Check(!observed.Values.Widgets.Enabled&&observed.Values.Widgets.Hidden.SequenceEqual(new[]{"disk","weather"})&&
            observed.Values.Widgets.Wide.SequenceEqual(new[]{"cpu"}),"Shared widgets typed fields only");
        Check(!JsonSerializer.Serialize(observed).Contains("PRIVATE-FIXTURE",StringComparison.Ordinal),"Unrelated provider fields never exposed");
        var preview=StudioApplicabilityAdapter.PreviewObserved(observed,StudioState.Default,"default");
        Check(!preview.IsSynthetic&&!preview.AppliesSettings&&preview.Origin==StudioApplicabilityOrigin.ObservedSettings&&preview.Rows.Length==7,
            "Observed preview explicitly distinct from sample but no write");
        Check(preview.Rows.Single(r=>r.Target==StudioProjectionTarget.CenterWindows&&r.Field==StudioProjectionField.Hidden).Current.SequenceEqual(new[]{"night"}),
            "Observed actual typed row, not substituted sample");
        void Invalid(string path,byte[] payload,string label){
            File.WriteAllBytes(path,payload);
            var rejected=reader.Capture();
            Check(rejected.Status==StudioObservedStatus.Malformed&&rejected.Observed is null,label);
            Check(File.ReadAllBytes(path).SequenceEqual(payload),label+" unchanged");
            File.WriteAllBytes(path,path==center?c:w);
        }
        Invalid(center,Encoding.UTF8.GetBytes("{}"),"Missing center fields malformed");
        Invalid(center,Encoding.UTF8.GetBytes("{"),"Malformed center JSON");
        Invalid(center,Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(c).Replace("\"Version\":2","\"Version\":3")),"Wrong CenterLayouts schema");
        Invalid(center,Encoding.UTF8.GetBytes("{\"Version\":2,"+Encoding.UTF8.GetString(c)[1..]),"Duplicate center version property");
        var badCenter=JsonNode.Parse(c)!.AsObject();badCenter["Mac"]!["Hidden"]=new JsonArray(JsonValue.Create("bogus"));
        Invalid(center,Encoding.UTF8.GetBytes(badCenter.ToJsonString()),"Invalid nested layout key rejected");
        Invalid(widgets,Encoding.UTF8.GetBytes("{}"),"Missing widget fields never default");
        Invalid(widgets,Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(w).Replace("\"Version\":1","\"Version\":2")),"Wrong WidgetOptions schema");
        Invalid(widgets,Encoding.UTF8.GetBytes("{\"Hidden\":[],"+Encoding.UTF8.GetString(w)[1..]),"Duplicate widget layout field rejected");
        var badWidget=JsonNode.Parse(w)!.AsObject();badWidget["Order"]=new JsonArray(JsonValue.Create("weather"),JsonValue.Create("weather"));
        Invalid(widgets,Encoding.UTF8.GetBytes(badWidget.ToJsonString()),"Incomplete and duplicate widget array rejected");
        Invalid(widgets,new byte[]{0xff,0xfe},"Invalid UTF8 rejected");
        Invalid(widgets,new byte[StudioReadOnlyLayoutReader.MaxBytes+1],"Bounded document size rejected");
        File.Delete(center);File.WriteAllBytes(Path.Combine(root,"control-center-v1.json"),c);
        Check(reader.Capture().Status==StudioObservedStatus.Unavailable,"Legacy fallback intentionally not read");
        File.WriteAllBytes(center,c);
        using(var held=new FileStream(widgets,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(reader.Capture().Status==StudioObservedStatus.IoFailure,"Locked file yields unavailable evidence, never fallback");
        Check(File.ReadAllBytes(center).SequenceEqual(c)&&File.ReadAllBytes(widgets).SequenceEqual(w),"Read path preserves exact file bytes");
        Check(Directory.EnumerateFiles(root).Count()==3&&!Directory.EnumerateDirectories(root).Any(),"Reader creates no locks, backups, dirs or temp files");
        Reject(()=>new StudioReadOnlyLayoutReader("relative/path"),"Relative root rejected");
        Reject(()=>new StudioReadOnlyLayoutReader(Path.Combine(root,"..","outside")),"Traversal root rejected");
        if(OperatingSystem.IsWindows())Reject(()=>new StudioReadOnlyLayoutReader(Path.Combine(root,"NUL")),"Reserved Windows device root rejected");
        Check(Path.GetDirectoryName(Path.GetFullPath(root))==Path.TrimEndingDirectorySeparator(parent)&&
            Path.GetFileName(root).StartsWith("GlassKit-StudioObserved-",StringComparison.Ordinal),"Cleanup limited to own temp root");
        Directory.Delete(root,true);
        Console.WriteLine($"PASS {checks} observed Studio file-fixture checks; no user settings accessed.");
        return 0;
    }
}
