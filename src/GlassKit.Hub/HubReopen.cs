using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace GlassKit.Hub;

// The singleton owns this endpoint while its UI loop is alive. A fixed route byte is the
// complete protocol: accepting it can show/navigate Hub, never execute a command or edit settings.
internal static class HubReopen
{
    internal static string Name {
        get {
            using var identity=WindowsIdentity.GetCurrent();
            using var process=Process.GetCurrentProcess();
            return $"GlassKit.Hub.Open.v1.{identity.User!.Value}.{process.SessionId}";
        }
    }

    // Preserve cold-launch priority if several familiar switches were supplied.
    static readonly (string Flag,byte Page)[] Routes=[("--appearance",2),("--dock",7),("--widgets",10),
        ("--center",8),("--clipboard",12),("--look",13),("--workspace",14),("--drop",15)];
    internal static byte Parse(string[] args){
        byte page=0;
        foreach(var route in Routes)if(args.Contains(route.Flag))page=route.Page;
        return page;
    }
    static bool Valid(byte value)=>value==0||Routes.Any(route=>route.Page==value);

    internal static async Task Listen(string pipeName,Func<byte,CancellationToken,Task<bool>> open,CancellationToken stop){
        try {
            // Keep the same server handle between clients, so rapid launches don't see a missing endpoint.
            using var server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            while(!stop.IsCancellationRequested){
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var expiry=CancellationTokenSource.CreateLinkedTokenSource(stop);
                expiry.CancelAfter(1200);
                try {
                    byte[] data=new byte[1];
                    if(await server.ReadAsync(data,expiry.Token).ConfigureAwait(false)==1){
                        bool opened=Valid(data[0])&&await open(data[0],expiry.Token).ConfigureAwait(false);
                        data[0]=(byte)(opened?1:0);
                        await server.WriteAsync(data,expiry.Token).ConfigureAwait(false);
                    }
                }catch(OperationCanceledException) when(expiry.IsCancellationRequested){}
                catch(OperationCanceledException) when(!stop.IsCancellationRequested){} // Dispatcher is shutting down.
                catch(IOException){}
                finally{if(server.IsConnected)server.Disconnect();}
            }
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Trace.WriteLine(ex.Message);}
    }

    [DllImport("kernel32",SetLastError=true)] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(uint id);
    internal static async Task<bool> Forward(string pipeName,byte page,bool grantForeground,int timeoutMs){
        using var deadline=new CancellationTokenSource(timeoutMs);
        try{
            using var client=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
            await client.ConnectAsync(deadline.Token).ConfigureAwait(false);
            if(grantForeground&&GetNamedPipeServerProcessId(client.SafePipeHandle,out uint pid))AllowSetForegroundWindow(pid);
            byte[] data=[page];
            await client.WriteAsync(data,deadline.Token).ConfigureAwait(false);
            return await client.ReadAsync(data,deadline.Token).ConfigureAwait(false)==1&&data[0]==1;
        }catch(Exception ex) when(ex is IOException or OperationCanceledException or UnauthorizedAccessException or TimeoutException){return false;}
    }
}
