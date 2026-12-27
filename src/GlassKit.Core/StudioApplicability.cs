using System.Collections.Immutable;

namespace GlassKit.Core.Studio;

// The *supplied* snapshot is a typed synthetic representation of the current
// known settings contracts, not a loaded module or settings file. Center's
// internal linked types are CenterLayouts v2 / nested CenterOptions v1 (src/
// CenterLink.cs); Widgets are one global WidgetOptions v1 (src/GlassKit.Core/
// Widgets.cs). No filesystem, registry, IPC, monitor lookup or launch here.
public sealed record StudioCenterModeSnapshot(int Version,ImmutableArray<string> Order,ImmutableArray<string> Hidden)
{
    internal bool IsValid=>Version==1&&StudioLayout.ValidArray(Order,StudioLayout.CenterIds,true)&&
        StudioLayout.ValidArray(Hidden,StudioLayout.CenterIds,false);
}
public sealed record StudioCenterSnapshot(int Version,StudioCenterModeSnapshot Windows,StudioCenterModeSnapshot MacOS)
{
    internal bool IsValid=>Version==2&&Windows is {IsValid:true}&&MacOS is {IsValid:true};
}
public sealed record StudioWidgetSnapshot(int Version,bool Enabled,ImmutableArray<string> Order,
    ImmutableArray<string> Hidden,ImmutableArray<string> Wide)
{
    internal bool IsValid=>Version==1&&StudioLayout.ValidArray(Order,StudioLayout.WidgetIds,true)&&
        StudioLayout.ValidArray(Hidden,StudioLayout.WidgetIds,false)&&StudioLayout.ValidArray(Wide,StudioLayout.WidgetIds,false);

    // Copy only layout values and read-only module-enabled context from a
    // caller-supplied object. Do not retain mutable arrays/provider data,
    // call WidgetOptions.Load/Save, or normalize malformed settings.
    public static StudioWidgetSnapshot FromWidgetOptions(WidgetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if(options.Order is null||options.Hidden is null||options.Wide is null)
            throw new ArgumentException("Widget layout array is absent.");
        var snapshot=new StudioWidgetSnapshot(options.Version,options.Enabled,
            [..options.Order],[..options.Hidden],[..options.Wide]);
        if(!snapshot.IsValid)throw new ArgumentException("Unsupported or malformed widget snapshot.");
        return snapshot;
    }
}
public sealed record StudioSettingsSnapshot(StudioCenterSnapshot Center,StudioWidgetSnapshot Widgets)
{
    internal bool IsValid=>Center is {IsValid:true}&&Widgets is {IsValid:true};
}

public enum StudioApplicabilityOrigin { Sample, ObservedSettings }
public enum StudioProjectionTarget { CenterWindows, CenterMacOS, WidgetsGlobal }
public enum StudioProjectionField { Order, Hidden, Wide }
public enum StudioProjectionStatus { AlreadyMatches, WouldChange, BlockedSharedField }
public enum StudioProjectionCaveat
{
    ManualMonitorAssignment, WidgetsDisabled, GlobalShellMode, WidgetProviderSettings, DockAndAppearance, NoOsOperations
}

// For center rows only the corresponding requested mode array is present;
// default ImmutableArray means not applicable. For global widget rows BOTH
// requested values are present. RepresentableValue is absent for blocked rows;
// this is never an executable settings transaction or a selected-mode fallback.
public sealed record StudioApplicabilityRow(StudioProjectionTarget Target,StudioProjectionField Field,
    StudioProjectionStatus Status,ImmutableArray<string> Current,ImmutableArray<string> WindowsRequested,
    ImmutableArray<string> MacOSRequested,ImmutableArray<string> RepresentableValue,string Reason);
public sealed record StudioApplicabilityNotice(StudioProjectionCaveat Kind,string Reason,int Count=0);
public sealed record StudioApplicability(string ProfileId,ImmutableArray<StudioApplicabilityRow> Rows,
    ImmutableArray<StudioApplicabilityNotice> Caveats,StudioApplicabilityOrigin Origin=StudioApplicabilityOrigin.Sample)
{
    public bool IsSynthetic=>Origin==StudioApplicabilityOrigin.Sample;
    public bool AppliesSettings=>false;
    // Means these seven layout fields can express the requested *semantics* in
    // known schemas. Does NOT signify a real monitor binding, OS effect, active
    // mode, running module, current live snapshot, or permission to write.
    public bool LayoutFieldsRepresentable=>Rows.All(r=>r.Status!=StudioProjectionStatus.BlockedSharedField);
}

public static class StudioApplicabilityAdapter
{
    static bool Equal(StudioProjectionField field,ImmutableArray<string> a,ImmutableArray<string> b)=>
        field==StudioProjectionField.Order?a.SequenceEqual(b,StringComparer.Ordinal):
        a.ToHashSet(StringComparer.Ordinal).SetEquals(b);

    // Hidden and Wide consumers use membership, not array order. Avoid a
    // meaningless array-order patch for equivalent sets. When changing a set,
    // keep the exact order of retained current keys and append only new keys
    // in the reviewed requested order.
    static ImmutableArray<string> CanonicalChange(StudioProjectionField field,ImmutableArray<string> current,ImmutableArray<string> requested)
    {
        if(field==StudioProjectionField.Order)return requested;
        return [..current.Where(k=>requested.Contains(k,StringComparer.Ordinal)),
            ..requested.Where(k=>!current.Contains(k,StringComparer.Ordinal))];
    }
    static StudioApplicabilityRow Center(StudioProjectionTarget target,StudioProjectionField field,
        ImmutableArray<string> current,ImmutableArray<string> requested)
    {
        bool same=Equal(field,current,requested);
        return new(target,field,same?StudioProjectionStatus.AlreadyMatches:StudioProjectionStatus.WouldChange,
            current,target==StudioProjectionTarget.CenterWindows?requested:default,
            target==StudioProjectionTarget.CenterMacOS?requested:default,
            same?current:CanonicalChange(field,current,requested),
            same?"Known mode-specific center layout already matches.":"Would change this mode's center layout only; not applied.");
    }
    static StudioApplicabilityRow Shared(StudioProjectionField field,ImmutableArray<string> current,
        ImmutableArray<string> windows,ImmutableArray<string> mac)
    {
        if(!Equal(field,windows,mac))
            return new(StudioProjectionTarget.WidgetsGlobal,field,StudioProjectionStatus.BlockedSharedField,
                current,windows,mac,default,"Widgets v1 stores one global field; Windows and macOS requests differ. No value selected.");
        bool same=Equal(field,current,windows);
        return new(StudioProjectionTarget.WidgetsGlobal,field,same?StudioProjectionStatus.AlreadyMatches:StudioProjectionStatus.WouldChange,
            current,windows,mac,same?current:CanonicalChange(field,current,windows),
            same?"Shared global widget field already matches both modes.":"Would change one shared global widget field for both modes; not applied.");
    }

    public static StudioApplicability Preview(StudioSettingsSnapshot synthetic,StudioState draft,string profileId)=>
        PreviewCore(synthetic,draft,profileId,StudioApplicabilityOrigin.Sample);
    public static StudioApplicability PreviewObserved(StudioObservedLayoutSnapshot observed,StudioState draft,string profileId){
        ArgumentNullException.ThrowIfNull(observed);
        return PreviewCore(observed.Values,draft,profileId,StudioApplicabilityOrigin.ObservedSettings);
    }
    static StudioApplicability PreviewCore(StudioSettingsSnapshot synthetic,StudioState draft,string profileId,StudioApplicabilityOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(synthetic);ArgumentNullException.ThrowIfNull(draft);
        // No permissive fallback or speculative normalization. A source
        // provider added later must attest exact schema + revision separately.
        if(!synthetic.IsValid||!draft.IsValid||!StudioState.ValidId(profileId)||!draft.Profiles.TryGetValue(profileId,out var p))
            throw new ArgumentException("Unsupported or malformed synthetic snapshot/profile.");
        var w=p.Windows;var m=p.MacOS;var c=synthetic.Center;var g=synthetic.Widgets;
        ImmutableArray<StudioApplicabilityRow> rows=[
            Center(StudioProjectionTarget.CenterWindows,StudioProjectionField.Order,c.Windows.Order,w.CenterOrder),
            Center(StudioProjectionTarget.CenterWindows,StudioProjectionField.Hidden,c.Windows.Hidden,w.CenterHidden),
            Center(StudioProjectionTarget.CenterMacOS,StudioProjectionField.Order,c.MacOS.Order,m.CenterOrder),
            Center(StudioProjectionTarget.CenterMacOS,StudioProjectionField.Hidden,c.MacOS.Hidden,m.CenterHidden),
            Shared(StudioProjectionField.Order,g.Order,w.WidgetOrder,m.WidgetOrder),
            Shared(StudioProjectionField.Hidden,g.Hidden,w.WidgetHidden,m.WidgetHidden),
            Shared(StudioProjectionField.Wide,g.Wide,w.WidgetWide,m.WidgetWide)];
        var notices=ImmutableArray.CreateBuilder<StudioApplicabilityNotice>();
        notices.Add(new(StudioProjectionCaveat.ManualMonitorAssignment,
            "Manual monitor labels are Studio preferences only; no verified persistent hardware binding exists.",
            draft.Assignments.Count(a=>a.Value==profileId)));
        if(!g.Enabled)notices.Add(new(StudioProjectionCaveat.WidgetsDisabled,
            "Snapshot has widgets disabled. Layout changes do not enable a module or guarantee visible widgets."));
        notices.Add(new(StudioProjectionCaveat.GlobalShellMode,
            "Global Windows/macOS shell mode is not represented by this profile and is unchanged."));
        notices.Add(new(StudioProjectionCaveat.WidgetProviderSettings,
            "Widget enablement, weather/provider coordinates, city, units, telemetry adapters and dock temperature are not layout fields."));
        notices.Add(new(StudioProjectionCaveat.DockAndAppearance,
            "Dock/bar geometry, icon scale, shell material/theme, hotkeys, notifications and startup are outside this profile contract."));
        notices.Add(new(StudioProjectionCaveat.NoOsOperations,
            (origin==StudioApplicabilityOrigin.Sample?"Preview of synthetic values only. ":"Read-only snapshot of two managed layout files; not live module state. ")+
            "No display, night light, audio, Bluetooth, app state or OS settings operation is supported here."));
        return new(profileId,rows,notices.ToImmutable(),origin);
    }
}
