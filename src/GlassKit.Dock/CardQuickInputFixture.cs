using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Interop;

namespace GlassKit.Dock;

// Called only after DockInteractionFixture has bound its STA to a verified, never-switched private desktop.
sealed partial class Card
{
    [DllImport("user32",SetLastError=true)] static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32",SetLastError=true)] static extern nint SendMessageTimeoutW(nint h,uint m,nint w,nint l,uint flags,uint timeout,out nint result);
    internal static void ReviewQuickPointer(nint desktop,Action<string,bool> check){
        using var target=new HwndSource(new HwndSourceParameters("GlassKit quick audio test target"){
            Width=180,Height=80,WindowStyle=0x10CF0000,PositionX=40,PositionY=60});
        string path=Environment.ProcessPath??throw new IOException("Missing test executable");
        var level=new AudioLevel(path,62,false,true,"Fixture output",null);
        var master=new AudioLevel(":master:",46,false,true,"Fixture output","fixture-output");
        var snapshot=new AudioState([level],[new("fixture-output","Fixture output")],Master:master,QuickControls:true,Microphone:new("fixture-input","Fixture",false));
        string pipe="GlassKit.Test.QuickAudio."+Guid.NewGuid().ToString("N"); // never the production singleton pipe
        using var stop=new CancellationTokenSource(10000);
        using var server=new NamedPipeServerStream(pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        using var ready=new ManualResetEventSlim();
        var wire=new System.Collections.Concurrent.ConcurrentQueue<AudioCommand>();
        var relay=Task.Run(async ()=>{
            await server.WaitForConnectionAsync(stop.Token);
            using var reader=new StreamReader(server,leaveOpen:true);
            using var writer=new StreamWriter(server,leaveOpen:true){AutoFlush=true};
            var current=snapshot;
            await writer.WriteLineAsync(JsonSerializer.Serialize(current).AsMemory(),stop.Token);
            while(await reader.ReadLineAsync(stop.Token) is {} line){
                var cmd=JsonSerializer.Deserialize<AudioCommand>(line)??throw new InvalidDataException("Null fixture command");
                wire.Enqueue(cmd);
                // Record only; never invoke real Windows audio. Master and app commands
                // can be distinguished exactly by the private wire.
                if(cmd.Path==":master:"&&cmd.Action=="mute")current=current with{Master=master with{Muted=cmd.Value==1}};
                await writer.WriteLineAsync(JsonSerializer.Serialize(current).AsMemory(),stop.Token);
            }
        });
        Card? receiver=null;
        using var client=new AudioClient(s=>{receiver?.Audio(s);if(s!=null)ready.Set();},pipe);
        var routes=new System.Collections.Concurrent.ConcurrentQueue<int>();
        using var card=new Card(client,(id,_)=>routes.Enqueue(id),static _=>{});
        card.Config=new(){Theme=Theme.Dark,Effects=Effects.Eco,Motion=0,Pins=[]};
        card.tile=new(new(path,"Fixture",path),[new(target.Handle,Environment.ProcessId,"Fixture",path)],true);
        card.state=snapshot;card.showing=true;card.pin=new(550,750);card.Layout();
        receiver=card;var connection=Task.Run(client.Run);
        var action=card.Items.Single(i=>i.Id==20);
        var thread=GetCurrentThreadId();
        Exception? failure=null;
        var driver=new Thread(()=>{
            try{
                if(!SetThreadDesktop(desktop))throw new IOException("Could not join private desktop");
                if(!ready.Wait(2500))throw new IOException("Private audio handshake timed out");
                if(!SpinWait.SpinUntil(()=>card.InputHandle!=0,4500))throw new IOException("Private card did not appear");
                nint hwnd=card.InputHandle;
                float scale=card.DpiScale;int pad=card.PaddingPixels;
                var b=action.Bounds;
                int x=pad+(int)((b.X+b.W/2)*scale),y=pad+(int)((b.Y+b.H/2)*scale);
                nint coord=(nint)(((uint)(ushort)y<<16)|(ushort)x);
                void Msg(uint id,nint flags){
                    if(SendMessageTimeoutW(hwnd,id,flags,coord,2,1400,out _)==0)throw new IOException($"Private message {id:X} timed out");
                }
                check("private app preview contains no mixer/quick-mute/microphone/unknown player buttons",
                    !card.Items.Any(i=>i.Id is 1 or 2 or 3 or >=40 and <=45)&&card.Items.Any(i=>i.Id==30&&i.Enabled));
                // Invoke obsolete control IDs on the owning STA after the pipe is
                // connected. No request should hit the wire or the window dispatcher.
                card.Ui.InvokeAsync(()=>{
                    card.Activate(1);card.Change(2,31);card.Activate(3);
                    card.Activate(44);card.Activate(45);
                }).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                Thread.Sleep(150);
                check("obsolete per-app audio actions are inert even with a connected private Audio service",
                    wire.IsEmpty&&routes.IsEmpty&&!card.devices);
                Msg(0x201,1);
                check("visible preview receives production WM_LBUTTONDOWN",card.Pressed==20);
                Msg(0x202,0);
                Thread.Sleep(150);
                check("actual preview click issues no audio IPC",wire.IsEmpty&&routes.IsEmpty);
                // Separate master sound surface still uses the established Audio IPC,
                // rather than deleting the global mixer to satisfy the app-card change.
                card.Ui.InvokeAsync(()=>{
                    card.tile=new(new(":master:","Микшер",""),[],false);card.showing=true;
                    card.state=snapshot;card.Layout();
                    if(!card.Items.Any(i=>i.Id==1)||!card.Items.Any(i=>i.Id==11))
                        throw new InvalidOperationException("Master controls missing");
                    card.Activate(1);card.Change(2,31);card.Activate(11);
                }).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                check("separate global mixer mute, level and open commands still target master only",
                    SpinWait.SpinUntil(()=>wire.Count>=3,1800)&&wire.SequenceEqual(new[]{
                        new AudioCommand(":master:","mute",1,"fixture-output"),
                        new AudioCommand(":master:","volume",31,"fixture-output"),
                        new AudioCommand(":master:","mixer")}));
            }catch(Exception e){failure=e;}
            finally{PostThreadMessageW(thread,0x12,0,0);}
        }){IsBackground=true,Name="GlassKit quick audio private input driver"};
        driver.Start();card.Show(card.pin.X,card.pin.Y);
        int result=card.Run(solid:true,test:true,hidden:true,hosted:true);
        receiver=null;client.Dispose();stop.Cancel();
        try{Task.WhenAll(connection,relay).WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();}
        catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        if(!driver.Join(4000)||result!=0)throw new IOException($"Private card did not close normally ({result})");
        if(failure!=null)throw failure;
    }
}