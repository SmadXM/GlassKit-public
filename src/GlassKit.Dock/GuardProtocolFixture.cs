using System.Diagnostics;
using System.IO;

namespace GlassKit.Dock;

// Isolated, synthetic snapshot file and actual own test child process. No AppBar,
// Explorer, native taskbar, user profiles, guard IPC or visible windows.
internal static class GuardProtocolFixture
{
    static Process Child(bool delay){
        var exe=Path.Combine(AppContext.BaseDirectory,"GlassKit.Dock.exe");
        var launch=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
        launch.ArgumentList.Add(delay?"--review-guard-child-delay":"--review-guard-child-exit");
        return Process.Start(launch)??throw new InvalidOperationException("No fixture child");
    }
    static void Check(bool success,string label,List<string> lines){
        if(!success)throw new InvalidOperationException(label);
        lines.Add("PASS "+label);
    }
    internal static int Run(string root){
        if(Directory.Exists(root))return 2;
        Directory.CreateDirectory(root);
        var lines=new List<string>();
        var report=Path.Combine(root,"GuardProtocol.txt");
        var snapshot=Path.Combine(root,"fixture.state");
        void Commit()=>File.WriteAllText(snapshot,"0");
        int restores=0;bool? restored=null;
        bool Restore(){restores++;File.Delete(snapshot);return true;}
        void Report(bool ok)=>restored=ok;
        try{
            try{GuardProtocol.WithSnapshot(Commit,()=>throw new IOException("post-snapshot setup failure"),Restore,Report);throw new InvalidOperationException("Exception lost");}
            catch(IOException e) when(e.Message=="post-snapshot setup failure"){}
            Check(restores==1&&restored==true&&!File.Exists(snapshot),"post-snapshot setup exception invokes recovery and preserves original error",lines);
            restored=null;restores=0;
            Check(GuardProtocol.WithSnapshot(Commit,()=>4,Restore,Report)==4&&restores==1&&restored==true&&!File.Exists(snapshot),"early stage return restores before guard exits",lines);
            restored=null;restores=0;
            var failure=GuardProtocol.WithSnapshot(Commit,()=>8,()=>{restores++;return false;},Report);
            Check(failure==8&&restores==1&&restored==false&&File.Exists(snapshot),"unverified restoration never deletes recovery snapshot",lines);
            // The test owns this one known synthetic file; keep its bytes unchanged until next Commit.
            File.Delete(snapshot);
            restored=null;restores=0;
            try{GuardProtocol.WithSnapshot(()=>throw new IOException("fixture commit failure"),()=>0,Restore,Report);throw new InvalidOperationException("Commit error lost");}
            catch(IOException e) when(e.Message=="fixture commit failure"){}
            Check(restores==0&&restored==null,"no restoration ownership before snapshot commit",lines);
            restored=null;
            try{GuardProtocol.WithSnapshot(Commit,()=>throw new IOException("original failure"),()=>throw new IOException("restore failed"),Report);throw new InvalidOperationException("Original error lost");}
            catch(IOException e) when(e.Message=="original failure"){}
            Check(restored==false&&File.Exists(snapshot),"recovery exception retains snapshot and original failure",lines);
            File.Delete(snapshot);
            using(var already=Child(false))
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset)){
                if(!already.WaitForExit(4000))throw new TimeoutException("Private child did not exit");
                var exit=GuardProtocol.Await(ready,already,2200);
                Check(exit.State==GuardHandshakeState.ChildExited&&exit.ExitCode==23,"real child exit includes exact code, not timeout",lines);
            }
            using(var pending=Child(true))
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset)){
                var timeout=GuardProtocol.Await(ready,pending,80);
                Check(timeout.State==GuardHandshakeState.Timeout&&timeout.ExitCode==null&&!pending.HasExited&&timeout.ElapsedMs<500,"bounded timeout is separate from child exit; no additional wait",lines);
                if(!pending.WaitForExit(4000))throw new TimeoutException("Private child did not exit");
            }
            using(var pending=Child(true))
            using(var ready=new EventWaitHandle(true,EventResetMode.ManualReset)){
                var ack=GuardProtocol.Await(ready,pending,2200);
                Check(ack.State==GuardHandshakeState.Ready&&ack.ExitCode==null&&!pending.HasExited,"ready signal still requires living child",lines);
                if(!pending.WaitForExit(4000))throw new TimeoutException("Private child did not exit");
                var stale=GuardProtocol.Await(ready,pending,2200);
                Check(stale.State==GuardHandshakeState.ChildExited&&stale.ExitCode==23,"stale readiness event cannot mask dead child",lines);
            }
            var trace=new StartupTrace("fixture",root);
            trace.Step("guard.handshake","child=fixture state=Timeout exit=n/a");
            trace.Error("guard.exception",new IOException("fixture stage error"));
            using(var self=Process.GetCurrentProcess()){
                var text=File.ReadAllText(Path.Combine(root,$"startup-fixture-{self.SessionId}.log"));
                Check(text.Contains("guard.handshake child=fixture state=Timeout exit=n/a")
                      &&text.Contains("guard.exception IOException hr=0x")&&text.Contains("fixture stage error"),
                    "bounded trace records exact stage, result and exception in private directory",lines);
            }
            File.WriteAllLines(report,lines);return 0;
        }catch(Exception e){lines.Add("FAIL "+e.GetType().Name+": "+e.Message);File.WriteAllLines(report,lines);return 1;}
    }
}
