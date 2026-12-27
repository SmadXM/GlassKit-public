using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using GlassKit;
using GlassKit.Core;
using GlassKit.Design;
using GlassKit.Hub;

internal static class ShellModeCheck
{
    internal static void Run()
    {
        void Check(bool v,string n){if(!v)throw new InvalidOperationException(n);Console.WriteLine("PASS "+n);}
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var kit=new Kit(Theme.Dark,Effects.Glass,Material.Hybrid,false);
        var original=new BarPlan(Mode:1,Height:59,Reverse:true,Magnify:false,KeepCenterVisible:true);
        var link=new LinkOptions(true,false,true,Bar:original);
        Reply Status(LinkOptions? l,int pid=20)=>new(Guid.Empty,"Dock","Glass Dock","0.4.28",pid,["status","taskbar"],[ShellModeSelector.Capability],l,Theme.Dark,Effects.Glass);
        foreach(var mac in new[]{false,true}){
            int requests=0;bool? target=null;
            var grid=ShellModeSelector.Choices(kit,mac,v=>{requests++;target=v;});
            var buttons=grid.Children.OfType<Button>().ToArray();
            Check(buttons.Length==2&&buttons.All(b=>b.Focusable)&&buttons.Select(AutomationProperties.GetName).SequenceEqual(["Windows","macOS"]),"two named keyboard actions in "+(mac?"macOS":"Windows"));
            var known=buttons[mac?1:0];var other=buttons[mac?0:1];
            Check(AutomationProperties.GetItemStatus(known)=="Выбран"&&AutomationProperties.GetHelpText(other).Length>12,"accessible selection and behavior descriptions");
            known.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));other.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(requests==1&&target==!mac&&AutomationProperties.GetItemStatus(known)=="Выбран"&&AutomationProperties.GetItemStatus(other)!="Выбран","no reselect command or optimistic mode before Dock acknowledgement");
        }
        Check(new Request("taskbar",TargetPid:20).ForProcess(20)&&!new Request("taskbar",TargetPid:20).ForProcess(21)&&new Request("status").ForProcess(21),"addressed commands refuse replacement peers; legacy requests stay compatible");
        var requestsOut=new List<(string,LinkOptions?,LinkOptions?)>();
        Task<Reply> Ask(string command,LinkOptions? target,LinkOptions? baseline){
            requestsOut.Add((command,target,baseline));return Task.FromResult(Status(command=="status"?link:target));
        }
        var ok=ShellModeSelector.Change(20,true,Ask).GetAwaiter().GetResult();
        Check(requestsOut.Count==2&&requestsOut[0]==("status",null,null)&&requestsOut[1]==("taskbar",link with{Bar=original with{MacMode=true}},link)&&ok.Link!.Bar!.MacMode,"fresh PID status, MacMode-only request and matching acknowledgement");
        requestsOut.Clear();ShellModeSelector.Change(20,false,Ask).GetAwaiter().GetResult();
        Check(requestsOut.Count==1,"already confirmed mode sends no write");
        void Reject(Func<string,LinkOptions?,LinkOptions?,Task<Reply>> ask,string n){
            bool failed=false;try{ShellModeSelector.Change(20,true,ask).GetAwaiter().GetResult();}catch(IOException){failed=true;}Check(failed,n);
        }
        Reject((cmd,t,b)=>Task.FromResult(Status(cmd=="status"?link:t,cmd=="status"?20:21)),"replacement process rejected");
        Reject((cmd,t,b)=>Task.FromResult(Status(link)),"unapplied mode rejected");
        Reject((cmd,t,b)=>Task.FromException<Reply>(new IOException("fixture disconnected")),"disconnect does not imply success");
        int legacyWrites=0;
        Reject((cmd,t,b)=>{if(cmd!="status")legacyWrites++;return Task.FromResult(Status(link) with{Parameters=[]});},"legacy mode peer is read-only");
        Check(legacyWrites==0,"no whole-profile legacy write on a new selector");
        var current=typeof(Hub).Assembly.GetName().Version!;
        Check(Packages.SupportsMinimumHub("0.5.2")&&Packages.SupportsMinimumHub(current.ToString(3))&&!Packages.SupportsMinimumHub((current.Major+1)+".0.0")&&!Packages.SupportsMinimumHub("bad"),"managed package minimum follows the running Hub assembly");
        var folder=Path.Combine(Path.GetTempPath(),"GlassKit-Modes-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);var path=Path.Combine(folder,"fixture.json");
        try{
            var json=JsonSerializer.SerializeToNode(link)!.AsObject();json["Bar"]!["FutureModeOpt"]=17;json["FutureGlobal"]=true;File.WriteAllText(path,json.ToJsonString());
            LinkOptions Validate(string s)=>JsonSerializer.Deserialize<LinkOptions>(s)!;
            var after=SettingsTransaction.Update(path,link,link with{Bar=original with{MacMode=true}},Validate);
            var reverted=SettingsTransaction.Update(path,after,after with{Bar=after.Bar! with{MacMode=false}},Validate);
            var raw=JsonNode.Parse(File.ReadAllText(path))!;
            Check(reverted==link&&raw["FutureGlobal"]!.GetValue<bool>()&&raw["Bar"]!["FutureModeOpt"]!.GetValue<int>()==17,"real BarPlan round trip retains options and unknown fields");
        }finally{foreach(var f in Directory.EnumerateFiles(folder))File.Delete(f);Directory.Delete(folder);}
        app.Shutdown();
    }
}
