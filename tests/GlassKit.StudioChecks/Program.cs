using System.Collections.Immutable;
using GlassKit.Core;
using GlassKit.Core.Studio;

static class Program
{
    static int checks;
    static void Check(bool good,string label){
        if(!good)throw new InvalidOperationException(label);
        checks++;Console.WriteLine("PASS "+label);
    }
    static void Reject(Action action,string label){
        try{action();}catch(ArgumentException){Check(true,label);return;}
        Check(false,label);
    }
    static StudioState Add(StudioState s,StudioProfile p)=>s with{Profiles=s.Profiles.SetItem(p.Id,p)};
    static StudioState Assign(StudioState s,string id,string profile)=>s with{Assignments=s.Assignments.SetItem(id,profile)};
    static StudioProfile P(StudioState s,string key=StudioState.DefaultId)=>s.Profiles[key];
    static StudioState Mac(StudioState s,Func<StudioLayout,StudioLayout> edit,string key=StudioState.DefaultId)
    {
        var p=P(s,key);return Add(s,p with{MacOS=edit(p.MacOS)});
    }
    static StudioState Win(StudioState s,Func<StudioLayout,StudioLayout> edit,string key=StudioState.DefaultId)
    {
        var p=P(s,key);return Add(s,p with{Windows=edit(p.Windows)});
    }
    static StudioProfile NewProfile(string key="night")=>new(key,"Ночной профиль",
        StudioLayout.Default(StudioMode.Windows),
        StudioLayout.Default(StudioMode.MacOS) with{CenterHidden=["brightness"],WidgetWide=["weather","net","gpu"]});

    static void PreviewAndValidation()
    {
        var baseState=StudioState.Default;
        Check(baseState.IsValid,"Default profile satisfies both independent mode contracts");
        Check(StudioLayout.CenterIds.SequenceEqual(new[]{"network","bluetooth","quiet","night","brightness","volume","media"})&&
            StudioLayout.WidgetIds.SequenceEqual(WidgetOptions.Keys),"Real center and widget whitelist contract");
        var p=NewProfile();
        var state=Assign(Add(baseState,p),"desk-a",p.Id);
        var display=new StudioMonitor("desk-a","Ультраширокий",3440,1440,1.5);
        var other=new StudioMonitor("desk-b","Дополнительный",1920,1080,1);
        var win=state.Preview([display,other],"desk-a",StudioMode.Windows);
        var mac=state.Preview([display,other],"desk-a",StudioMode.MacOS);
        Check(win.Resolution==StudioResolution.Assigned&&win.ProfileId=="night"&&win.Layout.VisibleCenter.Contains("brightness")&&
            mac.Resolution==StudioResolution.Assigned&&mac.ProfileId=="night"&&!mac.Layout.VisibleCenter.Contains("brightness"),
            "Same monitor resolves assigned profile with separate Windows and Mac layouts");
        Check(state.Preview([display,other],"desk-b",StudioMode.MacOS).Resolution==StudioResolution.DefaultUnassigned,
            "Connected but unassigned monitor uses default");
        var unknown=state.Preview([other],"desk-a",StudioMode.MacOS);
        Check(unknown.ProfileId==StudioState.DefaultId&&unknown.Resolution==StudioResolution.DefaultUnknownMonitor&&
            state.Assignments.ContainsKey("desk-a"),"Disconnected monitor defaults without forgetting assignment");
        Check(state.Preview([display,display],"desk-a",StudioMode.MacOS).Resolution==StudioResolution.DefaultAmbiguousMonitor,
            "Duplicate stable identity never guessed");
        Check(state.Preview([new StudioMonitor(null,"Неопознанный",1920,1080,1)],null,StudioMode.Windows).ProfileId==StudioState.DefaultId,
            "Unknown device identity is never treated as another monitor");
        var badMode=Add(baseState,p with{MacOS=p.Windows});
        Check(!badMode.IsValid,"Mode mismatch invalid");
        Reject(()=>badMode.Preview([display],"desk-a",StudioMode.MacOS),"Mode mismatch rejected before preview");
        Reject(()=>StudioPlanner.Diff(new(baseState,badMode)),"Mode mismatch rejected before diff");
        Reject(()=>state.Preview([display],"desk-a",(StudioMode)77),"Invalid enum rejected");
        Reject(()=>state.Preview([display],"../bad",StudioMode.MacOS),"Invalid preview identity rejected");
        Check(!Assign(baseState,"desk-a","missing").IsValid,"Dangling assignment rejected");
        Check(!Add(baseState,NewProfile("../bad")).IsValid&&!StudioState.ValidId("UPPER")&&!StudioState.ValidId("a/b"),"Invalid IDs rejected");
        Check(!Add(baseState,p with{Name=" "}).IsValid&&!Add(baseState,p with{Name="Name\n"}).IsValid,"Invalid profile name rejected");
        Check(!Mac(baseState,l=>l with{CenterOrder=["network","network","quiet","night","brightness","volume","media"]}).IsValid,
            "Duplicate mandatory center order rejected");
        Check(!Mac(baseState,l=>l with{WidgetHidden=["fake"]}).IsValid&&!Mac(baseState,l=>l with{CenterHidden=default}).IsValid,
            "Unknown widget or default immutable array rejected");
        Check(!(baseState with{Profiles=baseState.Profiles.Remove(StudioState.DefaultId)}).IsValid,"Default cannot be removed");
        Reject(()=>state.Preview([display with{Scale=double.NaN}],"desk-a",StudioMode.Windows),"Malformed display geometry rejected");
        var widgets=new WidgetOptions{City="fixture",Point="55,83",Fahrenheit=true,Enabled=false,Adapter="GPU-0"};
        var draft=mac.Layout.PreviewWidgets(widgets);
        draft.Order[0]="tamper"; // only a returned preview adapter array, never a draft mutation
        Check(widgets.Order[0]=="weather"&&mac.Layout.WidgetOrder[0]=="weather"&&draft.City=="fixture"&&
            draft.Point=="55,83"&&draft.Fahrenheit&&!draft.Enabled&&draft.Adapter=="GPU-0",
            "Widget adapter copies layout arrays and preserves all non-layout provider settings");
    }

    sealed class LengthComparer:IEqualityComparer<string>{
        public bool Equals(string? a,string? b)=>a?.Length==b?.Length;
        public int GetHashCode(string value)=>value.Length;
    }
    sealed class AllValuesEqual<T>:IEqualityComparer<T>{
        public bool Equals(T? a,T? b)=>true;
        public int GetHashCode(T value)=>0;
    }
    static void ComparerGuards(){
        var standard=StudioState.Default;var legit=Assign(Add(standard,NewProfile()),"desk-a","night");
        var badAssignment=legit with{Assignments=ImmutableDictionary<string,string>.Empty.WithComparers(new LengthComparer()).Add("desk-a","night")};
        var different=new StudioMonitor("desk-b","Другой монитор",1920,1080,1);
        Check(badAssignment.Assignments.TryGetValue("desk-b",out var mistaken)&&mistaken=="night","Adversarial length comparator actually aliases the different ID");
        Check(!badAssignment.IsValid,"Reject custom monitor key comparer even with canonical-looking keys");
        Reject(()=>badAssignment.Preview([different],"desk-b",StudioMode.MacOS),"Comparator cannot redirect an exact verified monitor");
        var badProfiles=standard with{Profiles=ImmutableDictionary<string,StudioProfile>.Empty.WithComparers(new LengthComparer())
            .Add("notdflt",new StudioProfile("notdflt","Неверный профиль",StudioLayout.Default(StudioMode.Windows),StudioLayout.Default(StudioMode.MacOS)))};
        Check(badProfiles.Profiles.ContainsKey("default")&&!badProfiles.IsValid,"Alias cannot substitute mandatory default profile");
        Reject(()=>StudioPlanner.Diff(new(standard,badProfiles)),"Wrong profile comparator rejected before patch");
        var wrongAssignmentValue=legit with{Assignments=legit.Assignments.WithComparers(StringComparer.Ordinal,new AllValuesEqual<string>())};
        var wrongProfileValue=legit with{Profiles=legit.Profiles.WithComparers(StringComparer.Ordinal,new AllValuesEqual<StudioProfile>())};
        Check(!wrongAssignmentValue.IsValid&&!wrongProfileValue.IsValid,"Reject custom value comparers that can silently suppress field updates");
        Reject(()=>StudioPlanner.Diff(new(standard,wrongAssignmentValue)),"No custom dictionary semantics in plan");
    }
    static void FieldPlansAndUndo()
    {
        var baseline=StudioState.Default;var first=P(baseline);
        var wanted=Mac(baseline,m=>m with{CenterHidden=["night"],CenterOrder=[..m.CenterOrder.Reverse()]});
        var plan=StudioPlanner.Diff(new(baseline,wanted));
        Check(plan.Changes.Length==2&&plan.Changes.All(c=>c.Key.Mode==StudioMode.MacOS),"Diff contains only two changed Mac fields");
        Check(StudioPlanner.Diff(new(baseline,StudioState.Default)).Changes.IsEmpty,"Equal fresh arrays do not create phantom differences");

        var concurrent=Win(baseline,w=>w with{CenterHidden=["quiet"]});
        var applied=StudioPlanner.PreviewApply(concurrent,plan);
        Check(applied.Accepted&&applied.Undo is {IsUndo:true}&&P(applied.Preview).Windows.CenterHidden.SequenceEqual(new[]{"quiet"})&&
            P(applied.Preview).MacOS.CenterHidden.SequenceEqual(new[]{"night"})&&P(concurrent).MacOS.CenterHidden.IsEmpty,
            "Field-level preview preserves unrelated Windows edit and never mutates current");
        var undo=applied.Undo!;
        var later=Mac(applied.Preview,l=>l with{WidgetHidden=["disk","battery"]});
        var undone=StudioPlanner.PreviewUndo(later,undo);
        Check(undone.Accepted&&P(undone.Preview).MacOS.CenterHidden.IsEmpty&&P(undone.Preview).MacOS.CenterOrder.SequenceEqual(first.MacOS.CenterOrder)&&
            P(undone.Preview).MacOS.WidgetHidden.Contains("battery")&&P(undone.Preview).Windows.CenterHidden.Contains("quiet"),
            "Undo reverses only owned untouched fields, preserves later and other-mode changes");
        var conflictCurrent=Mac(baseline,m=>m with{CenterHidden=["brightness"]});
        var conflict=StudioPlanner.PreviewApply(conflictCurrent,plan);
        Check(!conflict.Accepted&&ReferenceEquals(conflict.Preview,conflictCurrent)&&conflict.Conflicts.Length==1&&
            conflict.Conflicts[0].Key?.Field==StudioField.CenterHidden&&conflict.Undo==null,
            "Field conflict rejects entire preview, including otherwise valid order edit");
        var tampered=Mac(applied.Preview,m=>m with{CenterHidden=["media"]});
        var undoConflict=StudioPlanner.PreviewUndo(tampered,undo);
        Check(!undoConflict.Accepted&&ReferenceEquals(undoConflict.Preview,tampered)&&
            undoConflict.Conflicts[0].Key?.Field==StudioField.CenterHidden,
            "Undo fails closed when any touched field was changed later");
        Check(!StudioPlanner.PreviewUndo(undone.Preview,undo).Accepted,"Already-undone fields no longer match expected after and are not overwritten");

        // Match same requested value independently: not owned by this apply.
        var existing=Mac(baseline,l=>l with{CenterOrder=[..l.CenterOrder.Reverse()]});
        var partial=StudioPlanner.PreviewApply(existing,plan);
        Check(partial.Accepted&&partial.Undo?.Changes.Length==1&&partial.Undo.Changes[0].Key.Field==StudioField.CenterHidden,
            "Forward idempotent externally matching edit excluded from Undo");
        var partialUndo=StudioPlanner.PreviewUndo(partial.Preview,partial.Undo!);
        Check(partialUndo.Accepted&&P(partialUndo.Preview).MacOS.CenterOrder.SequenceEqual(P(existing).MacOS.CenterOrder),
            "Undo preserves idempotent concurrent order");
        Reject(()=>StudioPlanner.PreviewUndo(baseline,plan),"Forward plan cannot be misused as Undo");
        Reject(()=>StudioPlanner.PreviewApply(applied.Preview,undo),"Undo plan cannot be misused as forward");
    }

    static void ProfilePresenceAndAssignment()
    {
        var baseline=StudioState.Default;var draft=Assign(Add(baseline,NewProfile()),"desk-a","night");
        var plan=StudioPlanner.Diff(new(baseline,draft));
        var apply=StudioPlanner.PreviewApply(baseline,plan);
        Check(apply.Accepted&&apply.Preview.Profiles.ContainsKey("night")&&apply.Preview.Assignments["desk-a"]=="night","Profile creation and assignment preview together");
        var idem=StudioPlanner.PreviewApply(Assign(Add(baseline,NewProfile()),"desk-a","night"),plan);
        Check(idem.Accepted&&idem.Undo?.Changes.Length==0,"Equal independently created profile idempotent; no ownership");
        var undo=StudioPlanner.PreviewUndo(apply.Preview,apply.Undo!);
        Check(undo.Accepted&&!undo.Preview.Profiles.ContainsKey("night")&&!undo.Preview.Assignments.ContainsKey("desk-a"),"Atomic profile creation Undo and assignment removal");
        var remove=StudioPlanner.Diff(new(draft,baseline));
        var ext=Assign(draft,"desk-b","night"); // concurrent newly assigned display
        var removeConflict=StudioPlanner.PreviewApply(ext,remove);
        Check(!removeConflict.Accepted&&ReferenceEquals(removeConflict.Preview,ext)&&removeConflict.Conflicts[0].Key==null,
            "Removal would leave a concurrent assignment dangling: reject whole preview");
        var modified=Mac(apply.Preview,l=>l with{CenterHidden=["night"]},"night");
        var presenceConflict=StudioPlanner.PreviewUndo(modified,apply.Undo!);
        Check(!presenceConflict.Accepted&&ReferenceEquals(presenceConflict.Preview,modified),
            "Undo of profile creation cannot remove a profile edited later");
    }

    static void Main(){
        PreviewAndValidation();ComparerGuards();FieldPlansAndUndo();ProfilePresenceAndAssignment();
        Console.WriteLine($"PASS {checks} Studio deterministic checks; pure memory, no settings/files/registry changes.");
    }
}
