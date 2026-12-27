using GlassKit.Core;
using GlassKit.Core.Studio;

static class Program
{
    static int checks;
    static void Check(bool ok,string label){if(!ok)throw new InvalidOperationException(label);checks++;Console.WriteLine("PASS "+label);}
    static void Reject(Action action,string label){try{action();}catch(ArgumentException){Check(true,label);return;}Check(false,label);}
    static StudioState Profile(StudioProfile profile,bool assignment=true){
        var state=StudioState.Default with{Profiles=StudioState.Default.Profiles.SetItem(profile.Id,profile)};
        return assignment?state with{Assignments=state.Assignments.SetItem("manual-screen",profile.Id)}:state;
    }
    static StudioApplicabilityRow Row(StudioApplicability preview,StudioProjectionTarget target,StudioProjectionField field)=>
        preview.Rows.Single(x=>x.Target==target&&x.Field==field);
    static int Main(){
        var widgets=new WidgetOptions{Enabled=false,City="Synthetic",Point="10,20",Fahrenheit=true,Drive="X:",
            Order=[..WidgetOptions.Keys],Hidden=["disk"],Wide=["weather","net"]};
        var snapshot=new StudioSettingsSnapshot(
            new StudioCenterSnapshot(2,new(1,StudioLayout.CenterIds,[]),new(1,StudioLayout.CenterIds,["night"])),
            StudioWidgetSnapshot.FromWidgetOptions(widgets));
        // Snapshot copies mutable actual WidgetOptions arrays instead of
        // retaining alias to a settings model. No real settings Load or Save.
        widgets.Order[0]="tamper";widgets.Wide[0]="tamper";
        Check(snapshot.Widgets.Order[0]=="weather"&&snapshot.Widgets.Wide[0]=="weather","Immutable copy of actual WidgetOptions arrays");
        var windows=StudioLayout.Default(StudioMode.Windows) with{
            CenterHidden=["volume"],CenterOrder=["network","bluetooth","quiet","night","brightness","media","volume"],
            WidgetHidden=["weather","disk"],WidgetWide=["net","weather"]};
        var mac=StudioLayout.Default(StudioMode.MacOS) with{CenterHidden=["brightness"],WidgetHidden=["disk","weather"],WidgetWide=["weather","net"]};
        var profile=new StudioProfile("night","Night",windows,mac);
        var state=Profile(profile);
        var preview=StudioApplicabilityAdapter.Preview(snapshot,state,"night");
        Check(preview.IsSynthetic&&!preview.AppliesSettings&&preview.ProfileId=="night","Explicit synthetic preview; no applied status");
        Check(preview.Rows.Length==7&&preview.Rows.Select(r=>(r.Target,r.Field)).Distinct().Count()==7,"Only seven actual layout fields");
        Check(Row(preview,StudioProjectionTarget.CenterWindows,StudioProjectionField.Order).Status==StudioProjectionStatus.WouldChange&&
            Row(preview,StudioProjectionTarget.CenterWindows,StudioProjectionField.Order).RepresentableValue.SequenceEqual(windows.CenterOrder),
            "Windows center order maps exactly");
        Check(Row(preview,StudioProjectionTarget.CenterMacOS,StudioProjectionField.Order).Status==StudioProjectionStatus.AlreadyMatches,
            "Mac center order independent");
        Check(Row(preview,StudioProjectionTarget.CenterWindows,StudioProjectionField.Hidden).RepresentableValue.SequenceEqual(windows.CenterHidden)&&
            Row(preview,StudioProjectionTarget.CenterMacOS,StudioProjectionField.Hidden).RepresentableValue.SequenceEqual(mac.CenterHidden),
            "Independent center visibility both modes");
        var hidden=Row(preview,StudioProjectionTarget.WidgetsGlobal,StudioProjectionField.Hidden);
        Check(hidden.Status==StudioProjectionStatus.WouldChange&&hidden.RepresentableValue.SequenceEqual(snapshot.Widgets.Hidden.Concat(["weather"]))&&
            hidden.WindowsRequested.SequenceEqual(windows.WidgetHidden)&&hidden.MacOSRequested.SequenceEqual(mac.WidgetHidden),
            "Semantically agreeing global widget visibility maps once; preserve existing order where possible");
        var wide=Row(preview,StudioProjectionTarget.WidgetsGlobal,StudioProjectionField.Wide);
        Check(wide.Status==StudioProjectionStatus.AlreadyMatches&&wide.RepresentableValue.SequenceEqual(snapshot.Widgets.Wide),"Set-equivalent widget width keeps current bytes/order");
        Check(preview.LayoutFieldsRepresentable&&preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.ManualMonitorAssignment&&c.Count==1)&&
            preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.WidgetsDisabled),"Manual monitor unsupported and module disabled caveats remain even if layout fields map");
        Check(preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.GlobalShellMode)&&
            preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.WidgetProviderSettings)&&
            preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.DockAndAppearance)&&
            preview.Caveats.Any(c=>c.Kind==StudioProjectionCaveat.NoOsOperations),"Nonencoded and unsupported controls explicitly disclosed");
        var divergent=Profile(profile with{MacOS=mac with{WidgetHidden=["disk"],WidgetOrder=["cpu","weather","gpu","ram","vram","net","disk","battery"],WidgetWide=["gpu"]}});
        var blocked=StudioApplicabilityAdapter.Preview(snapshot,divergent,"night");
        Check(!blocked.LayoutFieldsRepresentable&&blocked.Rows.Count(r=>r.Status==StudioProjectionStatus.BlockedSharedField)==3,"Three shared widget mode mismatches are blocked independently");
        foreach(var row in blocked.Rows.Where(r=>r.Status==StudioProjectionStatus.BlockedSharedField))
            Check(row.RepresentableValue.IsDefault&&!row.WindowsRequested.IsDefault&&!row.MacOSRequested.IsDefault&&
                row.Reason.Contains("global",StringComparison.OrdinalIgnoreCase),"Blocked field has no selected-mode fallback value; both requests visible");
        Check(Row(blocked,StudioProjectionTarget.CenterWindows,StudioProjectionField.Hidden).Status==StudioProjectionStatus.WouldChange,
            "Representability of known center field not falsely erased by global conflict");
        var defaults=StudioState.Default;
        var defaultsSnapshot=new StudioSettingsSnapshot(new(2,new(1,StudioLayout.CenterIds,[]),new(1,StudioLayout.CenterIds,[])),
            StudioWidgetSnapshot.FromWidgetOptions(new WidgetOptions()));
        Check(StudioApplicabilityAdapter.Preview(defaultsSnapshot,defaults,"default").Rows.All(r=>r.Status==StudioProjectionStatus.AlreadyMatches),
            "Exact default baseline yields zero changes");
        var oneDivergent=Profile(profile with{MacOS=mac with{WidgetWide=["gpu"]}});
        var one=StudioApplicabilityAdapter.Preview(snapshot,oneDivergent,"night");
        Check(one.Rows.Count(r=>r.Status==StudioProjectionStatus.BlockedSharedField)==1&&Row(one,StudioProjectionTarget.WidgetsGlobal,StudioProjectionField.Hidden).Status==StudioProjectionStatus.WouldChange,
            "Divergence does not block unrelated known widget field");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot with{Center=snapshot.Center with{Version=3}},state,"night"),"Unverified center schema rejected");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot with{Center=snapshot.Center with{MacOS=snapshot.Center.MacOS with{Version=2}}},state,"night"),"Unverified nested center schema rejected");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot with{Widgets=snapshot.Widgets with{Order=["weather","weather"]}},state,"night"),"Duplicate/incomplete widget order rejected");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot with{Widgets=snapshot.Widgets with{Wide=["bogus"]}},state,"night"),"Unknown widget key rejected");
        Reject(()=>StudioWidgetSnapshot.FromWidgetOptions(new WidgetOptions{Version=2}),"Unknown actual widget version rejected");
        Reject(()=>StudioWidgetSnapshot.FromWidgetOptions(new WidgetOptions{Order=null!}),"Null actual widget array rejected");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot,state,"missing"),"Missing profile rejected");
        Reject(()=>StudioApplicabilityAdapter.Preview(snapshot,Profile(profile with{MacOS=windows}),"night"),"Mismatched profile mode rejected");
        Check(snapshot.Center.MacOS.Hidden.SequenceEqual(new[]{"night"})&&snapshot.Widgets.Hidden.SequenceEqual(new[]{"disk"})&&
            state.Profiles["night"].MacOS.CenterHidden.SequenceEqual(new[]{"brightness"})&&widgets.City=="Synthetic"&&widgets.Point=="10,20"&&widgets.Fahrenheit,
            "Preview does not mutate observed or requested state or unrelated provider values");
        Console.WriteLine($"PASS {checks} pure applicability checks, synthetic snapshots only.");
        return 0;
    }
}
