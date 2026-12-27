using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace GlassKit.Dock;

// Isolated native gesture regression. Actual WPF/Win32 HWNDs, real renderer
// message input, same task-window switching helpers. No user desktop/input.
static class LiveClickRegressionFixture
{
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint mode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint desktop);
    [DllImport("user32")]static extern nint GetThreadDesktop(uint id);
    [DllImport("kernel32",EntryPoint="GetCurrentThreadId")]static extern uint ThreadId();
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32")]static extern nint GetActiveWindow();
    [DllImport("user32")]static extern nint SetActiveWindow(nint hwnd);
    [DllImport("user32")]static extern nint SetFocus(nint hwnd);
    [DllImport("user32")]static extern bool ShowWindow(nint hwnd,int how);
    [DllImport("user32")]static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32",SetLastError=true)]static extern nint SendMessageTimeoutW(nint hwnd,uint msg,nint wp,nint lp,uint flags,uint ms,out nint value);

    internal static int Run(string directory){
        Directory.CreateDirectory(directory);var log=new List<string>();bool all=true;
        void Check(string name,bool valid){log.Add((valid?"PASS ":"FAIL ")+name);all&=valid;}
        void Trace(string message)=>log.Add("TRACE "+message);
        string name="GlassKitClickReview-"+Guid.NewGuid().ToString("N");var desktop=CreateDesktopW(name,0,0,0,0xc7,0);
        if(desktop==0)return 6;
        using var ready=new ManualResetEventSlim();Probe? probe=null;Exception? failure=null;
        using var completed=new ManualResetEventSlim();
        void Enter(){
            if(!SetThreadDesktop(desktop))throw new IOException("Private desktop unavailable");
            var actual=new StringBuilder(160);
            if(!GetUserObjectInformationW(GetThreadDesktop(ThreadId()),2,actual,actual.Capacity*2,out _)||actual.ToString()!=name)
                throw new IOException("Private desktop not verified");
        }
        var ui=new Thread(()=>{
            try{
                Enter();
                using var owner=MakeWindow("Fixture task A",40);using var other=MakeWindow("Fixture separate foreground B",270);
                using var third=MakeWindow("Fixture separate foreground C",520);
                probe=new Probe(owner.Handle,other.Handle,third.Handle,ready);
                long anchor=(600L<<32)|500u;
                if(!PostThreadMessageW(probe.Thread,0x8032,6,(nint)anchor))throw new IOException("Could not queue hosted show");
                int code=probe.Run(solid:true,test:true,hidden:true,hosted:true);
                if(code!=0)throw new IOException($"Native host exit {code}");
            }catch(Exception e){failure=e;ready.Set();}finally{completed.Set();}
        }){IsBackground=true,Name="GlassKit private click UI"};
        ui.SetApartmentState(ApartmentState.STA);ui.Start();
        Exception? driverFailure=null;
        var driver=new Thread(()=>{
            try{
                Enter();
                if(!ready.Wait(6000)||probe is not {NativeHandle:not 0} p)throw new IOException("Native probe not ready",failure);
                Check("named non-input desktop verified",true);
                nint Msg(uint message,int w=0,nint l=0){
                    if(SendMessageTimeoutW(p.NativeHandle,message,w,l,2,1800,out nint result)==0)
                        throw new IOException($"Private message {message:X} timed out");
                    return result;
                }
                nint P(int x,int y)=>(nint)(((uint)(ushort)y<<16)|(ushort)x);
                double dpi=Math.Max(96u,GetDpiForWindow(p.NativeHandle))/96d;
                nint center=P((int)Math.Round(111*dpi),(int)Math.Round(24*dpi));
                nint edge=P((int)Math.Round(127*dpi),(int)Math.Round(24*dpi));
                void State()=>Msg(0x8003);
                void Down(nint point)=>Msg(0x201,1,point);
                void Up(nint point)=>Msg(0x202,0,point);
                void Pre()=>Msg(0x21,0,0x02010001);
                bool Iconic(bool expected){
                    var until=Environment.TickCount64+1800;
                    do{State();if(p.Read.Iconic==expected)return true;Thread.Sleep(10);}while(Environment.TickCount64<until);
                    return false;
                }
                void Prepare(){Msg(0x8003,1);Check("fixture sole task foreground and valid",p.Read.Active==p.Owner&&!p.Read.Iconic&&p.InitialReady);}
                void End(string label){State();Trace($"{label}: accepted={p.Activations}, action={p.LastAction}, activeTask={p.Read.Active==p.Owner}, iconic={p.Read.Iconic}");}
                // Actual foreign focus steal between WM_MOUSEACTIVATE and LButtonDown,
                // then natural return before LButtonUp (no activation on our behalf).
                Prepare();Pre();Msg(0x8003,2);Down(center);Msg(0x8003,3);Up(center);End("foreign transient after preactivation");
                Check("a task genuinely foreground before press and again before release minimizes",p.LastAction==WinSwitch.Minimize&&Iconic(true));
                Prepare();Msg(0x8003,2);Pre();Down(center);Msg(0x8003,3);Up(center);End("foreign transient before preactivation");
                Check("recent exact pre-press task returning before release minimizes, not reactivates",p.LastAction==WinSwitch.Minimize&&Iconic(true));
                Prepare();Msg(0x8003,2);Pre();Down(center);Up(center);State();
                Check("foreign still foreground on release does not issue surprise activation/minimize while waiting",p.LastAction==WinSwitch.None&&p.Read.Active!=p.Owner&&!p.Read.Iconic);
                Thread.Sleep(30);Msg(0x8003,3);State();End("foreign returns after release");
                Check("bounded natural return after release minimizes before any activation",p.LastAction==WinSwitch.Minimize&&Iconic(true));
                Prepare();Msg(0x8003,2);Pre();Down(center);Up(center);Thread.Sleep(160);Msg(0x8003,3);State();End("late timer and late foreign return");
                Check("natural return after release deadline cannot trigger surprise late minimize",p.LastAction==WinSwitch.None&&p.Read.Active==p.Owner&&!p.Read.Iconic);
                Prepare();Msg(0x8003,2);Pre();Down(center);Up(center);Down(P((int)Math.Round(75*dpi),(int)Math.Round(24*dpi)));Up(P((int)Math.Round(75*dpi),(int)Math.Round(24*dpi)));Msg(0x8003,3);State();End("new untargeted gesture");
                Check("a new physical gesture cancels pending task action",p.LastAction==WinSwitch.None&&!p.Read.Iconic);
                Prepare();Msg(0x8003,2);Pre();Down(center);Up(center);Thread.Sleep(160);State();End("recent-only foreign stays foreground");
                Check("persistent unrelated foreground never authorizes minimizing previous task",p.LastAction==WinSwitch.Activate&&!p.Read.Iconic);
                Prepare();Msg(0x8003,2);Pre();Down(center);Up(center);Msg(0x8003,5);Thread.Sleep(160);State();End("third foreground cancels wait");
                Check("third unrelated foreground cancels pending click without activation or minimization",p.LastAction==WinSwitch.None&&!p.Read.Iconic);
                Prepare();Pre();Msg(0x8003,2);Down(center);Up(center);End("exact preactivation target; persistent interruption");
                Check("confirmed active-at-preactivation tile minimizes without stealing the persistent foreign foreground",p.LastAction==WinSwitch.Minimize&&Iconic(true)&&p.Read.Active==p.Other);
                Prepare();Pre();Msg(0x8003,2);Down(center);Msg(0x8003,5);Up(center);End("third task before release");
                Check("third unrelated foreground before release cancels even with exact preactivation",p.LastAction==WinSwitch.None&&!p.Read.Iconic);
                Prepare();Msg(0x8003,6);Pre();Down(center);Up(center);End("mac active app click");
                Check("mac mode active task click focuses without minimizing",p.LastAction==WinSwitch.Activate&&!p.Read.Iconic&&p.Read.Active==p.Owner);
                Prepare();Msg(0x8003,6);Msg(0x8003,7);Pre();Down(center);Up(center);End("mac minimized app click");
                Check("mac mode minimized task click restores",p.LastAction==WinSwitch.Restore&&Iconic(false));
                Prepare();Pre();Down(center);Msg(0x8003,7);Up(center);End("task independently minimized during press");
                Check("an attained active-at-press minimize does not restore",p.LastAction==WinSwitch.None&&Iconic(true));
                Prepare();Msg(0x8003,8);Pre();Down(center);Up(center);End("task independently minimized after decision before request");
                Check("minimize request is idempotent and never implicitly restores",p.LastAction==WinSwitch.None&&Iconic(true));
                Prepare();Msg(0x8003,2);Thread.Sleep(220);Pre();Down(center);Msg(0x8003,3);Up(center);End("stale prepress task");
                Check("older unrelated foreground cannot borrow expired task evidence",p.LastAction==WinSwitch.Activate&&!p.Read.Iconic);
                Prepare();Pre();Down(edge);Msg(0x8003,4);Up(edge);End("magnification boundary moved");
                Check("same stationary pointer down/up preserves pressed tile even if animated neighbor would cross it",p.LastAction==WinSwitch.Minimize&&Iconic(true));
                var middleContract=new MiddleTaskGesture();Pin pinA=new Pin("A","Test A","A"),pinB=new Pin("A","Test A","changed launch");Box bA=new(0,0,20,20);
                middleContract.Begin(true,pinA,1,bA,0x10,10);
                Check("same key with a changed launch identity cannot repeat",!middleContract.Release(true,pinB,1,10,10,0,20));
                middleContract.Begin(true,pinA,1,bA,0x10,10);
                Check("stale middle press cannot launch",!middleContract.Release(true,pinA,1,10,10,0,3011));
                middleContract.Begin(true,pinA,1,bA,0x10,10);middleContract.Move(25,10,0x10);
                Check("moving outside original tile permanently cancels gesture",!middleContract.Release(true,pinA,1,10,10,0,20));
                middleContract.Begin(true,pinA,1,bA,0x10,10);
                Check("same app reordered to another slot cannot repeat",!middleContract.Release(true,pinA,2,10,10,0,20));
                // No process launch in this fixture: observe the exact production gesture
                // behind actual WM_MBUTTONDOWN/UP sent to the hidden native Dock panel.
                nint second=P((int)Math.Round(145*dpi),(int)Math.Round(24*dpi));
                Prepare();Msg(0x207,0x10,center);Check("middle down dispatches without a launch",p.MiddleDowns==1&&p.MiddleActivations==0);
                Msg(0x208,0,center);Check("same tile middle release requests exactly one independent launch",p.MiddleActivations==1&&p.LastAction==WinSwitch.None&&p.Activations==0);
                Msg(0x208,0,center);Check("duplicate middle release never repeats",p.MiddleActivations==1);
                Prepare();Msg(0x208,0,center);Check("middle release without down is ignored",p.MiddleActivations==0);
                Prepare();Msg(0x207,0x10,center);Msg(0x208,0,second);Check("middle crossing to another tile is ignored",p.MiddleActivations==0);
                Prepare();Msg(0x207,0x10,center);Msg(0x2a3);Msg(0x208,0,center);Check("middle leaving Dock cancels",p.MiddleActivations==0);
                Prepare();Msg(0x207,0x10,center);Msg(0x8003,6);Msg(0x208,0,center);Check("middle mode transition cancels old input",p.MiddleActivations==0);
                Prepare();Msg(0x8003,6);Msg(0x207,0x10,center);Msg(0x208,0,center);Check("mac mode does not dispatch middle repeat",p.MiddleActivations==0);
                Prepare();Msg(0x207,0x14,center);Msg(0x208,0,center);Check("modified middle press does not broaden Shift semantics",p.MiddleActivations==0);
                Prepare();Pre();Down(center);Msg(0x207,0x11,center);Msg(0x208,1,center);Up(center);Check("ordinary left toggle stays independent",p.MiddleActivations==0&&p.Activations==1&&p.LastAction==WinSwitch.Minimize&&Iconic(true));
            }catch(Exception e){driverFailure=e;}finally{if(probe is {} p)PostThreadMessageW(p.Thread,0x12,0,0);}
        }){IsBackground=true,Name="GlassKit private click driver"};
        try{
            driver.Start();if(!driver.Join(23000))throw new IOException("Driver deadline");
            if(probe is {} p)PostThreadMessageW(p.Thread,0x12,0,0);
            if(!ui.Join(3500))throw new IOException("Native loop deadline");
            if(driverFailure!=null)throw driverFailure;if(failure!=null)throw failure;
        }catch(Exception e){Check(e.ToString(),false);}
        finally{if(!driver.IsAlive&&!ui.IsAlive)CloseDesktop(desktop);}
        log.Add("LIMIT: direct native messages and queue-local actual focus/show-state in own non-input desktop. No physical input, unrelated windows, app title or user state.");
        log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(directory,"DockClickChecks.txt"),log);
        return all?0:6;
    }
    static HwndSource MakeWindow(string title,int x)=>new(new HwndSourceParameters(title){
        Width=200,Height=85,PositionX=x,PositionY=60,WindowStyle=0x10cf0000
    });
    sealed class Probe(nint owner,nint other,nint third,ManualResetEventSlim ready):Panel
    {
        WindowPressSnapshot press;
        TaskForegroundStamp lastTask;
        TaskForegroundTrail trail;TaskActivationEvidence activation;
        DockTilePress? held,released;
        readonly MiddleTaskGesture middleTask=new();
        public int MiddleDowns{get;private set;}
        public int MiddleActivations{get;private set;}
        (WindowInfo Window,TaskForegroundStamp Before,nint Interruption,long Deadline)? pending;
        nint pressedForeground;
        public nint NativeHandle{get;private set;}
        public nint Owner=>owner;
        public nint Other=>other;
        public bool MacMode{get;private set;}
        bool minimizeBeforeRequest;
        public int Thread{get;}=GetCurrentThreadId();
        public bool InitialReady{get;private set;}
        public (nint Active,bool Iconic) Read{get;private set;}
        public WinSwitch LastAction{get;private set;}
        public int Activations{get;private set;}
        readonly Control[] items=[new(1,Role.Button,"Synthetic A",new(94,8,35,34)),new(2,Role.Button,"Synthetic B",new(129,8,30,34))];
        protected override int SurfaceKind=>1;
        protected override int RenderingOptions=>1|(22<<8);
        protected override int Width=>174;
        protected override int Height=>52;
        protected override Control[] Controls=>items;
        protected override void Paint(ref Canvas c){NativeHandle=Handle;ready.Set();}
        protected override int? Pointer(uint m,int data,float x,float y){
            bool Own(nint h)=>h==Handle&&h!=0;
            void Remember(nint h){trail.Observe(h,Own(h),Environment.TickCount64);if(h!=0&&!Own(h))lastTask=TaskForegroundStamp.Capture(h);}
            string Key(int id)=>id==1?"A":"B";
            int Hit()=>Array.FindIndex(items,i=>i.Bounds.Contains(x,y));
            WindowInfo Target(){int thread=GetWindowThreadProcessId(owner,out int pid);return new(owner,pid,"fixture","fixture",thread);}
            if(m is 0x2a3 or 0x215 or 8 or 0x201 or 0x205 or 0x100 or 0x8014 or 0x8066)middleTask.Cancel();
            if(m==0x200)middleTask.Move(x,y,data);
            if(m is 0x207 or 0x208){
                bool allowed=!MacMode&&held==null&&Pressed<0;
                int index=allowed?Hit():-1;
                Pin? app=index>=0?new(Key(index+1),Key(index+1),Key(index+1)):null;
                if(m==0x207){
                    MiddleDowns++;
                    middleTask.Begin(allowed,app,index+1,index>=0?items[index].Bounds:default,data,Environment.TickCount64);
                }else if(middleTask.Release(allowed,app,index+1,x,y,data,Environment.TickCount64))MiddleActivations++;
                return 0;
            }
            if(m==0x21){
                var h=GetActiveWindow();Remember(h);long now=Environment.TickCount64;press.Observe(h,now);
                // Driver's exact synthetic activation hit is A; actual Dock
                // resolves its preactivation tile from the physical cursor.
                activation=TaskActivationEvidence.Capture("A",now,trail);return 0;
            }
            if(m==0x201){
                pending=null;released=null;int i=Hit();var h=GetActiveWindow();Remember(h);long now=Environment.TickCount64;
                pressedForeground=press.Consume(h,Handle,now,lastTask);
                held=i<0?null:new(Key(items[i].Id),items[i].Id,items[i].Bounds,now,TaskForegroundStamp.Capture(pressedForeground),
                    i==0?activation.Match("A",Target(),now):default,h,PreactivationExact:i==0&&activation.IsCurrent("A",Target(),now));
                activation=default;
            }
            if(m==0x202){
                int hit=Hit();var stamp=held;held=null;
                released=hit>=0&&stamp is {} value&&value.Confirms(Key(items[hit].Id),items[hit].Id,x,y)?value with{ReleasedAt=Environment.TickCount64}:null;
                if(stamp!=null&&released==null)Pressed=-1;
            }
            if(m==0x215){held=null;activation=default;}
            if(m!=0x8003)return null;
            if(data==1){
                ShowWindow(owner,9);ShowWindow(other,5);ShowWindow(third,5);SetActiveWindow(owner);SetFocus(owner);Remember(owner);
                int thread=GetWindowThreadProcessId(owner,out int pid);
                InitialReady=Valid(new(owner,pid,"fixture","fixture",thread));
                LastAction=WinSwitch.None;Activations=0;pending=null;held=released=null;activation=default;MacMode=false;minimizeBeforeRequest=false;
                middleTask.Cancel();MiddleDowns=MiddleActivations=0;
                items[0]=items[0] with{Bounds=new(94,8,35,34)};items[1]=items[1] with{Bounds=new(129,8,30,34)};
            }
            if(data==2){SetActiveWindow(other);SetFocus(other);Remember(other);}
            if(data==3){SetActiveWindow(owner);SetFocus(owner);Remember(owner);}
            if(data==4){
                DockTilePress.UpdateHitbox(items,0,new(94,8,26,34),held);
                DockTilePress.UpdateHitbox(items,1,new(120,8,39,34),held);
            }
            if(data==5){SetActiveWindow(third);SetFocus(third);Remember(third);}
            if(data==6){MacMode=true;middleTask.Cancel();}
            if(data==7){ShowWindow(owner,6);SetActiveWindow(other);SetFocus(other);Remember(other);}
            if(data==8)minimizeBeforeRequest=true;
            if(pending is {} p){
                var decision=TaskClickReturn.Decide(p.Window,p.Before,p.Interruption,GetActiveWindow(),Own(GetActiveWindow()),Environment.TickCount64>=p.Deadline);
                if(decision!=TaskReturnDecision.Wait){pending=null;Perform(p.Window,decision,p.Before);}
            }
            Read=(GetActiveWindow(),IsIconic(owner));return 1;
        }
        void Perform(WindowInfo view,TaskReturnDecision decision,TaskForegroundStamp before){
            if(decision is not (TaskReturnDecision.Minimize or TaskReturnDecision.MinimizeWithoutActivation or TaskReturnDecision.Activate))return;
            if(minimizeBeforeRequest){minimizeBeforeRequest=false;ShowWindow(owner,6);}
            LastAction=decision==TaskReturnDecision.Activate?Desktop.Switch(view,null,h=>{SetActiveWindow(h);return GetActiveWindow()==h;}):
                Desktop.MinimizeTask(view,before,decision==TaskReturnDecision.MinimizeWithoutActivation);
            Activations++;
        }
        protected override void Activate(int id){
            if(id!=1)return;
            int thread=GetWindowThreadProcessId(owner,out int pid);
            var view=new WindowInfo(owner,pid,"fixture","fixture",thread);
            if(released is not {} click)return;
            released=null;
            var decision=TaskClickReturn.Initial(view,click,GetActiveWindow(),h=>h==Handle&&h!=0,Environment.TickCount64,!MacMode);
            if(decision.Decision==TaskReturnDecision.Wait)
                pending=(view,decision.Before,decision.Interruption,click.ReleasedAt+TaskClickReturn.WaitMs);
            else Perform(view,decision.Decision,decision.Before);
        }
        protected override void Change(int id,int value){}
        protected override bool Shortcut(int key)=>false;
    }
}
