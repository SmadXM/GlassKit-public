using System.Collections.Immutable;

namespace GlassKit.Core.Studio;

public enum StudioField { Profile, Name, CenterOrder, CenterHidden, WidgetOrder, WidgetHidden, WidgetWide, Assignment }
public sealed record StudioFieldKey(string Id,StudioField Field,StudioMode? Mode=null);
public sealed record StudioValue(string? Text=null,ImmutableArray<string> Items=default,StudioProfile? Profile=null);
public sealed record StudioChange(StudioFieldKey Key,StudioValue? Before,StudioValue? After);
public sealed record StudioConflict(StudioFieldKey? Key,string Reason);

// Only a planner-generated object can be executed. This is purely an in-memory
// preview of an intended typed patch, not a settings transaction or live apply.
public sealed class StudioPlan
{
    internal StudioPlan(ImmutableArray<StudioChange> changes,bool undo){Changes=changes;IsUndo=undo;}
    public ImmutableArray<StudioChange> Changes {get;}
    public bool IsUndo {get;}
}
public sealed record StudioOutcome(bool Accepted,StudioState Preview,ImmutableArray<StudioConflict> Conflicts,
    StudioPlan? Undo);

public static class StudioPlanner
{
    static bool SameLayout(StudioLayout a,StudioLayout b)=>a.Mode==b.Mode&&
        SameItems(a.CenterOrder,b.CenterOrder)&&SameItems(a.CenterHidden,b.CenterHidden)&&
        SameItems(a.WidgetOrder,b.WidgetOrder)&&SameItems(a.WidgetHidden,b.WidgetHidden)&&SameItems(a.WidgetWide,b.WidgetWide);
    static bool SameProfile(StudioProfile? a,StudioProfile? b)=>ReferenceEquals(a,b)||
        a is not null&&b is not null&&a.Id==b.Id&&a.Name==b.Name&&SameLayout(a.Windows,b.Windows)&&SameLayout(a.MacOS,b.MacOS);
    static bool SameItems(ImmutableArray<string> a,ImmutableArray<string> b)=>a.IsDefault==b.IsDefault&&
        (a.IsDefault||a.SequenceEqual(b,StringComparer.Ordinal));
    static bool Same(StudioValue? a,StudioValue? b)=>ReferenceEquals(a,b)||
        a is not null&&b is not null&&a.Text==b.Text&&SameItems(a.Items,b.Items)&&SameProfile(a.Profile,b.Profile);

    static void Check(StudioState state){
        ArgumentNullException.ThrowIfNull(state);
        if(!state.IsValid)throw new ArgumentException("Malformed Studio profile state.");
    }
    static StudioValue Items(ImmutableArray<string> array)=>new(Items:array);
    static StudioValue? Text(string? text)=>text is null?null:new(Text:text);
    static StudioValue? Profile(StudioProfile? profile)=>profile is null?null:new(Profile:profile);
    static readonly StudioField[] LayoutFields=[StudioField.CenterOrder,StudioField.CenterHidden,
        StudioField.WidgetOrder,StudioField.WidgetHidden,StudioField.WidgetWide];

    static StudioValue LayoutValue(StudioLayout l,StudioField f)=>f switch{
        StudioField.CenterOrder=>Items(l.CenterOrder),StudioField.CenterHidden=>Items(l.CenterHidden),
        StudioField.WidgetOrder=>Items(l.WidgetOrder),StudioField.WidgetHidden=>Items(l.WidgetHidden),
        StudioField.WidgetWide=>Items(l.WidgetWide),_=>throw new ArgumentException("Not a layout field.")};

    public static StudioPlan Diff(StudioDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);Check(draft.Original);Check(draft.Requested);
        var a=draft.Original;var b=draft.Requested;
        var changes=ImmutableArray.CreateBuilder<StudioChange>();
        void Add(StudioFieldKey key,StudioValue? before,StudioValue? after)
        {
            if(!Same(before,after))changes.Add(new(key,before,after));
        }
        foreach(string id in a.Profiles.Keys.Union(b.Profiles.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal)){
            a.Profiles.TryGetValue(id,out var first);b.Profiles.TryGetValue(id,out var second);
            // Profile creation/removal is atomic. Existing profiles are diffed
            // by each layout field; arrays are atomic like SettingsTransaction.
            if(first is null||second is null){Add(new(id,StudioField.Profile),Profile(first),Profile(second));continue;}
            Add(new(id,StudioField.Name),Text(first.Name),Text(second.Name));
            foreach(var mode in Enum.GetValues<StudioMode>())
                foreach(var field in LayoutFields)
                    Add(new(id,field,mode),LayoutValue(first.For(mode),field),LayoutValue(second.For(mode),field));
        }
        foreach(string id in a.Assignments.Keys.Union(b.Assignments.Keys,StringComparer.Ordinal).Order(StringComparer.Ordinal)){
            a.Assignments.TryGetValue(id,out var first);b.Assignments.TryGetValue(id,out var second);
            Add(new(id,StudioField.Assignment),Text(first),Text(second));
        }
        return new(changes.ToImmutable(),false);
    }

    static StudioValue? Read(StudioState s,StudioFieldKey key)
    {
        if(key.Field==StudioField.Assignment)return Text(s.Assignments.GetValueOrDefault(key.Id));
        if(!s.Profiles.TryGetValue(key.Id,out var p))return null;
        if(key.Field==StudioField.Profile)return Profile(p);
        if(key.Field==StudioField.Name)return Text(p.Name);
        return LayoutValue(p.For(key.Mode!.Value),key.Field);
    }
    static StudioLayout SetLayout(StudioLayout l,StudioField field,ImmutableArray<string> value)=>field switch{
        StudioField.CenterOrder=>l with{CenterOrder=value},StudioField.CenterHidden=>l with{CenterHidden=value},
        StudioField.WidgetOrder=>l with{WidgetOrder=value},StudioField.WidgetHidden=>l with{WidgetHidden=value},
        StudioField.WidgetWide=>l with{WidgetWide=value},_=>throw new ArgumentException("Not a layout field.")};

    static StudioState Write(StudioState state,StudioFieldKey key,StudioValue? value)
    {
        if(key.Field==StudioField.Assignment)return state with{Assignments=value==null?
            state.Assignments.Remove(key.Id):state.Assignments.SetItem(key.Id,value.Text!)};
        if(key.Field==StudioField.Profile)return state with{Profiles=value==null?
            state.Profiles.Remove(key.Id):state.Profiles.SetItem(key.Id,value.Profile!)};
        var p=state.Profiles[key.Id];
        if(key.Field==StudioField.Name)p=p with{Name=value!.Text!};
        else{
            var changed=SetLayout(p.For(key.Mode!.Value),key.Field,value!.Items);
            p=key.Mode==StudioMode.Windows?p with{Windows=changed}:p with{MacOS=changed};
        }
        return state with{Profiles=state.Profiles.SetItem(key.Id,p)};
    }

    public static StudioOutcome PreviewApply(StudioState current,StudioPlan plan)
    {
        Check(current);ArgumentNullException.ThrowIfNull(plan);
        if(plan.IsUndo)throw new ArgumentException("Use PreviewUndo for an undo plan.");
        return Execute(current,plan);
    }
    public static StudioOutcome PreviewUndo(StudioState current,StudioPlan reversal)
    {
        Check(current);ArgumentNullException.ThrowIfNull(reversal);
        if(!reversal.IsUndo)throw new ArgumentException("Use PreviewApply for a forward plan.");
        return Execute(current,reversal);
    }

    static StudioOutcome Execute(StudioState current,StudioPlan plan)
    {
        var changed=ImmutableArray.CreateBuilder<StudioChange>();
        var conflicts=ImmutableArray.CreateBuilder<StudioConflict>();
        foreach(var c in plan.Changes){
            var observed=Read(current,c.Key);
            if(Same(observed,c.Before)){changed.Add(c);continue;}
            // Forward idempotence: a matching concurrent edit is not owned by
            // this apply, hence must NOT be included in this apply's undo.
            if(!plan.IsUndo&&Same(observed,c.After))continue;
            conflicts.Add(new(c.Key,plan.IsUndo?"Undo expected the exact applied value.":"Field changed since the draft was opened."));
        }
        // All-or-nothing preview: do not leave partial speculative edits.
        if(conflicts.Count!=0)return new(false,current,conflicts.ToImmutable(),null);
        var next=current;
        foreach(var c in changed)next=Write(next,c.Key,c.After);
        if(!next.IsValid)return new(false,current,[new StudioConflict(null,"Result violates profile/assignment constraints.")],null);
        // Only fields actually changed by this preview are eligible for Undo.
        // Reverse order keeps dependent profile creation/removal auditable.
        var inverse=changed.ToImmutable().Reverse().Select(c=>new StudioChange(c.Key,c.After,c.Before)).ToImmutableArray();
        return new(true,next,[],plan.IsUndo?null:new StudioPlan(inverse,true));
    }
}
