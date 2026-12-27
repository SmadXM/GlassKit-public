using System.Text.Json;
using GlassKit;
using GlassKit.Core;
using GlassKit.Hub;

internal static class ShellEffectiveCheck
{
    internal static void Run(){
        bool all=true;
        void Check(bool success,string label){
            all&=success;Console.WriteLine((success?"PASS ":"FAIL ")+label);
        }
        var original=new BarPlan(MacMode:true);
        var link=new LinkOptions(true,false,true,Bar:original);
        Reply Status(ShellModeStatus? state,LinkOptions? l=null)=>new(Guid.Empty,"Dock","Glass Dock","0.4.30",20,["status","taskbar"],[ShellModeSelector.Capability],l??link,Theme.Dark,Effects.Glass,ShellMode:state);
        var fallback=ShellModeStatus.Resolve(true,false,false);
        var recovered=ShellModeStatus.Resolve(true,false,true);
        var full=ShellModeStatus.Resolve(true,true,false);
        var fallbackReply=Status(fallback);
        var restoredReply=Status(recovered);
        var suppressedReply=Status(full);
        var oldReply=Status(null);
        Check(ShellModeSelector.Presentation(fallbackReply).Warning&&ShellModeSelector.Presentation(fallbackReply).Text.Contains("Windows")&&
            ShellModeSelector.Presentation(fallbackReply).Text.Contains("macOS"),"fallback warns explicitly while preserving selected macOS");
        Check(!ShellModeSelector.Presentation(restoredReply).Warning&&ShellModeSelector.Presentation(restoredReply).Text.Contains("macOS"),"confirmed active macOS is distinguished from fallback");
        Check(!ShellModeSelector.Presentation(suppressedReply).Warning&&ShellModeSelector.Presentation(suppressedReply).Text.Contains("полноэкран"),"fullscreen is intentionally hidden rather than failure");
        Check(ShellModeSelector.Presentation(oldReply).Warning,"legacy reply cannot claim the top bar is visible");
        Check(ShellModeSelector.Presentation(Status(ShellModeStatus.Resolve(false,false,false))).Warning,"misaligned request/status not treated as effective");
        Check(ShellModeSelector.Presentation(Status(ShellModeStatus.Resolve(false,false,false),link with {Bar=original with{MacMode=false}})).Text.Contains("Windows"),"confirmed Windows presentation");
        var wire=JsonSerializer.Serialize(fallbackReply);
        Check(JsonSerializer.Deserialize<Reply>(wire)?.ShellMode==fallback&&fallbackReply.Link!.Bar!.MacMode,"status metadata roundtrip preserves requested configuration");
        var legacy=wire.Replace("\"ShellMode\":"+JsonSerializer.Serialize(fallback),"\"UnknownField\":null");
        Check(JsonSerializer.Deserialize<Reply>(legacy)?.ShellMode==null,"legacy replies omitting mode status remain readable");
        int writes=0;
        var reply=ShellModeSelector.Change(20,true,(cmd,t,b)=>{if(cmd!="status")writes++;return Task.FromResult(fallbackReply);}).GetAwaiter().GetResult();
        Check(writes==0&&reply.Link!.Bar!.MacMode&&reply.ShellMode==fallback,"fallback doesn't silently clear requested preference or replay writes");
        Console.WriteLine("LIMIT: pure IPC/Hub text presentation fixture, no real Hub/IPC/profile/window.");
        Environment.ExitCode=all?0:6;
    }
}
