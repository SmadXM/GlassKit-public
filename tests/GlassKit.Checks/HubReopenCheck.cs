using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;

using GlassKit.Hub;

internal static class HubReopenCheck
{
    // Use a unique fixture pipe; never launch the user's Hub or claim desktop focus.
    internal static int Send(string pipe,string flag)=>
        HubReopen.Forward(pipe,HubReopen.Parse([flag]),false,1500).GetAwaiter().GetResult()?0:2;

    internal static async Task Run()
    {
        void Check(bool value,string label){if(!value)throw new InvalidOperationException(label); Console.WriteLine("PASS "+label);}
        string name="GlassKit.Test.Hub."+Guid.NewGuid().ToString("N");var received=new ConcurrentQueue<byte>();
        using var stop=new CancellationTokenSource();
        int rejectNext=0;
        var run=HubReopen.Listen(name,(page,_)=>{
            if(Interlocked.Exchange(ref rejectNext,0)!=0)return Task.FromResult(false);
            received.Enqueue(page);return Task.FromResult(true);
        },stop.Token);
        try{
            async Task<int> FromSecondProcess(string flag){
                var exe=Path.Combine(AppContext.BaseDirectory,"GlassKit.Checks.exe");
                var start=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true};
                start.ArgumentList.Add("--hub-forward-fixture");start.ArgumentList.Add(name);start.ArgumentList.Add(flag);
                using var process=Process.Start(start)!;using var timeout=new CancellationTokenSource(5500);
                await process.WaitForExitAsync(timeout.Token);return process.ExitCode;
            }
            foreach(var pair in new (string,byte)[]{("--dock",7),("--center",8),("--widgets",10),("--appearance",2),("--clipboard",12),("--look",13),("--workspace",14),("--drop",15),("",0)}){
                Check(await FromSecondProcess(pair.Item1)==0 && received.TryDequeue(out var page)&&page==pair.Item2,
                    "second process delivers "+(pair.Item1==""?"plain activation, keep current page":pair.Item1)+" once");
            }
            using(var malformed=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous)){
                using var deadline=new CancellationTokenSource(1800);await malformed.ConnectAsync(deadline.Token);
                await malformed.WriteAsync(new byte[]{254},deadline.Token);byte[] ack=new byte[1];
                Check(await malformed.ReadAsync(ack,deadline.Token)==1&&ack[0]==0&&received.IsEmpty,"unsupported route refused, does not navigate");
            }
            Check(await FromSecondProcess("--dock")==0 && received.TryDequeue(out var next)&&next==7,"next route survives bad client");
            Interlocked.Exchange(ref rejectNext,1);
            Check(await FromSecondProcess("--dock")==2 && received.IsEmpty,"busy UI refusal propagated to caller, not an ACK");
            Check(await FromSecondProcess("--dock")==0 && received.TryDequeue(out next)&&next==7,"future request after UI refusal succeeds");
        }finally{stop.Cancel();await run.WaitAsync(TimeSpan.FromSeconds(2));}
        Check(!await HubReopen.Forward(name,7,false,180),"absent receiver is not reported as success");
    }
}
