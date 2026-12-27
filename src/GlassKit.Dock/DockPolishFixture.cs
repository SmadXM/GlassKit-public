using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace GlassKit.Dock;

// CLI-only: all windows belong to a newly named non-input desktop and receive
// only targeted SendMessage traffic. No SwitchDesktop/SendInput/shell services.
static class DockPolishFixture
{
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint mode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint desktop);
    [DllImport("user32")]static extern nint GetThreadDesktop(uint id);
    [DllImport("kernel32",EntryPoint="GetCurrentThreadId")]static extern uint ThreadId();
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32")]static extern nint GetActiveWindow();
    [DllImport("user32")]static extern nint SetActiveWindow(nint hwnd);
    [DllImport("user32")]static extern nint GetFocus();
    [DllImport("user32")]static extern nint SetFocus(nint hwnd);
    [DllImport("user32")]static extern bool ShowWindow(nint hwnd,int how);
    [DllImport("user32")]static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32",SetLastError=true)]static extern nint SendMessageTimeoutW(nint hwnd,uint msg,nint wp,nint lp,uint flags,uint ms,out nint value);

    internal static int Run(string directory){
        var folder=Path.GetFullPath(directory);
        Directory.CreateDirectory(folder);
        var log=new List<string>();
        bool ok=true;
        void Check(string n,bool p){lock(log){log.Add((p?"PASS ":"FAIL ")+n);ok&=p;}}
        try{
            DockWaveHitFixture.Run(Check);
            Native(Check,detail=>{lock(log)log.Add("TRACE "+detail);});
            OwnerBoundaries(Check);
            Utility(folder,Check);
            AppHighlightIdentity(Check);
            foreach(bool light in new[]{false,true})new AppHighlightPanel(light).Export(Path.Combine(folder,light?"AppHighlight-Pearl.png":"AppHighlight-Twilight.png"));
            UtilityComposition(Check,detail=>log.Add("TRACE "+detail));
            Card.ReviewLanguageOptics(folder);
            Check("locale divider and row offsets, with production PNGs at 96 and 144 DPI",Card.ReviewLanguages()&&
                File.Exists(Path.Combine(folder,"Native-Dock-Languages-Liquid-Dark-Glass-96.png"))&&
                File.Exists(Path.Combine(folder,"Native-Dock-Languages-Liquid-Dark-Glass-144.png")));
        }catch(Exception e){Check(e.ToString(),false);}
        log.Add("LIMIT: direct messages with real native hit dispatch and show state on a private desktop; queue-local activation, not physical foreground or cross-process user app behaviour.");
        log.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(folder,"DockPolish.txt"),log);
        return ok?0:6;
    }

    static void OwnerBoundaries(Action<string,bool> check){
        // Use the exact same resolver with explicit hostile/stale observations:
        // no real third-party window is ever opened, queried or sent a message.
        check("foreign PID is never crossed, even when the ultimate root is ours",
            SelectTaskOwner(100,h=>h==100?new(200,10,true,false):h==200?new(300,20,true,true):new(0,10,true,false))==100);
        check("unknown owner, invisible root or cycle conservatively keep the foreground HWND",
            SelectTaskOwner(100,h=>h==100?new(200,10,true,false):default)==100&&
            SelectTaskOwner(100,h=>h==100?new(200,10,true,false):new(0,10,false,false))==100&&
            SelectTaskOwner(100,h=>h==100?new(200,10,true,false):new(200,10,true,false))==100&&
            SelectTaskOwner(100,h=>new(h+1,10,true,false))==100);
        check("visible independent owner stops at itself and does not inspect its owner",
            SelectTaskOwner(100,h=>h==100?new(200,10,true,false):h==200?new(300,10,true,true):
                throw new InvalidOperationException("Crossed the independent task boundary"))==200);
    }

    static void AppHighlightIdentity(Action<string,bool> check){
        // Model the exact active visual identity independent of cards:
        // genuine self-owned focus can borrow only the existing verified stamp.
        nint active=Dock.VisualTaskTarget(100,false,200,101);
        var multi=new Tile(new("fixture","Group","fixture"),[new(101,20,"A","fixture"),new(102,20,"B","fixture")],true);
        var other=new Tile(new("other","Other","other"),[new(200,21,"C","other")],true);
        check("app highlight follows normalized real foreground group, never the remembered unrelated task",
            active==101&&Dock.VisualTaskActive(multi,active,_=>true)&&!Dock.VisualTaskActive(other,active,_=>true));
        check("running tile and stale HWND do not become active just from selection",
            !Dock.VisualTaskActive(other,0,_=>true)&&!Dock.VisualTaskActive(multi,101,_=>false));
        check("genuine own chrome uses only verified prior task; zero/stale prior has no highlight",
            Dock.VisualTaskTarget(300,true,102,0)==102&&Dock.VisualTaskTarget(300,true,0,101)==0&&Dock.VisualTaskTarget(0,true,102,101)==0);
        check("unrelated foreground overrides verified prior, preserving actual click semantics",
            Dock.VisualTaskTarget(200,false,102,200)==200&&!Dock.VisualTaskActive(multi,200,_=>true));
    }
    sealed class AppHighlightPanel(bool light):Panel{
        protected override int SurfaceKind=>1;
        protected override int Width=>228;
        protected override int Height=>52;
        protected override int RenderingOptions=>22<<8;
        protected override Control[] Controls=>[];
        protected override void Paint(ref Canvas c){
            var palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,light,contrast:false);
            for(int i=0;i<4;i++){
                float x=30+i*56;
                bool front=i==2,hovered=i is 0 or 1,focused=i==3,magnify=i!=1;
                Dock.PaintAppLens(ref c,new(x-20,7,40,Height-14),front,hovered,focused,magnify,palette.Accent,palette.Recess);
                // Synthetic glyph only; production wave size/input are unchanged.
                float size=i==0?39:26;
                c.Add(Shape.Fill,new(x-size/2,Math.Max(1,39-size),size,size),5,palette.Text);
                Dock.PaintAppIndicator(ref c,x,Height,false,front,palette.Accent,palette.Text);
            }
        }
        public void Export(string path){Light=light;WriteReviewPng(path,96);}
        protected override void Activate(int id){}
        protected override void Change(int id,int value){}
        protected override bool Shortcut(int key)=>false;
    }
    static void Native(Action<string,bool> check,Action<string> trace){
        string id="GlassKitPolishReview-"+Guid.NewGuid().ToString("N");
        nint desktop=CreateDesktopW(id,0,0,0,0xC7,0);
        if(desktop==0)throw new IOException("Cannot create isolated desktop: "+Marshal.GetLastWin32Error());
        using var registered=new ManualResetEventSlim();
        ClickPanel? panel=null;
        Exception? error=null;
        var worker=new Thread(()=>{
            try{
                Enter(desktop,id);
                using var owner=Window("Synthetic application",40);
                using var other=Window("Different synthetic application",270);
                using var popup=Window("Synthetic owned popup",150,owner.Handle);
                using var independent=Window("Independent task owned by the main test window",390,owner.Handle,appWindow:true);
                using var dialog=Window("Dialog owned by the independent task",440,independent.Handle);
                panel=new ClickPanel(owner.Handle,other.Handle,popup.Handle,independent.Handle,dialog.Handle,registered);
                // HwndSource has created the private worker queue. Use the same
                // hosted startup path as Dock.Show, which initializes face.dock
                // before the 52-DIP layout is validated by the native renderer.
                long anchor=(600L<<32)|500u;
                if(!PostThreadMessageW(panel.Thread,0x8032,6,(nint)anchor))
                    throw new IOException("Could not queue isolated hosted show: "+Marshal.GetLastWin32Error());
                int result=panel.Run(solid:true,test:true,hidden:true,hosted:true);
                if(result!=0)throw new IOException($"Native fixture returned 0x{result:X8}");
            }catch(Exception e){error=e;registered.Set();}
        }){IsBackground=true,Name="GlassKit polish private native window"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();
        Exception? driverError=null;
        var driver=new Thread(()=>{
            try{
                Enter(desktop,id);
                if(!registered.Wait(6000)||panel is not { NativeHandle: not 0 } p)
                    throw new IOException("Private native Dock did not start",error);
                check("private non-input desktop established before HWND creation",true);
                nint Msg(uint message,nint w=0,nint l=0){
                    if(SendMessageTimeoutW(p.NativeHandle,message,w,l,2,1800,out nint result)==0)
                        throw new IOException($"Private message {message:X} timed out ({Marshal.GetLastWin32Error()})");
                    return result;
                }
                nint P(int x,int y)=>(nint)(((uint)(ushort)y<<16)|(ushort)x);
                Msg(0x8003,0); // ensures the renderer completed the initial layout, not just first Paint
                var dpi=GetDpiForWindow(p.NativeHandle);
                double s=Math.Max(96u,dpi)/96d;
                nint hit=P((int)Math.Round(111*s),(int)Math.Round(24*s));
                nint outside=P((int)Math.Round(70*s),(int)Math.Round(24*s));
                if(!GetWindowRect(p.NativeHandle,out var window))throw new IOException("Private Dock rectangle unavailable");
                check("native hit test accepts the fixture app cell",Msg(0x84,0,P(window.L+(int)(111*s),window.T+(int)(24*s)))==1);
                var actions=new List<WinSwitch>();
                void Click(bool app=true){
                    Msg(0x8003,0); // capture active/focused HWND on the window's own UI thread
                    var before=p.Read;
                    nint decision=Msg(0x21,0,0x02010001); // HTCLIENT + WM_LBUTTONDOWN
                    Msg(0x8003,0);var after=p.Read;
                    check($"mouse activation stays passive before click {actions.Count+1}",decision==3&&after.Active==before.Active&&after.Focus==before.Focus);
                    nint coords=app?hit:outside;
                    Msg(0x201,1,coords);Msg(0x202,0,coords);
                    Msg(0x8003,0);
                    actions.Add(p.LastAction);
                    trace($"click action {p.LastAction}, active={p.Read.Active:X}, owner={p.Owner:X}, iconic={p.Read.Iconic}, activations={p.Activations}, {p.ActionDetails}");
                }
                bool WaitIconic(bool expected){
                    var until=Environment.TickCount64+1800;
                    do{Msg(0x8003,0);if(p.Read.Iconic==expected)return true;Thread.Sleep(10);}while(Environment.TickCount64<until);
                    return false;
                }
                Msg(0x8003,1); // unrelated application foreground in the isolated queue, not physical user input
                check("private task HWND is visible and valid before first click (no implicit startup show state)",p.InitialReady);
                Click(false);
                check("untargeted native click issues no window action",p.Activations==0&&!p.Read.Iconic);
                Click();
                check("first real hit only activates the sole test window",actions[^1]==WinSwitch.Activate&&p.Read.Active==p.Owner&&!p.Read.Iconic);
                Click();
                check("next hit requests and actually minimizes the same window",actions[^1]==WinSwitch.Minimize&&WaitIconic(true));
                Click();
                check("third hit requests and actually restores it",actions[^1]==WinSwitch.Restore&&WaitIconic(false));
                // The old native fixture assumed the task stays foreground between
                // all clicks. A real Dock-owned surface can hold keyboard focus
                // before the next physical WM_MOUSEACTIVATE is even sent.
                Msg(0x8003,4);
                check("the previous foreground-equals-task rule chooses Activate in the same own-shell focus sequence",p.BaselineOwnFocusWouldActivate);
                check("fixture Dock owns focus after genuine native transfer from the sole task",
                    p.Read.Active==p.NativeHandle&&p.Read.Focus==p.NativeHandle);
                Click();
                check("repeated LMB while Dock itself holds focus minimizes the last genuine active task",
                    actions[^1]==WinSwitch.Minimize&&WaitIconic(true));
                if(p.Read.Iconic){Click();check("own-focus cycle restores the task",actions[^1]==WinSwitch.Restore&&WaitIconic(false));}
                Msg(0x8003,5);
                Click();
                check("real unrelated foreground overrides the remembered task, so click activates and never minimizes",
                    actions[^1]==WinSwitch.Activate&&!p.Read.Iconic);
                check("stale PID/thread and destroyed HWND cannot borrow active-task state",p.CheckStamps);
                Msg(0x8003,3);
                check("three actual HWNDs: dialog resolves to nearest visible independent task, not its main owner",
                    p.Read.Active==p.Dialog&&NormalizeAppWindow(p.Dialog)==p.Independent&&NormalizeAppWindow(p.Independent)==p.Independent);
                Click();
                var childUntil=Environment.TickCount64+1800;
                do{Msg(0x8003,0);if(p.Read.IndependentIconic)break;Thread.Sleep(10);}while(Environment.TickCount64<childUntil);
                check("independent dialog's real hit minimizes B, never A",
                    actions[^1]==WinSwitch.Minimize&&p.Read.IndependentIconic&&!p.Read.Iconic);
                Msg(0x8003,2); // same-process owned popup; not an independently listed APPWINDOW
                check("owned-popup regression reproduced: raw foreground differs but root belongs to the same window",
                    p.Read.Active==p.Popup&&NormalizeAppWindow(p.Popup)==p.Owner&&PlanSwitch(true,false,p.Popup==p.Owner)==WinSwitch.Activate);
                Click();
                check("the owned popup's task button minimizes, instead of reactivating the owner",actions[^1]==WinSwitch.Minimize&&WaitIconic(true));
                check("multi-window hover/click policy unchanged",!Dock.GroupClickDismiss(true,false)&&Dock.GroupClickDismiss(true,true)&&!Dock.GroupClickDismiss(false,true));
            }catch(Exception e){driverError=e;}
            finally{if(panel is {} p)PostThreadMessageW(p.Thread,0x12,0,0);}
        }){IsBackground=true,Name="GlassKit polish private driver"};
        try{
            driver.Start();
            if(!driver.Join(21500))throw new IOException("Private driver deadline");
            if(panel!=null)PostThreadMessageW(panel.Thread,0x12,0,0);
            if(!worker.Join(3500))throw new IOException("Private native loop did not exit");
            if(driverError!=null)throw driverError;
            if(error!=null)throw error;
        }finally{
            if(!driver.IsAlive&&!worker.IsAlive)CloseDesktop(desktop);
        }
    }
    static void Enter(nint desktop,string name){
        if(!SetThreadDesktop(desktop))throw new IOException("Cannot bind isolated desktop: "+Marshal.GetLastWin32Error());
        var actual=new StringBuilder(160);
        if(!GetUserObjectInformationW(GetThreadDesktop(ThreadId()),2,actual,actual.Capacity*2,out _)||actual.ToString()!=name)
            throw new IOException("Named isolation was not verified before window operations");
    }
    static HwndSource Window(string label,int x,nint owner=0,bool appWindow=false)=>new(new HwndSourceParameters(label){
        Width=200,Height=85,PositionX=x,PositionY=60,ParentWindow=owner,
        WindowStyle=owner==0?0x10CF0000:unchecked((int)0x80C00000),
        ExtendedWindowStyle=appWindow?0x00040000:0
    });

    sealed class ClickPanel(nint owner,nint other,nint popup,nint independent,nint dialog,ManualResetEventSlim ready):Panel
    {
        WindowPressSnapshot press;
        TaskForegroundStamp lastTask;
        nint pressedForeground;
        bool independentTarget;
        public nint NativeHandle{get;private set;}
        public nint Owner=>owner;
        public nint Popup=>popup;
        public nint Independent=>independent;
        public nint Dialog=>dialog;
        public int Thread{get;}=GetCurrentThreadId();
        public int Activations{get;private set;}
        public bool InitialReady{get;private set;}
        public bool BaselineOwnFocusWouldActivate{get;private set;}
        public string ActionDetails{get;private set;}="";
        public bool CheckStamps{get;private set;}
        public WinSwitch LastAction{get;private set;}
        public (nint Active,nint Focus,bool Iconic,bool IndependentIconic) Read{get;private set;}
        readonly Control[] items=[new(1,Role.Button,"Synthetic task",new(94,8,35,34))];
        protected override int SurfaceKind=>1;
        protected override int RenderingOptions=>1|(22<<8);
        protected override int Width=>146;
        protected override int Height=>52;
        protected override Control[] Controls=>items;
        protected override void Paint(ref Canvas c){
            NativeHandle=Handle;
            ready.Set();
        }
        protected override int? Pointer(uint m,int data,float x,float y){
            void Remember(nint h){if(h!=0&&h!=Handle)lastTask=TaskForegroundStamp.Capture(h);}
            if(m==0x21){var h=GetActiveWindow();Remember(h);press.Observe(h,Environment.TickCount64);return 0;}
            if(m==0x201){var h=GetActiveWindow();Remember(h);pressedForeground=press.Consume(h,Handle,Environment.TickCount64,lastTask);}
            if(m!=0x8003)return null;
            if(data==1){
                // STARTUPINFO may intentionally request hidden launch for the test
                // process, and HwndSource's WS_VISIBLE alone is not reliable for its
                // initial first HWND. Establish both actual visible windows.
                bool initiallyVisible=IsWindowVisible(owner);
                int initialThread=GetWindowThreadProcessId(owner,out int initialPid);
                bool initiallyValid=Valid(new(owner,initialPid,"fixture","fixture",initialThread));
                ShowWindow(owner,5);ShowWindow(other,5);SetActiveWindow(other);SetFocus(other);
                int thread=GetWindowThreadProcessId(owner,out int pid);
                InitialReady=Valid(new(owner,pid,"fixture","fixture",thread))&&GetActiveWindow()==other;
                ActionDetails=$"owner initially visible={initiallyVisible}, initially valid={initiallyValid}, after explicit show valid={InitialReady}";
            }
            if(data==2){independentTarget=false;ShowWindow(popup,5);SetActiveWindow(popup);SetFocus(popup);}
            if(data==4){
                independentTarget=false;ShowWindow(owner,9);SetActiveWindow(owner);SetFocus(owner);Remember(GetActiveWindow());
                SetActiveWindow(Handle);SetFocus(Handle);
                int thread=GetWindowThreadProcessId(owner,out int pid);
                bool live=Valid(new(owner,pid,"fixture","fixture",thread));
                BaselineOwnFocusWouldActivate=PlanSwitch(live,IsIconic(owner),NormalizeAppWindow(GetActiveWindow())==owner)==WinSwitch.Activate;
            }
            if(data==5){
                ShowWindow(owner,9);SetActiveWindow(owner);SetFocus(owner);Remember(GetActiveWindow());
                var valid=lastTask;var test=new WindowPressSnapshot();
                test.Observe(Handle,100);
                bool stalePid=test.Consume(Handle,Handle,110,valid with{Pid=valid.Pid+1})==0;
                test.Observe(Handle,120);
                bool staleThread=test.Consume(Handle,Handle,130,valid with{Thread=valid.Thread+1})==0;
                test.Observe(owner,140);
                bool superseded=test.Consume(other,Handle,150,valid)==other;
                bool oldUnknown=test.Consume(0,Handle,2000,valid)==0;
                // The exact recognized card/menu HWND may borrow the task;
                // the same real HWND, not marked as our chrome, may not.
                test.Observe(other,170);
                bool ownedPopup=test.Consume(other,Handle,180,valid,h=>h==other)==owner;
                TaskForegroundStamp vanished;
                using(var temporary=Window("Synthetic destroyed stamp",680)){ShowWindow(temporary.Handle,5);vanished=TaskForegroundStamp.Capture(temporary.Handle);}
                bool destroyed=vanished.Window!=0&&vanished.Current==0;
                CheckStamps=stalePid&&staleThread&&superseded&&oldUnknown&&ownedPopup&&destroyed;
                SetActiveWindow(other);SetFocus(other);
            }
            if(data==3){
                independentTarget=true;ShowWindow(independent,5);ShowWindow(dialog,5);SetActiveWindow(dialog);SetFocus(dialog);
            }
            Read=(GetActiveWindow(),GetFocus(),IsIconic(owner),IsIconic(independent));return 1;
        }
        protected override void Activate(int id){
            if(id!=1)return;
            nint target=independentTarget?independent:owner;
            int thread=GetWindowThreadProcessId(target,out int pid);
            var view=new WindowInfo(target,pid,"fixture","fixture",thread);
            bool valid=Valid(view);
            nint before=GetActiveWindow();
            bool accepted=false;
            LastAction=Desktop.Switch(view,pressedForeground,h=>{SetActiveWindow(h);return accepted=GetActiveWindow()==h;});
            ActionDetails=$"target={target:X}, press={pressedForeground:X}, before={before:X}, valid={valid}, activate accepted={accepted}";
            Activations++;
        }
        protected override void Change(int id,int value){}
        protected override bool Shortcut(int key)=>false;
    }

    static void Utility(string folder,Action<string,bool> check){
        var wave=new UtilityHover();
        const int height=52;
        var startBox=Dock.UtilityHitbox(0,height);var searchBox=Dock.UtilityHitbox(89,height);
        check("fixed original Windows Start/Search hitboxes",startBox==new Box(5,3,39,46)&&searchBox==new Box(44,3,38,46)&&
            Dock.UtilityAt(43.99f,24,height)==0&&Dock.UtilityAt(44,24,height)==89&&Dock.UtilityAt(82,24,height)==-1);
        void Draw(string name)=>new UtilityPanel(wave.Start,wave.Search).Export(Path.Combine(folder,"Native-Dock-Utilities-"+name+".png"));
        Draw("Rest");
        wave.Aim(0,100,true);wave.Step(148);Draw("Start-Transition");
        float transit=wave.Start;
        wave.Step(245);Draw("Start-Hover");
        check("active timeline progresses from real transition to exact endpoint",transit>0&&transit<1&&wave.Start==1&&wave.Search==0&&!wave.Running);
        wave.Aim(89,300,true);wave.Step(360);Draw("Search-Transition");wave.Step(445);Draw("Search-Hover");
        check("handoff reverses Start and finishes Search",wave.Start==0&&wave.Search==1&&!wave.Running);
        wave.Aim(-1,500,true);wave.Step(555);Draw("Leave-Transition");wave.Step(645);Draw("Leave-Rest");
        check("leave reaches exact rest and stops timer",wave.Start==0&&wave.Search==0&&!wave.Running&&!wave.Step(700));
        var peak=Dock.MagnifyPeak(1);
        var sample=Dock.StartTile(0,height,1,peak);var left=Dock.StartTile(0,height,0,peak);
        var glyph=Dock.SearchGlyph(height,1,peak);
        foreach(float scale in new[]{1f,1.5f,1.75f}){
            bool Whole(float value)=>Math.Abs(value*scale-Math.Round(value*scale))<.001;
            foreach(float progress in new[]{0f,.4f,1f}){
                var tiles=Enumerable.Range(0,4).Select(i=>Dock.StartTile(i,height,progress,peak,scale)).ToArray();
                var gap=tiles[1].X-tiles[0].X-tiles[0].W;
                check($"Start reads as one tight window, with a narrow cross @ {scale:P0}, progress {progress:0.0}",
                    tiles[0].W>=8.5f&&gap>0&&gap<=2f&&gap<=tiles[0].W*.22f);
                check($"Start square grid has physical-pixel edges @ {scale:P0}, progress {progress:0.0}",
                    tiles.All(t=>Whole(t.X)&&Whole(t.Y)&&Whole(t.W)&&Whole(t.H)&&t.W==t.H)&&
                    tiles.Select(t=>t.W).Distinct().Count()==1&&
                    Math.Abs((tiles[1].X-tiles[0].X-tiles[0].W)-(tiles[2].Y-tiles[0].Y-tiles[0].H))<.001);
            }
        }
        foreach(float intensity in new[]{.45f,.53f,.60f,0f})foreach(float progress in new[]{0f,.4f,1f}){
            var g=Dock.SearchGlyph(height,progress,intensity);
            float distance=MathF.Sqrt(MathF.Pow(g.StemX-61,2)+MathF.Pow(g.StemY-(height/2f-2),2));
            // Native Shape.Line adds round caps of radius .9*scale, while
            // Shape.Outline is a 1.5-DIP stroke centered on the ring radius.
            float capInner=distance-.9f*g.Scale;
            check($"search stem begins outside clear lens, yet overlaps ring intensity={intensity:0.00} progress={progress:0.0}",
                capInner>=6*g.Scale-.75f-1e-4f&&capInner<6*g.Scale+.75f);
        }
        check("animated glyphs grow and remain inside their fixed horizontal targets",
            sample.W>left.W&&sample.X>=startBox.X&&Dock.StartTile(3,height,1,peak).X+sample.W<=startBox.X+startBox.W&&
            glyph.Lens.X>=searchBox.X&&glyph.EndX<=searchBox.X+searchBox.W);
        // Check the production D2D render, not merely the geometry helper:
        // corner pixels of all four filled quads must have the same exact opaque
        // color as their centers, including high-DPI and both themes.
        foreach(int dpi in new[]{96,144,168})foreach(bool light in new[]{false,true}){
            string png=Path.Combine(folder,$"Native-Dock-Start-Sharp-{(light?"Pearl":"Twilight")}-{dpi}.png");
            new UtilityPanel(1,0,dpi,light).Export(png);
            var decoder=System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(png,UriKind.Absolute),
                System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var image=new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0],System.Windows.Media.PixelFormats.Bgra32,null,0);
            byte[] pixels=new byte[image.PixelWidth*image.PixelHeight*4];image.CopyPixels(pixels,image.PixelWidth*4,0);
            uint Pixel(int x,int y){int pos=(y*image.PixelWidth+x)*4;return ((uint)pixels[pos+3]<<24)|((uint)pixels[pos+2]<<16)|((uint)pixels[pos+1]<<8)|pixels[pos];}
            float scale=dpi/96f;
            uint[] expected=[0xfff25022,0xff7fba00,0xff00a4ef,0xffffb900];
            bool sharp=true;
            for(int i=0;i<4;i++){
                var tile=Dock.StartTile(i,height,1,peak,scale);
                int x=(int)Math.Round(tile.X*scale),y=(int)Math.Round(tile.Y*scale),w=(int)Math.Round(tile.W*scale),h=(int)Math.Round(tile.H*scale);
                sharp&=Pixel(x,y)==expected[i]&&Pixel(x+w-1,y)==expected[i]&&Pixel(x,y+h-1)==expected[i]&&
                    Pixel(x+w-1,y+h-1)==expected[i]&&Pixel(x+w/2,y+h/2)==expected[i]&&
                    Pixel(x+w,y+h/2)!=expected[i]&&Pixel(x+w/2,y+h)!=expected[i];
            }
            check($"D2D rendered opaque square corners, equal colors, separated edges at {dpi} DPI {(light?"Pearl":"Twilight")}",sharp);
        }
        // A point in each glyph's negative space exposes only the shared island.
        // Both mouse hovers must leave that material exactly unchanged, while
        // keyboard focus retains a visible outline and the same clear interior.
        foreach(bool light in new[]{false,true}){
            string theme=light?"Pearl":"Twilight";
            string DrawState(string name,float start,float search,int focus=-1){
                string path=Path.Combine(folder,$"Native-Dock-Utilities-{theme}-{name}-168.png");
                new UtilityPanel(start,search,168,light,focus).Export(path);return path;
            }
            uint Read(string path,int x,int y){
                var decoder=System.Windows.Media.Imaging.BitmapDecoder.Create(new Uri(path,UriKind.Absolute),
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var bitmap=new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0],System.Windows.Media.PixelFormats.Bgra32,null,0);
                byte[] pixel=new byte[4];bitmap.CopyPixels(new System.Windows.Int32Rect(x,y,1,1),pixel,4,0);
                return BitConverter.ToUInt32(pixel);
            }
            string rest=DrawState("Rest",0,0), start=DrawState("Start",1,0), search=DrawState("Search",0,1);
            string focusStart=DrawState("StartFocus",0,0,0),focusSearch=DrawState("SearchFocus",0,0,89);
            const int startX=42,startY=45,searchX=106,searchY=42;
            check($"WIC {theme}: Start hover leaves the shared island unchanged",Read(rest,startX,startY)==Read(start,startX,startY));
            check($"WIC {theme}: Search hover leaves the shared island unchanged",Read(rest,searchX,searchY)==Read(search,searchX,searchY));
            foreach(var (path,progress) in new[]{(rest,0f),(search,1f)}){
                var (clear,joined)=SearchPixels((x,y)=>Read(path,x,y),1.75f,progress);
                check($"WIC {theme} search aperture clear and handle connected progress={progress}",clear&&joined);
            }
            check($"WIC {theme}: keyboard focus is an outline, not another filled hover lens",
                Read(rest,startX,startY)==Read(focusStart,startX,startY)&&Read(rest,searchX,searchY)==Read(focusSearch,searchX,searchY)&&
                Read(rest,42,19)!=Read(focusStart,42,19)&&Read(rest,106,19)!=Read(focusSearch,106,19));
        }
        wave.Aim(0,700,false);
        check("reduced motion/Eco are immediate static feedback, no animation timer",wave.Start==1&&!wave.Running&&Dock.StartTile(0,height,1,0)==Dock.StartTile(0,height,0,0));
    }
    static (bool Clear,bool Joined) SearchPixels(Func<int,int,uint> pixel,float dpi,float progress){
        var glyph=Dock.SearchGlyph(52,progress,Dock.MagnifyPeak(1));
        float cx=61*dpi,cy=24*dpi,inner=(6*glyph.Scale-.75f)*dpi;
        uint background=pixel((int)cx,(int)cy);
        bool clear=true,joined=true;
        // Sample only pixels lying completely inside the circular aperture;
        // the adjacent antialiased ring pixel is intentionally not forbidden.
        for(int y=(int)cy;y<cy+inner;y++)for(int x=(int)cx;x<cx+inner;x++){
            float dx=x+.5f-cx,dy=y+.5f-cy;
            if(MathF.Sqrt(dx*dx+dy*dy)+.707107f<inner)clear&=pixel(x,y)==background;
        }
        // Every centerline pixel from the actual ring to the diagonal's tip
        // must contain ink. A shifted-but-disconnected tail fails this test.
        for(float d=6*glyph.Scale*dpi;d<=10*glyph.Scale*MathF.Sqrt(2)*dpi;d+=.5f){
            float diagonal=d/MathF.Sqrt(2);
            joined&=pixel((int)(cx+diagonal),(int)(cy+diagonal))!=background;
        }
        return (clear,joined);
    }
    static void UtilityComposition(Action<string,bool> check,Action<string> trace){
        string name="GlassKitStartCompositionReview-"+Guid.NewGuid().ToString("N");
        nint desktop=CreateDesktopW(name,0,0,0,0xC7,0);
        if(desktop==0)throw new IOException("Cannot create isolated composition desktop");
        using var ready=new ManualResetEventSlim();
        CompositionUtilityPanel? panel=null;
        Exception? error=null;
        var worker=new Thread(()=>{
            try{
                Enter(desktop,name);
                using var queue=Window("Private queue",20);
                panel=new(ready);
                long anchor=(600L<<32)|500u;
                if(!PostThreadMessageW(panel.Thread,0x8032,6,(nint)anchor))throw new IOException("Unable to queue private show");
                int result=panel.Run(test:true,hidden:true,hosted:true);
                if(result!=0)throw new IOException($"Native composition fixture result {result:X}");
            }catch(Exception e){error=e;ready.Set();}
        }){IsBackground=true,Name="Start GPU review"};
        worker.SetApartmentState(ApartmentState.STA);worker.Start();
        var driver=new Thread(()=>{
            try{
                Enter(desktop,name);
                if(!ready.Wait(8000)||panel is not { NativeHandle: not 0 } p)throw new IOException("Private GPU panel did not start",error);
                nint Msg(uint message,nint w=0,nint l=0){
                    if(SendMessageTimeoutW(p.NativeHandle,message,w,l,2,2500,out nint result)==0)
                        throw new IOException($"Private GPU message {message:X} timed out");
                    return result;
                }
                foreach(bool light in new[]{false,true})foreach(int dpi in new[]{96,120,144,168}){
                    Msg(0x8003,light?1:2);
                    float scale=dpi/96f;
                    Msg(0x8005,dpi);
                    int pad=(int)Msg(0x8008);
                    check($"actual native compositor HWND active at {dpi} DPI",pad==(int)Math.Round(32*scale)&&(int)Msg(0x800a)==dpi);
                    nint P(int x,int y)=>(nint)(((uint)(ushort)y<<16)|(ushort)x);
                    uint startBackground=0,searchBackground=0;
                    foreach(int mode in new[]{0,1,2}){
                        bool hover=mode==1;
                        if(mode!=0)Msg(0x200,0,P(pad+(int)Math.Round((hover?24.5:61)*scale),pad+(int)Math.Round(26*scale)));
                        else Msg(0x8003,0); // explicit test-only leave; the physical cursor never moves
                        Thread.Sleep(40);
                        check($"native mouse route settles at {dpi} DPI light={light} mode={mode}",p.Start==(hover?1:0)&&p.Search==(mode==2?1:0));
                        nint hr=Msg(0x8018);
                        trace($"DComp actual overlay readback {dpi} DPI light={light} mode={mode}: 0x{(uint)hr:X8}");
                        if(hr!=0){check("actual GPU overlay pixel readback",false);continue;}
                        uint Pixel(int x,int y)=>unchecked((uint)Msg(0x8019,x,y));
                        uint startPixel=Pixel((int)Math.Floor(24.5*scale),(int)Math.Floor(26*scale));
                        uint searchPixel=Pixel((int)Math.Floor(61*scale),(int)Math.Floor(24*scale));
                        if(mode==0){startBackground=startPixel;searchBackground=searchPixel;}
                        if(mode==1)check($"GPU Start hover retains shared island at {dpi} DPI light={light}",startBackground==startPixel);
                        if(mode==2)check($"GPU Search hover retains shared island at {dpi} DPI light={light}",searchBackground==searchPixel);
                        if(mode!=1){
                            var (clear,joined)=SearchPixels(Pixel,scale,mode==2?1f:0f);
                            check($"GPU search aperture clear at {dpi} DPI light={light} mode={mode}",clear);
                            check($"GPU search handle joined at {dpi} DPI light={light} mode={mode}",joined);
                        }
                        uint[] colors=hover?[0xfff25022,0xff7fba00,0xff00a4ef,0xffffb900]:Enumerable.Repeat(0xff000000u|p.Ink,4).ToArray();
                        bool sharp=true;
                        var peak=Dock.MagnifyPeak(1);
                        var tiles=Enumerable.Range(0,4).Select(i=>Dock.StartTile(i,52,hover?1:0,peak,scale)).ToArray();
                        for(int i=0;i<4;i++){
                            var tile=tiles[i];int x=(int)Math.Round(tile.X*scale),y=(int)Math.Round(tile.Y*scale);
                            int w=(int)Math.Round(tile.W*scale),h=(int)Math.Round(tile.H*scale);
                            sharp&=Pixel(x,y)==colors[i]&&Pixel(x+w-1,y)==colors[i]&&Pixel(x,y+h-1)==colors[i]&&
                                Pixel(x+w-1,y+h-1)==colors[i]&&Pixel(x+w/2,y+h/2)==colors[i]&&Pixel(x+w,y+h/2)!=colors[i];
                        }
                        check($"real DComp overlay pixels opaque and sharp at {dpi} DPI light={light} mode={mode}",sharp);
                    }
                    // Read the same production app-lens/indicator commands on the private
                    // DComp surface; no user app or physical pointer is touched.
                    (uint Body,uint Outline,uint WideMarker,uint CenterMarker) AppPixels(int flags){
                        Msg(0x8003,10+flags);
                        if(Msg(0x8018)!=0)throw new IOException("App highlight overlay readback failed.");
                        uint Pixel(float x,float y)=>unchecked((uint)Msg(0x8019,(int)Math.Floor(x*scale),(int)Math.Floor(y*scale)));
                        // Fractional DPI can place the antialiased 1.5-DIP outline
                        // between integer samples. Hash a narrow strip spanning both
                        // sides of the physical edge; body sample remains separate.
                        uint edge=2166136261;
                        for(int x=(int)Math.Floor(107*scale);x<=(int)Math.Ceiling(110*scale);x++)
                            edge=unchecked((edge^unchecked((uint)Msg(0x8019,x,(int)Math.Floor(26*scale))))*16777619);
                        return(Pixel(111,26),edge,Pixel(124,46),Pixel(128,46));
                    }
                    var baseline=AppPixels(8); // magnify on, inactive and no pointer/focus
                    var hoverMagnify=AppPixels(8|1|2); // hover opened the app preview
                    check($"app hover/open with magnification: no backing or active marker {dpi} light={light}",
                        hoverMagnify==baseline);
                    var hoverNoMagnify=AppPixels(1); // pointer alone, preview not yet open
                    check($"app hover without magnification: visible lens, same running marker {dpi} light={light}",
                        hoverNoMagnify.Body!=baseline.Body&&hoverNoMagnify.WideMarker==baseline.WideMarker&&hoverNoMagnify.CenterMarker==baseline.CenterMarker);
                    var openNoHover=AppPixels(2);
                    check($"app opened preview without pointer is not active {dpi} light={light}",openNoHover==baseline);
                    var activeMagnify=AppPixels(8|16);
                    var activeNoMagnify=AppPixels(16);
                    check($"true active app has persistent lens and indicator regardless magnification {dpi} light={light}",
                        activeMagnify==activeNoMagnify&&activeMagnify.Body!=baseline.Body&&activeMagnify.WideMarker!=baseline.WideMarker);
                    var focusMagnify=AppPixels(8|4);
                    trace($"app focus pixels base {baseline} focus {focusMagnify}");
                    check($"inactive keyboard focus is an outline only {dpi} light={light}",
                        focusMagnify.Body==baseline.Body&&focusMagnify.Outline!=baseline.Outline&&focusMagnify.WideMarker==baseline.WideMarker);
                    var focusNoMagnify=AppPixels(4);
                    check($"keyboard focus is preserved without magnification {dpi} light={light}",focusMagnify==focusNoMagnify);
                }
            }catch(Exception e){error=e;}
            finally{if(panel!=null)PostThreadMessageW(panel.Thread,0x12,0,0);}
        }){IsBackground=true,Name="Private GPU driver"};
        try{
            driver.Start();if(!driver.Join(30000))throw new IOException("Private GPU driver deadline");
            if(!worker.Join(4000))throw new IOException("Private GPU loop deadline");
            if(error!=null)throw error;
        }finally{if(!driver.IsAlive&&!worker.IsAlive)CloseDesktop(desktop);}
    }
    sealed class CompositionUtilityPanel(ManualResetEventSlim ready):Panel{
        UtilityHover wave;
        int tileFlags=8;
        SurfaceInk palette=>GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,Light,contrast:false);
        public int Thread{get;}=GetCurrentThreadId();
        public nint NativeHandle{get;private set;}
        public float Start=>wave.Start;
        public float Search=>wave.Search;
        public uint Ink=>palette.Text;
        protected override int SurfaceKind=>1;
        protected override int Width=>165;
        protected override int Height=>52;
        protected override int RenderingOptions=>22<<8;
        protected override Control[] Controls=>[];
        protected override void Paint(ref Canvas c){
            NativeHandle=Handle;
            Dock.PaintUtilities(ref c,Height,wave.Start,wave.Search,Dock.MagnifyPeak(1),palette.Text,palette.Accent,palette.Recess,dpiScale:DpiScale);
            // The open-preview bit (2) is deliberately not input to the
            // production painter: only active, hover, keyboard focus and magnify.
            bool active=(tileFlags&16)!=0,hovered=(tileFlags&1)!=0,focused=(tileFlags&4)!=0,magnify=(tileFlags&8)!=0;
            Dock.PaintAppLens(ref c,new(108,7,40,Height-14),active,hovered,focused,magnify,palette.Accent,palette.Recess);
            c.Add(Shape.Fill,new(115,13,26,26),5,palette.Text);
            Dock.PaintAppIndicator(ref c,128,Height,false,active,palette.Accent,palette.Text);
            ready.Set();
        }
        protected override int? Pointer(uint m,int data,float x,float y){
            // Actual native WM_MOUSEMOVE uses the production hitbox. The inactive
            // private desktop generates an unsolicited WM_MOUSELEAVE, so this
            // fixture holds the deterministically advanced tween until explicit leave.
            if(m==0x2a3)return 0;
            if(m==0x8003&&data>=10){tileFlags=data-10;return 1;}
            if(m==0x8003&&data!=0)Light=data==1;
            if(m is 0x200 or 0x8003){long now=Environment.TickCount64;wave.Aim(m==0x200?Dock.UtilityAt(x,y,Height):-1,now,true);wave.Step(now+UtilityHover.TransitionMs);return 1;}
            return null;
        }
        protected override bool AnimationFrame()=>wave.Step(Environment.TickCount64);
        protected override void Activate(int id){}
        protected override void Change(int id,int value){}
        protected override bool Shortcut(int key)=>false;
    }
    sealed class UtilityPanel(float start,float search,int dpi=96,bool light=false,int focus=-1):Panel{
        protected override int SurfaceKind=>1;
        protected override int Width=>105;
        protected override int Height=>52;
        protected override int RenderingOptions=>22<<8;
        protected override Control[] Controls=>[];
        protected override void Paint(ref Canvas c){
            var palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,light,contrast:false);
            Dock.PaintUtilities(ref c,Height,start,search,Dock.MagnifyPeak(1),palette.Text,palette.Accent,palette.Recess,focused:focus,dpiScale:dpi/96f);
        }
        public void Export(string path){Light=light;WriteReviewPng(path,dpi);}
        protected override void Activate(int id){}
        protected override void Change(int id,int value){}
        protected override bool Shortcut(int key)=>false;
    }
}
