using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GlassKit.ControlCenter;
sealed partial class Center
{
    // Private on-disk fixture; real WPF controls, no window ever shown, no shell or providers.
    static int ReviewControlLayouts(string directory){
        Directory.CreateDirectory(directory);
        var root=Path.Combine(directory,"profile-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var checks=new List<string>();
        void Check(string name,bool ok)=>checks.Add((ok?"PASS ":"FAIL ")+name);
        static bool Same(CenterOptions a,CenterOptions b)=>a.Order.SequenceEqual(b.Order)&&a.Hidden.SequenceEqual(b.Hidden);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        try{
            var legacy=Path.Combine(root,"control-center-v1.json");
            var original=new CenterOptions{Order=["media","network","night","volume","bluetooth","quiet","brightness"],Hidden=["bluetooth"]};
            var json=JsonSerializer.SerializeToNode(original)!.AsObject();json["LaterField"]="preserve";
            File.WriteAllText(legacy,json.ToJsonString());var bytes=File.ReadAllBytes(legacy);
            var win=CenterOptions.Load(root,false);var mac=CenterOptions.Load(root,true);
            Check("both modes inherit exact legacy order and visibility",Same(original,win)&&Same(original,mac));
            Check("load is non-mutating",Directory.GetFiles(root).Length==1&&bytes.SequenceEqual(File.ReadAllBytes(legacy)));
            void Render(bool isMac,string file,Theme theme){
                var w=new Center{reviewMode=true,reviewMacMode=isMac,Width=isMac?410:456};
                w.kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);
                w.options=CenterOptions.Load(root,isMac);w.Content=null;
                w.frame.Child=w.HomeBody(w.SampleBlock);w.frame.Measure(new Size(w.Width,double.PositiveInfinity));
                w.frame.Arrange(new Rect(0,0,w.Width,w.frame.DesiredSize.Height));
                w.frame.UpdateLayout();w.Record(file,directory,"Пункт управления");
                var names=Children<TextBlock>(w.frame).Select(b=>b.Text).ToArray();
                Check(file+" matches requested media visibility",names.Contains("Northern Lights")==w.options.Has("media"));
                Check(file+" matches requested network visibility",names.Contains("Wi-Fi")==w.options.Has("network"));
                w.Close();
            }
            var m=mac with{Order=["network","volume","quiet","night","media","brightness","bluetooth"],Hidden=["media","bluetooth"]};
            m.Save(root,true,mac);
            Check("macOS save does not alter Windows",Same(CenterOptions.Load(root,false),original));
            Check("macOS order and hidden controls persisted",Same(CenterOptions.Load(root,true),m));
            Check("first migration preserves legacy bytes",bytes.SequenceEqual(File.ReadAllBytes(legacy)));
            Render(false,"WindowsAfterMacEdit",Theme.Dark);Render(true,"MacAfterMacEdit",Theme.Light);
            var next=win with{Hidden=["network","bluetooth"]};next.Save(root,false,win);
            Check("Windows edit does not alter macOS",Same(CenterOptions.Load(root,true),m));
            Check("Windows edit persists after reread",Same(CenterOptions.Load(root,false),next));
            new CenterOptions().Save(root,true,m);
            Check("reset Mac restores only that mode",Same(CenterOptions.Load(root,true),new())&&Same(CenterOptions.Load(root,false),next));
            Check("all operations preserve original v1 bytes",bytes.SequenceEqual(File.ReadAllBytes(legacy)));
            string pair=Path.Combine(root,"control-center-layouts-v2.json");
            var raw=JsonNode.Parse(File.ReadAllText(pair))!.AsObject();raw["FutureGlobal"]=17;raw["Mac"]!["FuturePerMode"]="opaque";
            File.WriteAllText(pair,raw.ToJsonString());
            var old=CenterOptions.Load(root,true);
            var first=old with{Hidden=["brightness"]};first.Save(root,true,old);
            var independent=old with{Order=old.Order.Reverse().ToArray()};independent.Save(root,true,old);
            var merged=CenterOptions.Load(root,true);raw=JsonNode.Parse(File.ReadAllText(pair))!.AsObject();
            Check("independent concurrent fields merge",merged.Hidden.SequenceEqual(first.Hidden)&&merged.Order.SequenceEqual(independent.Order));
            Check("future global and per-mode fields survive edits",raw["FutureGlobal"]!.GetValue<int>()==17&&raw["Mac"]!["FuturePerMode"]!.GetValue<string>()=="opaque");
            var before=File.ReadAllBytes(pair);
            bool conflict=false;try{(old with{Hidden=["volume"]}).Save(root,true,old);}catch(IOException){conflict=true;}
            Check("stale same field rejected without writes",conflict&&before.SequenceEqual(File.ReadAllBytes(pair)));
            raw["Version"]=19;File.WriteAllText(pair,raw.ToJsonString());var future=File.ReadAllBytes(pair);bool refused=false;
            try{new CenterOptions().Save(root,true,new());}catch(InvalidDataException){refused=true;}
            Check("future profile is displayed safely and never overwritten",Same(CenterOptions.Load(root,true),new())&&refused&&future.SequenceEqual(File.ReadAllBytes(pair)));
            var badroot=Path.Combine(root,"invalid");Directory.CreateDirectory(badroot);string bad=Path.Combine(badroot,"control-center-v1.json");File.WriteAllText(bad,"{");
            refused=false;try{new CenterOptions().Save(badroot,false,new());}catch(JsonException){refused=true;}
            Check("malformed legacy cannot trigger migration or overwrite",refused&&File.ReadAllText(bad)=="{"&&!File.Exists(Path.Combine(badroot,"control-center-layouts-v2.json")));
            var empty=Path.Combine(root,"never-created");
            Check("missing profile renders defaults without any files",Same(CenterOptions.Load(empty,true),new())&&!Directory.Exists(empty));
        }catch(Exception e){checks.Add("FAIL unexpected: "+e);}
        finally{app.Shutdown();}
        File.WriteAllLines(Path.Combine(directory,"mode-layouts.txt"),checks);
        return checks.All(s=>s.StartsWith("PASS "))?0:1;
    }
}
