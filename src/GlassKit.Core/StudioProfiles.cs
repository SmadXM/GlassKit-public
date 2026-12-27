using System.Collections.Immutable;

namespace GlassKit.Core.Studio;

// Draft-only domain: no IO, IPC, registry access, module control or live layout routing.
public enum StudioMode { Windows, MacOS }
public enum StudioResolution { Assigned, DefaultUnassigned, DefaultUnknownMonitor, DefaultAmbiguousMonitor }

public sealed record StudioLayout(StudioMode Mode, ImmutableArray<string> CenterOrder,
    ImmutableArray<string> CenterHidden, ImmutableArray<string> WidgetOrder,
    ImmutableArray<string> WidgetHidden, ImmutableArray<string> WidgetWide)
{
    // CenterOptions (CenterLink.cs) is an internal linked type. Mirror its
    // stable v1 whitelist here; WidgetOptions is an actual Core contract.
    public static ImmutableArray<string> CenterIds { get; } =
        ["network","bluetooth","quiet","night","brightness","volume","media"];
    public static ImmutableArray<string> WidgetIds { get; } = [.. WidgetOptions.Keys];

    public static StudioLayout Default(StudioMode mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentException("Invalid shell mode.");
        var widget=new WidgetOptions();
        return new(mode,CenterIds,[],[..widget.Order],[..widget.Hidden],[..widget.Wide]);
    }

    internal static bool ValidArray(ImmutableArray<string> values,ImmutableArray<string> allowed,bool complete)
    {
        if(values.IsDefault||values.Length>allowed.Length||(complete&&values.Length!=allowed.Length))return false;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return values.All(v=>v is not null&&allowed.Contains(v,StringComparer.Ordinal)&&seen.Add(v));
    }
    public bool IsValid=>Enum.IsDefined(Mode)&&ValidArray(CenterOrder,CenterIds,true)&&
        ValidArray(CenterHidden,CenterIds,false)&&ValidArray(WidgetOrder,WidgetIds,true)&&
        ValidArray(WidgetHidden,WidgetIds,false)&&ValidArray(WidgetWide,WidgetIds,false);

    public ImmutableArray<string> VisibleCenter=>[..CenterOrder.Where(k=>!CenterHidden.Contains(k,StringComparer.Ordinal))];
    public ImmutableArray<string> VisibleWidgets=>[..WidgetOrder.Where(k=>!WidgetHidden.Contains(k,StringComparer.Ordinal))];
    public WidgetOptions PreviewWidgets(WidgetOptions baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        if(!IsValid||baseline.Version!=1)throw new ArgumentException("Invalid widget/layout contract.");
        // Fresh arrays: no mutation of live model or existing provider fields.
        return baseline with{Order=[..WidgetOrder],Hidden=[..WidgetHidden],Wide=[..WidgetWide]};
    }
}

public sealed record StudioProfile(string Id,string Name,StudioLayout Windows,StudioLayout MacOS)
{
    public StudioLayout For(StudioMode mode)=>mode switch{
        StudioMode.Windows=>Windows,StudioMode.MacOS=>MacOS,_=>throw new ArgumentException("Invalid shell mode.")};
    internal static StudioProfile Default=>new("default","По умолчанию",StudioLayout.Default(StudioMode.Windows),StudioLayout.Default(StudioMode.MacOS));
}

public sealed record StudioState(ImmutableDictionary<string,StudioProfile> Profiles,
    ImmutableDictionary<string,string> Assignments)
{
    public const string DefaultId="default";
    public static StudioState Default=>new(
        ImmutableDictionary<string,StudioProfile>.Empty.WithComparers(StringComparer.Ordinal).Add(DefaultId,StudioProfile.Default),
        ImmutableDictionary<string,string>.Empty.WithComparers(StringComparer.Ordinal));

    // IDs are canonical opaque local identities, never file paths or OS display names.
    public static bool ValidId(string? value)=>value is {Length:>=1 and <=64}&&
        value.All(c=>c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.')&&
        value[0] is >= 'a' and <= 'z' or >= '0' and <= '9';
    internal static bool ValidName(string? value)=>value is {Length:>=1 and <=64}&&value.Trim()==value&&
        value.All(c=>!char.IsControl(c))&&!string.IsNullOrWhiteSpace(value);

    public bool IsValid
    {
        get{
            if(Profiles is null||Assignments is null||Profiles.Count is <1 or >64||Assignments.Count>64||
                // Arbitrary dictionary comparers are executable policy: aliases
                // could redirect a verified monitor or suppress a SetItem.
                // Accept canonical ordinal keys and default value semantics only.
                !ReferenceEquals(Profiles.KeyComparer,StringComparer.Ordinal)||
                !ReferenceEquals(Assignments.KeyComparer,StringComparer.Ordinal)||
                !ReferenceEquals(Profiles.ValueComparer,EqualityComparer<StudioProfile>.Default)||
                !ReferenceEquals(Assignments.ValueComparer,EqualityComparer<string>.Default)||
                !Profiles.ContainsKey(DefaultId))return false;
            foreach(var (id,p) in Profiles){
                if(!ValidId(id)||p is null||p.Id!=id||!ValidName(p.Name)||
                    p.Windows is not {IsValid:true,Mode:StudioMode.Windows}||p.MacOS is not {IsValid:true,Mode:StudioMode.MacOS})return false;
            }
            return Assignments.All(a=>ValidId(a.Key)&&ValidId(a.Value)&&Profiles.ContainsKey(a.Value));
        }
    }

    // Preview only: assignments for disconnected monitors stay in the draft
    // but do not get silently applied to an unknown/duplicated identity.
    public StudioPreview Preview(ImmutableArray<StudioMonitor> connected,string? monitorId,StudioMode mode)
    {
        if(!IsValid||!Enum.IsDefined(mode)||(monitorId is not null&&!ValidId(monitorId))||
            connected.IsDefault||connected.Length>64||connected.Any(m=>m is null||!m.IsValid))
            throw new ArgumentException("Invalid Studio preview.");
        int matches=monitorId is not null?connected.Count(m=>m.StableId==monitorId):0;
        var resolution=matches==0?StudioResolution.DefaultUnknownMonitor:
            matches>1?StudioResolution.DefaultAmbiguousMonitor:StudioResolution.DefaultUnassigned;
        string profileId=DefaultId;
        if(matches==1&&Assignments.TryGetValue(monitorId!,out var assigned)){
            profileId=assigned;resolution=StudioResolution.Assigned;
        }
        var profile=Profiles[profileId];
        return new(monitorId,mode,profile.Id,profile.Name,resolution,profile.For(mode));
    }
}

// StableId=null is a display with no verified persistent identity. A monitor
// provider may supply a canonical ID later; raw Device strings are not IDs.
public sealed record StudioMonitor(string? StableId,string DisplayLabel,int Width,int Height,double Scale)
{
    public bool IsValid=>(StableId is null||StudioState.ValidId(StableId))&&
        StudioState.ValidName(DisplayLabel)&&Width is >0 and <=16384&&Height is >0 and <=16384&&
        double.IsFinite(Scale)&&Scale is >=.5 and <=5;
}
public sealed record StudioPreview(string? MonitorId,StudioMode Mode,string ProfileId,string ProfileName,
    StudioResolution Resolution,StudioLayout Layout);
public sealed record StudioDraft(StudioState Original,StudioState Requested);
