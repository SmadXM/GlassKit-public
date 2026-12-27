using System.Collections.Immutable;
using System.Globalization;

namespace GlassKit.Core.WorkspacePro;

// Pure value contracts. Opaque proofs are provided by a future verified local
// adapter; this policy does not discover files, processes, windows or desktops.
public enum WorkspaceShellMode { Windows, MacOS }
public enum WorkspaceWindowState { Normal=1, Minimized=2, Maximized=3 }
public readonly record struct WorkspaceRect(int L,int T,int R,int B)
{
    public bool IsValid=>L is >=-200000 and <=200000&&T is >=-200000 and <=200000&&
        R is >=-200000 and <=200000&&B is >=-200000 and <=200000&&
        (long)R-L is >0 and <=65536&&(long)B-T is >0 and <=65536;
    internal int Width=>R-L;
    internal int Height=>B-T;
    internal bool Near(WorkspaceRect other)=>Math.Abs((long)L-other.L)<=4&&Math.Abs((long)T-other.T)<=4&&
        Math.Abs((long)R-other.R)<=4&&Math.Abs((long)B-other.B)<=4;
}
internal static class WorkspaceContract
{
    internal static bool Id(string? value)=>value is {Length:>=1 and <=64}&&
        (value[0] is >= 'a' and <= 'z' or >= '0' and <= '9')&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');
    internal static bool Proof(string? value)=>value is {Length:64}&&value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static bool Text(string? value,int max)=>value is {Length:>0}&&value.Length<=max&&value.Trim()==value&&
        value.All(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=UnicodeCategory.Format);
    internal static bool Unique<T>(IEnumerable<T> values)=>values.Distinct().Count()==values.Count();
}
public sealed record WorkspaceMonitor(string Id,WorkspaceRect Work,bool Primary)
{
    public bool IsValid=>WorkspaceContract.Id(Id)&&Work.IsValid;
}
public sealed record WorkspacePlacement(string MonitorId,WorkspaceRect Work,WorkspaceRect Normal,
    WorkspaceWindowState State,bool RestoreMax=false)
{
    public bool IsValid=>WorkspaceContract.Id(MonitorId)&&Work.IsValid&&Normal.IsValid&&Enum.IsDefined(State)&&
        (!RestoreMax||State==WorkspaceWindowState.Minimized);
}
// Token zero describes a not-yet-marked eligible window. It needs a separately
// explicit capture before it can become a Move intent; HWND/PID are never persisted.
public sealed record WorkspaceWindowIdentity(long Hwnd,uint Pid,uint Thread,long Start,long Token,string AppProof,string WindowClass)
{
    public bool IsValid=>Hwnd>0&&Pid>0&&Thread>0&&Start>0&&Token>=0&&WorkspaceContract.Proof(AppProof)&&WorkspaceContract.Text(WindowClass,160);
}
public sealed record WorkspaceWindow(WorkspaceWindowIdentity Identity,WorkspacePlacement Layout,long Sequence)
{
    public bool IsValid=>Identity is {IsValid:true}&&Layout is {IsValid:true}&&Sequence>0;
}
public sealed record WorkspaceSlot(string Id,string AppProof,long? Token,WorkspacePlacement Saved,string? LaunchProof=null)
{
    public bool IsValid=>WorkspaceContract.Id(Id)&&WorkspaceContract.Proof(AppProof)&&(Token is null or >0)&&
        Saved is {IsValid:true}&&(LaunchProof==null||WorkspaceContract.Proof(LaunchProof));
}
// Studio references are opaque IDs only. They neither modify Studio draft nor
// request switching any shell mode. Existing Actions can select the chooser only.
public sealed record WorkspaceProProfile(string Id,string Name,ImmutableArray<WorkspaceSlot> Slots,
    string? WindowsStudio=null,string? MacStudio=null)
{
    public const int MaximumSlots=24;
    public bool IsValid=>WorkspaceContract.Id(Id)&&WorkspaceContract.Text(Name,48)&&!Slots.IsDefault&&Slots.Length is >=1 and <=MaximumSlots&&
        Slots.All(s=>s is {IsValid:true})&&WorkspaceContract.Unique(Slots.Select(s=>s.Id))&&
        WorkspaceContract.Unique(Slots.Where(s=>s.Token.HasValue).Select(s=>s.Token!.Value))&&
        (WindowsStudio==null||WorkspaceContract.Id(WindowsStudio))&&(MacStudio==null||WorkspaceContract.Id(MacStudio));
    internal bool Same(WorkspaceProProfile other)=>Id==other.Id&&Name==other.Name&&WindowsStudio==other.WindowsStudio&&MacStudio==other.MacStudio&&Slots.SequenceEqual(other.Slots);
}
public sealed record WorkspaceLaunchOffer(string AppProof,string LaunchProof)
{
    public bool IsValid=>WorkspaceContract.Proof(AppProof)&&WorkspaceContract.Proof(LaunchProof);
}
// Desktop is an opaque current-desktop generation from the owner, not a target
// desktop identifier. No API in this pure model can switch or move desktops.
public sealed record WorkspaceSnapshot(long Sequence,string Desktop,WorkspaceShellMode Mode,
    ImmutableArray<WorkspaceMonitor> Monitors,ImmutableArray<WorkspaceWindow> Windows,ImmutableArray<WorkspaceLaunchOffer> LaunchOffers)
{
    public const int MaximumWindows=128,MaximumMonitors=32,MaximumLaunchOffers=64;
    public bool IsValid=>Sequence>0&&WorkspaceContract.Id(Desktop)&&Enum.IsDefined(Mode)&&
        !Monitors.IsDefault&&Monitors.Length is >=1 and <=MaximumMonitors&&Monitors.All(m=>m is {IsValid:true})&&
        WorkspaceContract.Unique(Monitors.Select(m=>m.Id))&&Monitors.Count(m=>m.Primary)==1&&
        !Windows.IsDefault&&Windows.Length<=MaximumWindows&&Windows.All(w=>w is {IsValid:true}&&w.Sequence<=Sequence&&
            Monitors.Any(m=>m.Id==w.Layout.MonitorId&&m.Work==w.Layout.Work))&&WorkspaceContract.Unique(Windows.Select(w=>w.Identity.Hwnd))&&
        !LaunchOffers.IsDefault&&LaunchOffers.Length<=MaximumLaunchOffers&&LaunchOffers.All(o=>o is {IsValid:true});
    internal bool SameTopology(WorkspaceSnapshot other)=>Desktop==other.Desktop&&Mode==other.Mode&&
        Monitors.OrderBy(m=>m.Id,StringComparer.Ordinal).SequenceEqual(other.Monitors.OrderBy(m=>m.Id,StringComparer.Ordinal));
}
public sealed record WorkspaceBinding(string SlotId,WorkspaceWindowIdentity Identity)
{
    internal bool IsValid=>WorkspaceContract.Id(SlotId)&&Identity is {IsValid:true};
}
public sealed record WorkspaceRequest(bool AllowPrimaryFallback,ImmutableArray<WorkspaceBinding> Bindings,ImmutableArray<string> LaunchSlots)
{
    public static WorkspaceRequest Empty {get;}=new(false,[],[]);
    internal bool ValidFor(WorkspaceProProfile p)=>!Bindings.IsDefault&&!LaunchSlots.IsDefault&&Bindings.Length<=WorkspaceProProfile.MaximumSlots&&
        LaunchSlots.Length<=WorkspaceProProfile.MaximumSlots&&Bindings.All(b=>b is {IsValid:true}&&p.Slots.Any(s=>s.Id==b.SlotId))&&
        LaunchSlots.All(id=>WorkspaceContract.Id(id)&&p.Slots.Any(s=>s.Id==id))&&WorkspaceContract.Unique(Bindings.Select(b=>b.SlotId))&&
        WorkspaceContract.Unique(LaunchSlots)&&!Bindings.Any(binding=>LaunchSlots.Contains(binding.SlotId));
}
public static class WorkspaceGeometry
{
    public static bool TryTarget(WorkspacePlacement saved,IReadOnlyList<WorkspaceMonitor> monitors,bool allowPrimaryFallback,
        out WorkspacePlacement? target,out bool fallback)
    {
        target=null;fallback=false;
        if(saved is not {IsValid:true}||monitors==null||monitors.Count is <1 or >WorkspaceSnapshot.MaximumMonitors||
            monitors.Any(m=>m is not {IsValid:true})||!WorkspaceContract.Unique(monitors.Select(m=>m.Id))||monitors.Count(m=>m.Primary)!=1)return false;
        var screen=monitors.FirstOrDefault(m=>m.Id==saved.MonitorId);
        if(screen==null){if(!allowPrimaryFallback)return false;screen=monitors.Single(m=>m.Primary);fallback=true;}
        var a=saved.Work;var b=screen.Work;var n=saved.Normal;
        static int Scale(long x,int to,int from)=>(int)Math.Clamp(Math.Round((double)x*to/from),-262144,262144);
        int left=b.L+Scale((long)n.L-a.L,b.Width,a.Width),top=b.T+Scale((long)n.T-a.T,b.Height,a.Height);
        int right=b.L+Scale((long)n.R-a.L,b.Width,a.Width),bottom=b.T+Scale((long)n.B-a.T,b.Height,a.Height);
        int width=Math.Clamp(right-left,1,b.Width),height=Math.Clamp(bottom-top,1,b.Height);
        int x=Math.Clamp(left,b.L,b.R-width),y=Math.Clamp(top,b.T,b.B-height);
        target=new(screen.Id,b,new(x,y,x+width,y+height),saved.State,saved.RestoreMax);
        return target.IsValid;
    }
    public static bool Matches(WorkspacePlacement? a,WorkspacePlacement? b)=>a is {IsValid:true}&&b is {IsValid:true}&&
        a.MonitorId==b.MonitorId&&a.Work==b.Work&&a.State==b.State&&a.RestoreMax==b.RestoreMax&&a.Normal.Near(b.Normal);
}
