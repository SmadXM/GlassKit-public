using System.Diagnostics;

namespace GlassKit.Dock;

internal enum GuardHandshakeState{Ready,ChildExited,Timeout}
internal record GuardHandshake(GuardHandshakeState State,int? ExitCode,long ElapsedMs);

internal static class GuardProtocol
{
    internal static GuardHandshake Await(EventWaitHandle ready,Process child,int budgetMs){
        var watch=Stopwatch.StartNew();
        while(true){
            if(child.HasExited)return new(GuardHandshakeState.ChildExited,child.ExitCode,watch.ElapsedMilliseconds);
            if(ready.WaitOne(0)){
                if(child.HasExited)return new(GuardHandshakeState.ChildExited,child.ExitCode,watch.ElapsedMilliseconds);
                return new(GuardHandshakeState.Ready,null,watch.ElapsedMilliseconds);
            }
            int remaining=budgetMs-(int)watch.ElapsedMilliseconds;
            if(remaining<=0)return new(GuardHandshakeState.Timeout,null,watch.ElapsedMilliseconds);
            ready.WaitOne(Math.Min(remaining,40));
        }
    }
    // Only the owner of the newly committed snapshot may use the restoration
    // callback. The callback itself owns verification/removal; on failure leave
    // the snapshot intact for documented emergency recovery.
    internal static int WithSnapshot(Action commit,Func<int> body,Func<bool> restore,Action<bool> report){
        bool committed=false;
        try{
            commit();committed=true;
            return body();
        }finally{
            if(committed){
                bool restored=false;
                try{restored=restore();}catch(Exception){}
                try{report(restored);}catch(Exception){}
            }
        }
    }
}
