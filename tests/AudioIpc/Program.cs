using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using GlassKit.Core;
using GlassKit.Dock;

static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);}
using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));var ct=timeout.Token;
var snapshot=new AudioState([new(@"C:\Fixture\App.exe",21,false,true,"fake",null)],[]);
if(args is ["--synthetic-server",var pipe]){
    if(!pipe.StartsWith("GlassKit.Test.AudioV2.",StringComparison.Ordinal))return 2;
    using var server=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
    Console.WriteLine("ready");await server.WaitForConnectionAsync(ct);
    var dirty=System.Threading.Channels.Channel.CreateBounded<bool>(1);
    try{
        await GlassKit.Audio.AudioPipeSession.Run(server,dirty.Reader,()=>snapshot,async (command,life)=>{
            Console.WriteLine($"recv {command.Path} {command.Action} {command.Value}");
            if(command.Path=="disconnect"){server.Close();await Task.Delay(Timeout.Infinite,life);}
            if(command.Path=="gate")await Console.In.ReadLineAsync(life);
            return command.Path=="bad"?AudioDelivery.Rejected:AudioDelivery.Applied;
        },ct);
    }catch(Exception e) when(e is IOException or ObjectDisposedException or OperationCanceledException){}
    return 0;
}
using var id=WindowsIdentity.GetCurrent();using var proc=Process.GetCurrentProcess();
Check(AudioState.Pipe==$"GlassKit.{id.User}.{proc.SessionId}.Audio.v2","current user and session/v2");
Check(AudioWire.ScopedName("S-1-5-21-112",1)!=AudioWire.ScopedName("S-1-5-21-112",2)&&AudioWire.ScopedName("S-1-5-21-112",1)!=AudioWire.ScopedName("S-1-5-21-114",1),"two sessions and two users map to distinct names");
string name="GlassKit.Test.AudioV2."+Guid.NewGuid().ToString("N");
async Task<Process> Peer(){
    var info=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
    info.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);info.ArgumentList.Add("--synthetic-server");info.ArgumentList.Add(name);
    var peer=Process.Start(info)!;
    Check(await peer.StandardOutput.ReadLineAsync(ct)=="ready","private synthetic server started");return peer;
}
var updates=System.Threading.Channels.Channel.CreateUnbounded<bool>();
using var client=new AudioClient(s=>updates.Writer.TryWrite(s!=null),name);
using var peer=await Peer();var running=client.Run();
try{
    var handshake=updates.Reader.ReadAsync(ct).AsTask();
    Check(await Task.WhenAny(handshake,Task.Delay(1600,ct))==handshake&&await handshake,"first v2 snapshot completes handshake");
    Task<AudioDelivery> Send(string path,string action,int value=0,string? output=null)=>client.SendAsync(new AudioCommand(path,action,value,output));
    var gate=Send("gate","step",1);
    Check(await peer.StandardOutput.ReadLineAsync(ct)=="recv gate step 1","one command in flight");
    var a=Send("A","volume",15);var b=Send("A","volume",75);var c=Send("A","volume",99,"other");
    var step=Send("A","step",2);var after=Send("A","volume",18);var rejected=Send("bad","step",1);
    Check(await a.WaitAsync(ct)==AudioDelivery.Superseded,"rapid same-target volume coalesced explicitly");
    await peer.StandardInput.WriteLineAsync("release");
    foreach(var expected in new[]{"recv A volume 75","recv A volume 99","recv A step 2","recv A volume 18","recv bad step 1"})
        Check(await peer.StandardOutput.ReadLineAsync(ct)==expected,"ordered "+expected);
    Check((await Task.WhenAll(gate,b,c,step,after).WaitAsync(ct)).All(s=>s==AudioDelivery.Applied)&&await rejected==AudioDelivery.Rejected,"individual acknowledgements and rejection");
    var held=Send("gate","step",3);Check(await peer.StandardOutput.ReadLineAsync(ct)=="recv gate step 3","saturation gate");
    var backlog=Enumerable.Range(0,64).Select(i=>Send("A","step",1)).ToArray();
    Check(await Send("A","step",2).WaitAsync(ct)==AudioDelivery.Busy,"bounded queue rejects new step without dropping older steps");
    await peer.StandardInput.WriteLineAsync("release");await held.WaitAsync(ct);
    int steps=0;foreach(var task in backlog){if(await peer.StandardOutput.ReadLineAsync(ct)=="recv A step 1"&&await task.WaitAsync(ct)==AudioDelivery.Applied)steps++;}Check(steps==64,"all 64 retained non-idempotent steps acknowledged");
    var lost=Send("disconnect","step",5);Check(await peer.StandardOutput.ReadLineAsync(ct)=="recv disconnect step 5","peer received command before disconnect");
    Check(await lost.WaitAsync(ct)==AudioDelivery.Unconfirmed,"lost acknowledgement not reported as applied");
    Check(!await updates.Reader.ReadAsync(ct),"disconnect clears state");Check(await Send("offline","step",2)==AudioDelivery.Disconnected,"disconnected commands refused");
    using var next=await Peer();
    Check(await updates.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(2)),"new service reconnects within two seconds");
    var applied=Send("new","mute",1);
    Check(await next.StandardOutput.ReadLineAsync(ct)=="recv new mute 1"&&await applied.WaitAsync(ct)==AudioDelivery.Applied,"no replay across restart; new request succeeds");
    client.Dispose();await running.WaitAsync(ct);await next.WaitForExitAsync(ct);
}finally{client.Dispose();if(!peer.HasExited)peer.Kill();try{await running.WaitAsync(TimeSpan.FromSeconds(2));}catch(OperationCanceledException){}}
return 0;