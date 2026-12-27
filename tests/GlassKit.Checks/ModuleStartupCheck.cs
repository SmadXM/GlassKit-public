using System.Diagnostics;
using System.IO;
using GlassKit.Hub;

internal static class ModuleStartupCheck
{
    static Process Child(string argument){
        var exe=Path.Combine(AppContext.BaseDirectory,"GlassKit.Checks.exe");
        var launch=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
        launch.ArgumentList.Add(argument);
        return Process.Start(launch)??throw new InvalidOperationException("Fixture process not launched");
    }
    static void Check(bool success,string label){
        if(!success)throw new InvalidOperationException(label);
        Console.WriteLine("PASS "+label);
    }
    static async Task<IOException> Failure(Task<string> task){
        try{await task;throw new InvalidOperationException("Expected launch failure.");}
        catch(IOException e){return e;}
    }
    internal static async Task Run(){
        // Real private test process, no GlassKit module/IPC/profile/window.
        using(var early=Child("--startup-exit-fixture")){
            await early.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
            var failure=await Failure(ModuleStartup.WaitAsync<string>("Dock",early,_=>throw new UnauthorizedAccessException("fixture denied"),2,1));
            Check(failure.Message.Contains("0x00000017")&&failure.Message.Contains("завершился")&&failure.Message.Contains("Dock")&&!failure.Message.Contains("denied"),
                "early actual process exit diagnosed with module, code, not misleading access denial");
        }
        using(var racing=Child("--startup-delayed-exit-fixture")){
            bool entered=false;
            var failure=await Failure(ModuleStartup.WaitAsync<string>("Dock",racing,async pid=>{
                entered=true;
                if(pid!=racing.Id)throw new InvalidOperationException("Unexpected launch PID.");
                await racing.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
                throw new System.ComponentModel.Win32Exception(5);
            },2,1));
            Check(entered&&failure.Message.Contains("0x00000017")&&failure.Message.Contains("завершился"),"process exit during probe wins over transient Win32 error");
        }
        using(var guard=Child("--startup-guard-failure-fixture")){
            await guard.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));
            var failure=await Failure(ModuleStartup.WaitAsync<string>("Dock",guard,_=>Task.FromResult<string?>(null),1,1));
            Check(failure.Message.Contains("0x00000003")&&failure.Message.Contains("startup-parent-")&&failure.Message.Contains("startup-guard-"),
                "controlled Dock startup exit points to local parent and guard diagnostics");
        }
        int probes=0;
        var response=await ModuleStartup.WaitAsync<string>("Dock",null,_=>Task.FromResult<string?>(++probes==2?"ACK":null),3,1);
        Check(response=="ACK"&&probes==2,"normal already-starting module accepted only after correlated probe");
        var timeout=await Failure(ModuleStartup.WaitAsync<string>("Audio",null,_=>Task.FromResult<string?>(null),2,1));
        Check(timeout.Message.Contains("не подтвердил")&&!timeout.Message.Contains("завершился"),"missing handshake reported separately, no fabricated crash");
        var rejected=await Failure(ModuleStartup.WaitAsync<string>("Dock",null,_=>throw new UnauthorizedAccessException("fixture denied"),1,1));
        Check(rejected.Message.Contains("проверить")&&rejected.InnerException is UnauthorizedAccessException,"actual probe access error retains underlying operation");
    }
}
