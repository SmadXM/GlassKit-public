using System.IO.Pipes;

using System.Windows.Interop;

namespace GlassKit.Dock;

// Called only after DockInteractionFixture has bound its STA to a verified, never-switched private desktop.
sealed partial class Card
{
    [DllImport("user32",SetLastError=true)] static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32",SetLastError=true)] static extern nint SendMessageTimeoutW(nint h,uint m,nint w,nint l,uint flags,uint timeout,out nint result);
    // Null on every production Card: private acceptance can observe actual native placement.
    Action? fixturePlacementObserved;
    [DllImport("user32",EntryPoint="GetKeyState")] static extern short FixtureKeyState(int key);
    [DllImport("user32",EntryPoint="GetKeyboardState")] static extern bool FixtureGetKeyboardState([Out] byte[] state);
    [DllImport("user32",EntryPoint="SetKeyboardState")] static extern bool FixtureSetKeyboardState(byte[] state);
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
            var current=snapshot;
            await AudioWire.Write(server,new(2,"state",State:current),AudioWire.StateLimit,stop.Token);
            while(!stop.IsCancellationRequested){
                AudioFrame request;
                try{request=await AudioWire.Read(server,AudioWire.CommandLimit,stop.Token);}catch(EndOfStreamException){break;}
                var cmd=request.Command??throw new InvalidDataException("Null fixture command");
                wire.Enqueue(cmd);
                if(cmd.Path==":master:"&&cmd.Action=="mute")current=current with{Master=master with{Muted=cmd.Value==1}};
                await AudioWire.Write(server,new(2,"state",State:current),AudioWire.StateLimit,stop.Token);
                await AudioWire.Write(server,new(2,"ack",request.Id,Result:AudioDelivery.Applied),AudioWire.StateLimit,stop.Token);
            }
        });
        Card? receiver=null;
        using var client=new AudioClient(s=>{receiver?.Audio(s);if(s!=null)ready.Set();},pipe);
        var routes=new System.Collections.Concurrent.ConcurrentQueue<int>();
        using var card=new Card(client,(id,_)=>routes.Enqueue(id),static _=>{});
        int placementSerial=0;
        card.fixturePlacementObserved=()=>Interlocked.Increment(ref placementSerial);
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
                nint Msg(uint id,nint flags){
                    if(SendMessageTimeoutW(hwnd,id,flags,coord,2,1400,out var result)==0)throw new IOException($"Private message {id:X} timed out");
                    return result;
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
                // Exercise the real overflow Card on this private desktop. The command
                // receiver only records IDs, so native shell/Audio/CC are never launched.
                routes.Clear();
                int placementBefore=0;
                card.Ui.InvokeAsync(()=>{
                    placementBefore=Volatile.Read(ref placementSerial);
                    var (_,_,more)=Dock.PlanTray(new(),74,52);
                    card.tile=new(new(":tray-more:","Ещё","fixture"),[],false,TrayActions:more);
                    card.actions=true;card.Focus=-1;card.ClearInteraction();card.Layout();card.showing=true;
                    card.Show(card.pin.X,card.pin.Y);
                }).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                bool placed=SpinWait.SpinUntil(()=>Volatile.Read(ref placementSerial)>placementBefore,2000);
                check("private overflow native placement acknowledged after new Show request",placed);
                if(!placed)throw new IOException("Private overflow placement did not finish");
                check("ultra-compact overflow rows are named and enabled in actual Card layout",
                    card.Items.Select(i=>i.Id).SequenceEqual(new[]{2,6,5,3,9})&&card.Items.All(i=>i.Enabled&&i.Role==Role.Button&&i.Name.Length>0));
                // Get/SetKeyboardState operate only on the owning private STA's
                // table. No AttachThreadInput, SendInput, global or physical keys.
                // A fixture cannot assume the user is not holding Shift elsewhere.
                byte[] KeyboardState(){
                    byte[] state=new byte[256];
                    if(!FixtureGetKeyboardState(state))throw new IOException("Private keyboard table unavailable");
                    return state;
                }
                byte[] original=card.Ui.InvokeAsync(KeyboardState).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                void SetShift(bool shifted){
                    byte[] next=(byte[])original.Clone();
                    foreach(int key in new[]{0x10,0xA0,0xA1})next[key]&=0x7f;
                    if(shifted){next[0x10]|=0x80;next[0xA0]|=0x80;}
                    card.Ui.InvokeAsync(()=>{
                        if(!FixtureSetKeyboardState(next)||!KeyboardState().SequenceEqual(next)||(FixtureKeyState(16)<0)!=shifted)
                            throw new IOException("Private keyboard modifier readback failed");
                        card.Focus=-1;
                    }).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                }
                void Navigate(bool shifted,int[] expected,int route){
                    SetShift(shifted);
                    string label=shifted?"Shift+Tab":"Tab";
                    var actual=new List<int>();
                    for(int i=0;i<expected.Length;i++){
                        nint result=Msg(0x100,9);
                        var sample=card.Ui.InvokeAsync(()=>(card.Focus,card.InputHandle,card.Visible,Shift:FixtureKeyState(16)<0)).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                        actual.Add(sample.Focus);
                        check($"private {label} {i+1}: native={result} focus={sample.Focus} expected={expected[i]} hwnd={sample.InputHandle:X} visible={sample.Visible} queueShift={sample.Shift}",
                            result==1&&sample.Focus==expected[i]&&sample.InputHandle==hwnd&&sample.Visible&&sample.Shift==shifted);
                    }
                    check(shifted?"five real Shift+Tab messages reverse to the first overflow action":"five real Tab input messages reach compact overflow calendar",
                        actual.SequenceEqual(expected)&&card.Focus==route);
                    nint keyDown=Msg(0x100,13),keyUp=Msg(0x101,13);
                    check($"private {label} Enter native down={keyDown} up={keyUp}",keyDown==1&&keyUp==1);
                    check(shifted?"reverse keyboard Enter dispatches its selected overflow command exactly once":"keyboard Enter dispatches the selected overflow command exactly once",
                        routes.SequenceEqual(new[]{route})&&wire.IsEmpty);
                }
                try{
                    Navigate(false,[2,6,5,3,9],9);
                    if(!SpinWait.SpinUntil(()=>card.InputHandle==0,2000))throw new IOException("Private overflow did not hide after Enter");
                    routes.Clear();
                    card.Ui.InvokeAsync(()=>{
                        placementBefore=Volatile.Read(ref placementSerial);
                        card.Focus=-1;card.ClearInteraction();card.Layout();card.showing=true;
                        card.Show(card.pin.X,card.pin.Y);
                    }).Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                    bool reopened=SpinWait.SpinUntil(()=>Volatile.Read(ref placementSerial)>placementBefore,2000);
                    check("private overflow reopens on its same native HWND for reverse traversal",reopened&&card.InputHandle==hwnd);
                    if(!reopened||card.InputHandle!=hwnd)throw new IOException("Private overflow reverse placement did not finish");
                    Navigate(true,[9,3,5,6,2],2);
                    if(!SpinWait.SpinUntil(()=>card.InputHandle==0,2000))throw new IOException("Private reverse overflow did not hide after Enter");
                }finally{
                    bool restored=card.Ui.InvokeAsync(()=>FixtureSetKeyboardState(original)&&KeyboardState().SequenceEqual(original))
                        .Task.WaitAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
                    check("private owning STA keyboard table restored byte-for-byte",restored);
                    if(!restored)throw new IOException("Private keyboard table restore failed");
                }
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