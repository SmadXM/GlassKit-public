using System.Collections.Immutable;

namespace GlassKit.Core.WorkspacePro;

public enum WorkspaceRowStatus { Move, AlreadyPlaced, NeedsBinding, Missing, Ambiguous, Blocked, Launch }
public enum WorkspaceApplyStatus { Accepted, NothingToDo, Declined, Expired, Stale, Foreign }
public sealed record WorkspaceRow(string SlotId,string AppProof,WorkspaceRowStatus Status,bool Fallback,
    WorkspaceWindowIdentity? Window,WorkspacePlacement? Before,WorkspacePlacement? Target,long ObservedSequence,string? LaunchProof,string Reason)
{
    // A newer identical observation is allowed; ambiguity or new eligibility is not.
    internal bool SameOffer(WorkspaceRow other)=>SlotId==other.SlotId&&AppProof==other.AppProof&&Status==other.Status&&
        Fallback==other.Fallback&&Window==other.Window&&Before==other.Before&&Target==other.Target&&LaunchProof==other.LaunchProof&&Reason==other.Reason;
}
public sealed class WorkspacePlan
{
    internal WorkspacePlan(WorkspaceProProfile profile,WorkspaceSnapshot snapshot,WorkspaceRequest request,long createdAt,ImmutableArray<WorkspaceRow> rows)
    {Profile=profile;Snapshot=snapshot;Request=request;CreatedAt=createdAt;Rows=rows;}
    internal WorkspaceProProfile Profile{get;}
    internal WorkspaceSnapshot Snapshot{get;}
    internal WorkspaceRequest Request{get;}
    public long CreatedAt{get;}
    public ImmutableArray<WorkspaceRow> Rows{get;}
}
// Accepted intents have no executor, pathname or operating-system capability.
public sealed class WorkspaceMoveIntent
{
    internal WorkspaceMoveIntent(WorkspaceRow row){SlotId=row.SlotId;Window=row.Window!;Before=row.Before!;Target=row.Target!;ObservedSequence=row.ObservedSequence;}
    public string SlotId{get;}
    public WorkspaceWindowIdentity Window{get;}
    public WorkspacePlacement Before{get;}
    public WorkspacePlacement Target{get;}
    public long ObservedSequence{get;}
}
public sealed class WorkspaceLaunchIntent
{
    internal WorkspaceLaunchIntent(WorkspaceRow row){SlotId=row.SlotId;AppProof=row.AppProof;LaunchProof=row.LaunchProof!;}
    public string SlotId{get;}
    public string AppProof{get;}
    public string LaunchProof{get;}
    // A launch alone never places a window and has no undo/close operation.
}
public enum WorkspaceClaimStatus { Authorized, Foreign, OutOfOrder, Consumed, Stale, Expired, Halted, Busy }
// Proof from a future verified process-creation adapter, never a request-sent bit.
public sealed record WorkspaceLaunchEvidence(long Sequence,string AppProof,string LaunchProof,uint Pid,long Start);
public sealed class WorkspaceApply
{
    readonly WorkspaceSnapshot? baseline;
    readonly WorkspaceProProfile? profile;
    readonly long expiresAt;
    readonly object gate=new();
    readonly HashSet<WorkspaceMoveIntent> claimedMoves=[];
    readonly HashSet<WorkspaceLaunchIntent> claimedLaunches=[];
    readonly HashSet<(uint Pid,long Start)> confirmedProcesses=[];
    int journalIssued,nextMove,nextLaunch;
    bool halted;
    long clock,lastSequence,claimSnapshotSequence,claimWindowSequence;
    WorkspaceMoveIntent? activeMove;
    WorkspaceLaunchIntent? activeLaunch;
    internal WorkspaceApply(WorkspaceApplyStatus status,WorkspaceSnapshot? baseline=null,
        ImmutableArray<WorkspaceMoveIntent> moves=default,ImmutableArray<WorkspaceLaunchIntent> launches=default,
        WorkspaceProProfile? profile=null,long confirmedAt=0,long expiresAt=0)
    {
        Status=status;this.baseline=baseline;this.profile=profile;this.expiresAt=expiresAt;
        clock=confirmedAt;lastSequence=baseline?.Sequence??0;
        Moves=moves.IsDefault?[]:moves;Launches=launches.IsDefault?[]:launches;
    }
    public WorkspaceApplyStatus Status{get;}
    public ImmutableArray<WorkspaceMoveIntent> Moves{get;}
    public ImmutableArray<WorkspaceLaunchIntent> Launches{get;}
    public WorkspaceJournal CreateJournal(){
        if(Status!=WorkspaceApplyStatus.Accepted||baseline==null||Interlocked.Exchange(ref journalIssued,1)!=0)
            throw new InvalidOperationException("Accepted plan can own exactly one journal.");
        return new(this,baseline,Moves);
    }
    internal static WorkspaceWindow? Exact(WorkspaceSnapshot snapshot,WorkspaceWindowIdentity identity){
        if(identity.Token<=0)return null;
        var matches=snapshot.Windows.Where(w=>w.Identity.Token==identity.Token).Take(2).ToArray();
        return matches.Length==1&&matches[0].Identity==identity?matches[0]:null;
    }
    WorkspaceClaimStatus Current(WorkspaceProProfile observedProfile,WorkspaceSnapshot snapshot,long now){
        if(now<clock||now>=expiresAt){halted=true;return WorkspaceClaimStatus.Expired;}
        clock=now;
        if(profile==null||baseline==null||observedProfile is not {IsValid:true}||!profile.Same(observedProfile)||
            snapshot is not {IsValid:true}||snapshot.Sequence<lastSequence||!baseline.SameTopology(snapshot)){
            halted=true;return WorkspaceClaimStatus.Stale;
        }
        lastSequence=snapshot.Sequence;
        return WorkspaceClaimStatus.Authorized;
    }
    public WorkspaceClaimStatus ClaimMove(WorkspaceMoveIntent intent,WorkspaceProProfile observedProfile,WorkspaceSnapshot snapshot,long now){
        lock(gate){
            if(Status!=WorkspaceApplyStatus.Accepted||intent==null||!Moves.Any(m=>ReferenceEquals(m,intent)))return WorkspaceClaimStatus.Foreign;
            if(claimedMoves.Contains(intent))return WorkspaceClaimStatus.Consumed;
            if(halted)return WorkspaceClaimStatus.Halted;
            if(activeMove!=null||activeLaunch!=null)return WorkspaceClaimStatus.Busy;
            if(nextMove>=Moves.Length||!ReferenceEquals(Moves[nextMove],intent))return WorkspaceClaimStatus.OutOfOrder;
            var current=Current(observedProfile,snapshot,now);if(current!=WorkspaceClaimStatus.Authorized)return current;
            var window=Exact(snapshot,intent.Window);
            if(window==null||window.Sequence<intent.ObservedSequence||window.Layout!=intent.Before){halted=true;return WorkspaceClaimStatus.Stale;}
            claimedMoves.Add(intent);activeMove=intent;claimSnapshotSequence=snapshot.Sequence;claimWindowSequence=window.Sequence;
            return WorkspaceClaimStatus.Authorized;
        }
    }
    public WorkspaceClaimStatus ClaimLaunch(WorkspaceLaunchIntent intent,WorkspaceProProfile observedProfile,WorkspaceSnapshot snapshot,long now){
        lock(gate){
            if(Status!=WorkspaceApplyStatus.Accepted||intent==null||!Launches.Any(m=>ReferenceEquals(m,intent)))return WorkspaceClaimStatus.Foreign;
            if(claimedLaunches.Contains(intent))return WorkspaceClaimStatus.Consumed;
            if(halted)return WorkspaceClaimStatus.Halted;
            if(activeMove!=null||activeLaunch!=null)return WorkspaceClaimStatus.Busy;
            if(nextMove!=Moves.Length||nextLaunch>=Launches.Length||!ReferenceEquals(Launches[nextLaunch],intent))return WorkspaceClaimStatus.OutOfOrder;
            var current=Current(observedProfile,snapshot,now);if(current!=WorkspaceClaimStatus.Authorized)return current;
            var offers=snapshot.LaunchOffers.Where(o=>o.AppProof==intent.AppProof).Take(2).ToArray();
            if(snapshot.Windows.Any(w=>w.Identity.AppProof==intent.AppProof)||offers.Length!=1||offers[0].LaunchProof!=intent.LaunchProof){halted=true;return WorkspaceClaimStatus.Stale;}
            claimedLaunches.Add(intent);activeLaunch=intent;claimSnapshotSequence=snapshot.Sequence;
            return WorkspaceClaimStatus.Authorized;
        }
    }
    // Resolves only the one currently claimed move. An unknown outcome seals the
    // remainder, even if a different snapshot later resembles the desired layout.
    internal WorkspaceWindow? ResolveMove(WorkspaceMoveIntent intent,bool requestAccepted,WorkspaceSnapshot snapshot){
        lock(gate){
            if(intent==null||!ReferenceEquals(activeMove,intent))return null;
            activeMove=null;
            if(!requestAccepted||snapshot is not {IsValid:true}||snapshot.Sequence<=claimSnapshotSequence||snapshot.Sequence<lastSequence||
                baseline==null||!baseline.SameTopology(snapshot)){halted=true;return null;}
            lastSequence=snapshot.Sequence;
            var actual=Exact(snapshot,intent.Window);
            if(actual==null||actual.Sequence<=claimWindowSequence||!WorkspaceGeometry.Matches(actual.Layout,intent.Target)||
                WorkspaceGeometry.Matches(actual.Layout,intent.Before)){halted=true;return null;}
            nextMove++;return actual;
        }
    }
    public bool CompleteLaunch(WorkspaceLaunchIntent intent,WorkspaceLaunchEvidence? evidence){
        lock(gate){
            if(intent==null||!ReferenceEquals(activeLaunch,intent))return false;
            activeLaunch=null;
            if(evidence==null||evidence.Sequence<=claimSnapshotSequence||evidence.Sequence<lastSequence||
                evidence.AppProof!=intent.AppProof||evidence.LaunchProof!=intent.LaunchProof||evidence.Pid==0||evidence.Start<=0||
                !confirmedProcesses.Add((evidence.Pid,evidence.Start))){halted=true;return false;}
            lastSequence=evidence.Sequence;nextLaunch++;return true;
        }
    }
    // Cancel future claims without fabricating cancellation of an in-flight request.
    public void Stop(){lock(gate){halted=true;}}
    internal bool TrySealForUndo(out long observedSequence){
        lock(gate){
            observedSequence=lastSequence;
            if(activeMove!=null||activeLaunch!=null)return false;
            halted=true;return true;
        }
    }
}
public sealed class WorkspaceCoordinator
{
    public const long PreviewLifetimeMs=30_000;
    readonly object gate=new();
    WorkspacePlan? active;
    long clock=-1,lastSnapshotSequence;
    public WorkspacePlan Preview(WorkspaceProProfile profile,WorkspaceSnapshot snapshot,WorkspaceRequest request,long now)
    {
        if(profile is not {IsValid:true}||snapshot is not {IsValid:true}||request==null||!request.ValidFor(profile)||now<0||now>long.MaxValue-PreviewLifetimeMs)
            throw new ArgumentException("Invalid workspace preview contract.");
        lock(gate){
            if(now<clock||snapshot.Sequence<lastSnapshotSequence)throw new ArgumentException("Rewound workspace clock or observation.");
            clock=now;lastSnapshotSequence=snapshot.Sequence;
            return active=new(profile,snapshot,request,now,Rows(profile,snapshot,request));
        }
    }
    public WorkspaceApply Confirm(WorkspacePlan plan,WorkspaceProProfile profile,WorkspaceSnapshot snapshot,bool confirmed,long now)
    {
        lock(gate){
            if(plan==null||!ReferenceEquals(plan,active))return new(WorkspaceApplyStatus.Foreign);
            active=null;
            if(!confirmed)return new(WorkspaceApplyStatus.Declined);
            if(now<clock||now<plan.CreatedAt)return new(WorkspaceApplyStatus.Expired);
            clock=now;
            if(now>=plan.CreatedAt+PreviewLifetimeMs)return new(WorkspaceApplyStatus.Expired);
            if(snapshot is not {IsValid:true}||snapshot.Sequence<lastSnapshotSequence)return new(WorkspaceApplyStatus.Stale);
            lastSnapshotSequence=snapshot.Sequence;
            if(profile is not {IsValid:true}||!plan.Profile.Same(profile)||!plan.Request.ValidFor(profile)||!plan.Snapshot.SameTopology(snapshot))return new(WorkspaceApplyStatus.Stale);
            var current=Rows(profile,snapshot,plan.Request);
            if(current.Length!=plan.Rows.Length||!current.Zip(plan.Rows).All(pair=>pair.First.ObservedSequence>=pair.Second.ObservedSequence&&pair.First.SameOffer(pair.Second)))return new(WorkspaceApplyStatus.Stale);
            var moves=current.Where(r=>r.Status==WorkspaceRowStatus.Move).Select(r=>new WorkspaceMoveIntent(r)).ToImmutableArray();
            var launches=current.Where(r=>r.Status==WorkspaceRowStatus.Launch).Select(r=>new WorkspaceLaunchIntent(r)).ToImmutableArray();
            return moves.IsEmpty&&launches.IsEmpty?new(WorkspaceApplyStatus.NothingToDo):new(WorkspaceApplyStatus.Accepted,snapshot,moves,launches,profile,now,plan.CreatedAt+PreviewLifetimeMs);
        }
    }
    static ImmutableArray<WorkspaceRow> Rows(WorkspaceProProfile profile,WorkspaceSnapshot snapshot,WorkspaceRequest request)
    {
        WorkspaceRow Slot(WorkspaceSlot slot){
            bool mapped=WorkspaceGeometry.TryTarget(slot.Saved,snapshot.Monitors,request.AllowPrimaryFallback,out var target,out bool fallback);
            WorkspaceRow Row(WorkspaceRowStatus status,string reason,WorkspaceWindow? w=null,string? proof=null)=>
                new(slot.Id,slot.AppProof,status,fallback,w?.Identity,w?.Layout,target,w?.Sequence??0,proof,reason);
            if(!mapped)return Row(WorkspaceRowStatus.Blocked,"Monitor unavailable; explicit fallback required.");
            var token=slot.Token is long expectedToken?snapshot.Windows.Where(w=>w.Identity.Token==expectedToken).Take(2).ToArray():Array.Empty<WorkspaceWindow>();
            var binding=request.Bindings.SingleOrDefault(b=>b.SlotId==slot.Id);
            if(token.Length>1)return Row(WorkspaceRowStatus.Ambiguous,"Duplicate live window token.");
            WorkspaceWindow? selected=token.SingleOrDefault();
            if(selected!=null){
                if(selected.Identity.AppProof!=slot.AppProof||binding!=null&&binding.Identity!=selected.Identity)
                    return Row(WorkspaceRowStatus.Ambiguous,"Saved token belongs to another identity or conflicts with binding.");
            }else if(binding!=null){
                selected=snapshot.Windows.SingleOrDefault(w=>w.Identity==binding.Identity);
                if(selected==null||selected.Identity.AppProof!=slot.AppProof)
                    return Row(WorkspaceRowStatus.Blocked,"Explicit binding no longer identifies this app window.");
                if(selected.Identity.Token==0)return Row(WorkspaceRowStatus.NeedsBinding,"Explicit capture must mark this window before a move.");
                long selectedToken=selected.Identity.Token;
                if(snapshot.Windows.Count(w=>w.Identity.Token==selectedToken)!=1)
                    return Row(WorkspaceRowStatus.Ambiguous,"Bound window token is not unique.");
            }
            if(selected!=null)return WorkspaceGeometry.Matches(selected.Layout,target)?
                Row(WorkspaceRowStatus.AlreadyPlaced,"Window already matches the target.",selected):
                Row(WorkspaceRowStatus.Move,"Exact existing window would be moved.",selected);
            if(snapshot.Windows.Any(w=>w.Identity.AppProof==slot.AppProof))
                return Row(WorkspaceRowStatus.NeedsBinding,"Existing app windows require explicit exact binding.");
            if(!request.LaunchSlots.Contains(slot.Id))return Row(WorkspaceRowStatus.Missing,"No exact window; launch not requested.");
            if(slot.LaunchProof==null)return Row(WorkspaceRowStatus.Blocked,"Profile has no local launch grant.");
            var offered=snapshot.LaunchOffers.Where(o=>o.AppProof==slot.AppProof).Take(2).ToArray();
            if(offered.Length>1)return Row(WorkspaceRowStatus.Ambiguous,"Executable offer is not unique.");
            if(offered.Length!=1||offered[0].LaunchProof!=slot.LaunchProof)return Row(WorkspaceRowStatus.Blocked,"Exact executable proof unavailable or changed.");
            return Row(WorkspaceRowStatus.Launch,"Explicit launch only; placement requires a new observed window preview.",proof:slot.LaunchProof);
        }
        var rows=profile.Slots.Select(Slot).ToArray();
        // Do not allow first-wins behavior for an exact live HWND or duplicate
        // launch of a single missing app: all competing rows remain visible.
        var repeatedWindows=rows.Where(r=>r.Status is WorkspaceRowStatus.Move or WorkspaceRowStatus.AlreadyPlaced)
            .GroupBy(r=>r.Window!.Hwnd).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var repeatedApps=rows.Where(r=>r.Status==WorkspaceRowStatus.Launch).GroupBy(r=>r.AppProof,StringComparer.Ordinal)
            .Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        for(int i=0;i<rows.Length;i++){
            var row=rows[i];
            if(row.Window!=null&&repeatedWindows.Contains(row.Window.Hwnd))
                rows[i]=row with{Status=WorkspaceRowStatus.Ambiguous,Reason="Multiple slots claim the same window."};
            else if(row.Status==WorkspaceRowStatus.Launch&&repeatedApps.Contains(row.AppProof))
                rows[i]=row with{Status=WorkspaceRowStatus.Ambiguous,LaunchProof=null,Reason="Multiple missing slots claim the same launch."};
        }
        return [..rows];
    }
}
public sealed class WorkspaceUndoIntent
{
    internal WorkspaceUndoIntent(string slotId,WorkspaceWindowIdentity window,WorkspacePlacement before,WorkspacePlacement target,long sequence)
    {SlotId=slotId;Window=window;Before=before;Target=target;ObservedSequence=sequence;}
    public string SlotId{get;}
    public WorkspaceWindowIdentity Window{get;}
    public WorkspacePlacement Before{get;}
    public WorkspacePlacement Target{get;}
    public long ObservedSequence{get;}
}
public sealed record WorkspaceUndo(ImmutableArray<WorkspaceUndoIntent> Moves,int Skipped,bool Ready=true);
// Bounded journal, per accepted batch. Only actual newer readbacks prove ownership.
public sealed class WorkspaceJournal
{
    readonly WorkspaceApply apply;
    readonly WorkspaceSnapshot baseline;
    readonly ImmutableArray<WorkspaceMoveIntent> moves;
    readonly Dictionary<WorkspaceMoveIntent,WorkspaceWindow> owned=[];
    readonly object gate=new();
    bool consumed;
    internal WorkspaceJournal(WorkspaceApply apply,WorkspaceSnapshot baseline,ImmutableArray<WorkspaceMoveIntent> moves){this.apply=apply;this.baseline=baseline;this.moves=moves;}
    public bool Observe(WorkspaceMoveIntent move,bool requestAccepted,WorkspaceSnapshot snapshot){
        lock(gate){
            if(consumed)return false;
            var actual=apply.ResolveMove(move,requestAccepted,snapshot);
            if(actual==null)return false;
            owned.Add(move,actual);return true;
        }
    }
    public WorkspaceUndo TakeUndo(WorkspaceSnapshot snapshot){
        lock(gate){
            if(consumed)return new([],0);
            if(!apply.TrySealForUndo(out long lastObserved))return new([],0,Ready:false);
            consumed=true;
            var result=ImmutableArray.CreateBuilder<WorkspaceUndoIntent>();int skipped=0;
            bool valid=snapshot is {IsValid:true}&&snapshot.Sequence>=lastObserved&&baseline.SameTopology(snapshot);
            foreach(var move in moves.Reverse()){
                if(!owned.TryGetValue(move,out var after))continue;
                var actual=valid?WorkspaceApply.Exact(snapshot,move.Window):null;
                if(actual==null||actual.Sequence<after.Sequence||snapshot.Sequence<after.Sequence||
                    !WorkspaceGeometry.Matches(actual.Layout,after.Layout)||
                    !WorkspaceGeometry.TryTarget(move.Before,snapshot.Monitors,false,out var target,out _)){skipped++;continue;}
                result.Add(new(move.SlotId,move.Window,actual.Layout,target!,actual.Sequence));
            }
            owned.Clear();return new(result.ToImmutable(),skipped);
        }
    }
}
