using System.Diagnostics;

namespace GlassKit.Dock;

// Two bounded, last-attempt diagnostics per session. A diagnostic I/O error
// must never prevent the guard/recovery from following its safety contract.
internal sealed class StartupTrace
{
    readonly string file;
    readonly Stopwatch clock=Stopwatch.StartNew();
    int entries;
    internal StartupTrace(string role,string? privateFixtureDirectory=null){
        using var self=Process.GetCurrentProcess();
        file=Path.Combine(privateFixtureDirectory??Path.Combine(SharedLook.Root,"modules","dock"),$"startup-{role}-{self.SessionId}.log");
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file,$"{DateTime.UtcNow:O} pid={Environment.ProcessId} role={role}\n");
        }catch(Exception){}
    }
    internal void Step(string stage,string? detail=null){
        if(Interlocked.Increment(ref entries)>96)return;
        try{File.AppendAllText(file,$"{DateTime.UtcNow:O} +{clock.ElapsedMilliseconds}ms pid={Environment.ProcessId} {stage} {detail}\n");}
        catch(Exception){}
    }
    internal void Error(string stage,Exception error){
        string message=error.Message.Replace('\r',' ').Replace('\n',' ');
        Step(stage,$"{error.GetType().Name} hr=0x{error.HResult:X8} {message[..Math.Min(message.Length,512)]}");
    }
}
