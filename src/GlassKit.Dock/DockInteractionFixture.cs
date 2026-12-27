using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;

namespace GlassKit.Dock;

// An explicit CLI-only fixture. Create no UI until the new, never-switched desktop
// has been verified. Target only our three new HWNDs; never send global keyboard/mouse input.
internal static class DockInteractionFixture{
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint mode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint desktop);
    [DllImport("user32")]static extern nint GetThreadDesktop(uint id);
    [DllImport("kernel32")]static extern uint GetCurrentThreadId();
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32")]static extern nint GetFocus();
    [DllImport("user32")]static extern nint SetFocus(nint hwnd);
    [DllImport("user32")]static extern nint GetActiveWindow();
    [DllImport("user32")]static extern nint SetActiveWindow(nint hwnd);
    [DllImport("user32")]static extern nint SendMessageW(nint hwnd,uint msg,nint wp,nint lp);
    internal static int Run(string directory){
        var dir=Path.GetFullPath(directory);
        if(dir.Length>1024||dir.Length<3||!char.IsAsciiLetter(dir[0])||dir[1]!=':'||dir[2]!='\\'||
            new DriveInfo(dir[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return 2;
        Directory.CreateDirectory(dir);var log=new List<string>();bool all=true;
        void Check(string name,bool ok){log.Add((ok?"PASS ":"FAIL ")+name);all&=ok;}
        string desktop="GlassKitInteractionReview-"+Guid.NewGuid().ToString("N");nint handle=0;
        var thread=new Thread(()=>{
            try{
                handle=CreateDesktopW(desktop,0,0,0,0xC7,0);
                if(handle==0||!SetThreadDesktop(handle))throw new IOException("Cannot bind isolated desktop: "+Marshal.GetLastWin32Error());
                var name=new StringBuilder(160);
                if(!GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),2,name,name.Capacity*2,out _)||name.ToString()!=desktop)throw new IOException("Private desktop not verified");
                Check("named non-input desktop before window creation",true);
                Native(Check);DockFloatingRetryFixture.Run(Check);Tray(Check);LanguageRequest(Check);Card.ReviewFixtureLanguageFailure(Check);OverflowPlacement.Review(Check);Card.ReviewQuickPointer(handle,Check);DockFocusIdentityFixture.Run(handle,dir,Check);
            }catch(Exception e){Check("unexpected "+e.GetType().Name+": "+e.Message,false);}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(handle!=0)CloseDesktop(handle);
        log.Add("LIMIT: targeted Win32 window messages and production decision helpers; no hardware input, physical foreground claim, real user app or audio session.");
        log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(dir,"DockInteraction.txt"),log);
        return all?0:6;
    }
    static void Native(Action<string,bool> check){
        // No real Dock constructor: it would start recovery, IPC and system feeds.
        static HwndSource Window(string label,int x)=>new(new HwndSourceParameters(label){
            Width=220,Height=96,PositionX=x,PositionY=60,WindowStyle=unchecked((int)0x10CF0000)});
        using var dock=Window("Synthetic Dock",40);using var card=Window("Synthetic Card",280);using var other=Window("Synthetic application",520);
        void Focus(nint h){SetActiveWindow(h);SetFocus(h);}
        int current=2,menuCount=0,appKeys=0;bool open=false,explicitlyOpened=false,paged=false;var actions=new List<(string Key,int Value)>();
        var accumulator=new WheelDetents<string>();long time=100;
        string? target="first";
        dock.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{
            if(m==0x100){
                int key=(int)w;
                if(key is 0x25 or 0x27){current=Dock.AdjacentApp(current,key==0x27?1:-1,3);handled=true;}
                else if(Dock.IsContextKey(key,false)){open=explicitlyOpened=true;menuCount++;Focus(card.Handle);handled=true;}
            }else if(m==0x202){
                if(Dock.GroupClickDismiss(open,explicitlyOpened))open=explicitlyOpened=false;
                else open=explicitlyOpened=true;handled=true;
            }else if(m==0x20A){
                if(target==null){accumulator.Reset();handled=true;return 0;}
                int n=accumulator.Push(target,unchecked((short)((long)w>>16)),time);if(n!=0)actions.Add((target,n));handled=true;
            }return 0;
        });
        card.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{
            if(m==0x100&&(int)w==0x1B){open=explicitlyOpened=false;Focus(dock.Handle);handled=true;}
            else if(m==0x100&&(int)w==0x0D){paged=Card.ReviewFixtureShelfPages(dock.Handle,card.Handle,other.Handle);handled=true;}return 0;
        });
        other.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{if(m==0x100)appKeys++;return 0;});
        Focus(dock.Handle);
        void Key(nint h,int k)=>SendMessageW(h,0x100,k,0);
        Key(dock.Handle,0x27);check("right arrow targets adjacent app on real HWND",current==3);
        Key(dock.Handle,0x27);Key(dock.Handle,0x25);check("arrows do not overflow the app group",current==2);
        Key(dock.Handle,0x5D);check("Menu requests context for focused tile only",menuCount==1&&open&&GetFocus()==card.Handle);
        Thread.Sleep(390);check("non-input HWND remains focused beyond old hover timeout and production retention accepts it",
            GetFocus()==card.Handle&&Dock.KeepCardForKeyboard(GetActiveWindow(),dock.Handle,card.Handle,false));
        Key(card.Handle,0x0D);check("real shelf pager exposes third fixture window after keyboard dwell",paged&&open&&GetFocus()==card.Handle);
        Key(card.Handle,0x1B);check("local Esc returns to originating fixture HWND",!open&&GetFocus()==dock.Handle);
        Focus(other.Handle);Key(other.Handle,0x1B);check("foreign fixture keeps its own Esc",appKeys==1&&GetFocus()==other.Handle&&!Dock.KeepCardForKeyboard(GetActiveWindow(),dock.Handle,card.Handle,false));
        check("Shift+F10 only when Shift present; Menu always local",Dock.IsContextKey(0x79,true)&&!Dock.IsContextKey(0x79,false)&&Dock.IsContextKey(0x5D,false));
        open=true;explicitlyOpened=false;SendMessageW(dock.Handle,0x202,0,0);
        check("first explicit click pins existing hover shelf",open&&explicitlyOpened);
        SendMessageW(dock.Handle,0x202,0,0);check("second explicit click dismisses",!open);
        SendMessageW(dock.Handle,0x202,0,0);check("first fast click opens even without hover",open);
        void Wheel(int delta){SendMessageW(dock.Handle,0x20A,(nint)(delta<<16),0);time+=15;}
        Wheel(30);Wheel(30);Wheel(30);check("subdetent wheel doesn't issue an audio command",actions.Count==0);
        Wheel(30);check("four precise messages become one detent",actions.SequenceEqual(new[]{("first",1)}));
        Wheel(60);target="next";Wheel(60);check("old remainder does not affect a second app",actions.Count==1);
        Wheel(60);check("second app receives its own complete detent",actions.Count==2&&actions[^1]==("next",1));
        Wheel(-30);time+=1000;Wheel(-90);check("expired gesture has no leftover",actions.Count==2);
        target=null;Wheel(30);target="next";Wheel(-120);check("disabled target clears fraction; reverse wheel is exact",actions.Count==3&&actions[^1]==("next",-1));
        TrayStripContinuityFixture.Run(check);
    }
    static void LanguageRequest(Action<string,bool> check){
        // Own private HWND refuses every language request before DefWindowProc.
        // Never set the system layout; the deliberately different HKL is a synthetic value.
        using var target=new HwndSource(new HwndSourceParameters("Private keyboard request"){
            Width=180,Height=80,PositionX=40,PositionY=60,WindowStyle=0x10CF0000});
        int posts=0;target.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{
            if(m==0x50){posts++;handled=true;}return 0;
        });
        var initial=Live.GetKeyboardLayout(GetWindowThreadProcessId(target.Handle,out _));
        if(initial==0){check("private HWND has a queryable layout",false);return;}
        var desired=initial^(nint)0x10000;
        var dispatcher=Dispatcher.CurrentDispatcher;
        void Drain(){
            var frame=new DispatcherFrame();
            dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
        }
        KeyboardSwitchOutcome Attempt(nint layout,bool cachedActive,bool current=true,int expectedThread=0,int expectedPid=0){
            // Use one bounded dispatcher pump to process the real private HWND message.
            var task=KeyboardChoice.RequestAsync(target.Handle,new(layout,"fixture","fixture",cachedActive),()=>current,expectedThread,expectedPid);
            var frame=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
            timer.Tick+=(_,_)=>frame.Continue=false;timer.Start();
            _=task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);
            Dispatcher.PushFrame(frame);timer.Stop();Drain();
            if(!task.IsCompleted)throw new IOException("Private language request timed out");
            return task.GetAwaiter().GetResult();
        }
        var same=Attempt(initial,false);
        check("stale inactive flag cannot send an unnecessary native layout request",same==KeyboardSwitchOutcome.Confirmed&&posts==0);
        int before=posts;
        var denied=Attempt(desired,true);
        check("stale active flag still sends one request; denied HWND reports unconfirmed",denied==KeyboardSwitchOutcome.Unconfirmed&&posts==before+1);
        before=posts;
        var ignored=Attempt(desired,false);
        check("real ignored layout request reports unconfirmed rather than silent cancellation",ignored==KeyboardSwitchOutcome.Unconfirmed&&posts==before+1);
        before=posts;
        var cancelled=Attempt(desired,false,false);
        check("cancelled menu generation makes no request",cancelled==KeyboardSwitchOutcome.Cancelled&&posts==before);
        before=posts;
        var mismatch=Attempt(desired,false,expectedPid:Environment.ProcessId+1);
        check("changed HWND owner identity makes no native request",mismatch==KeyboardSwitchOutcome.Unavailable&&posts==before);
        check("private refused requests never change fixture thread layout",Live.GetKeyboardLayout(GetWindowThreadProcessId(target.Handle,out _))==initial);
    }
    static void Tray(Action<string,bool> check){
        var wide=Dock.PlanTray(new(),400,52);check("wide tray order unchanged",wide.Items.Select(c=>c.Id).SequenceEqual(new[]{2,6,5,3,9})&&wide.More.Length==0&&wide.Width==267);
        var tight=Dock.PlanTray(new(),228,52);check("narrow native and suite overflow are distinct; direct keyboard and clock remain",tight.Items.Select(c=>c.Id).SequenceEqual(new[]{2,3,8,9})&&tight.More.Select(c=>c.Id).SequenceEqual(new[]{6,5}));
        foreach(int limit in new[]{74,100,124,134,135,142,143,267,400}){
            var (items,width,more)=Dock.PlanTray(new(),limit,52);
            var overflow=items.SingleOrDefault(c=>c.Id==8);
            var all=items.Where(c=>c.Id!=8).Concat(more).ToArray();
            check($"tray {limit} DIP: every action reachable exactly once via direct or named enabled overflow",all.Select(c=>c.Id).Order().SequenceEqual(new[]{2,3,5,6,9})&&
                (more.Length==0?overflow==null:overflow is { Enabled:true,Role:Role.Button }&&overflow.Name.Contains("Ещё"))&&
                all.All(c=>c.Role==Role.Button&&c.Enabled));
            check($"tray {limit} DIP: clock retains direct full cell when possible; otherwise calendar in overflow",limit>=135?
                items.Last().Id==9&&items.Last().Bounds.W==91:items.Length==1&&overflow!=null&&more.Any(c=>c.Id==9));
            check($"tray {limit} DIP: stable in-bounds focusable targets",width>=64&&width<=limit&&items.All(c=>c.Bounds.W>=32&&c.Bounds.H>=32&&c.Bounds.X>=0&&c.Bounds.X+c.Bounds.W<=width)&&
                items.Zip(items.Skip(1)).All(pair=>pair.First.Bounds.X+pair.First.Bounds.W==pair.Second.Bounds.X)&&
                Dock.PlanTray(new(),limit,52).Items.SequenceEqual(items));
        }
        var tiny=Dock.PlanTray(new(),73,52);check("below viable tray width remains empty",tiny.Items.Length==0&&tiny.More.Length==0&&tiny.Width==0);
        var disabled=Dock.PlanTray(new(Tray:false),400,52);check("disabled tray remains empty",disabled.Items.Length==0&&disabled.More.Length==0&&disabled.Width==0);
        var smallDpi=Dock.PlanTray(new(),Dock.TrayLimit(1024,1.75,24),52);
        check("1024 px @175%, 24 DIP margin: overflow accessible",smallDpi.Items.Any(c=>c.Id==8)&&smallDpi.More.Select(c=>c.Id).Order().SequenceEqual(new[]{2,3,5,6,9}));
        foreach(var scale in new[]{1d,1.25,1.5,1.75}){
            int limit=((int)(1366/scale)-260)/2-18-14;var (list,width,more)=Dock.PlanTray(new(),limit,52);
            check($"1366px @ {scale:0.##}: direct calendar/clock and in-bounds actions",width<=limit&&list.Any(c=>c.Id==9)&&list.All(c=>c.Bounds.X>=0&&c.Bounds.X+c.Bounds.W<=width));
            var ids=list.Where(c=>c.Id!=8).Select(c=>c.Id).Concat(more.Select(c=>c.Id)).ToList();
            check($"1366px @ {scale:0.##}: no configured action lost or duplicated",ids.Distinct().Count()==ids.Count&&ids.Order().SequenceEqual(new[]{2,3,5,6,9})&&list.Any(c=>c.Id==8)==(more.Length>0));
        }
    }
}

sealed partial class Card{
    internal static void ReviewFixtureLanguageFailure(Action<string,bool> check){
        var routes=new List<int>();
        using var card=new Card(null!,(id,_)=>routes.Add(id),static _=>{});
        card.actions=true;card.Config=new(){Theme=Theme.Dark,Effects=Effects.Eco,Motion=0,Pins=[]};
        card.tile=new(new(":language:","Раскладка","fixture"),[],false,
            [new(0x0409,"English (United States)","US",false),new(0x0419,"Русский (Россия)","Русская",true)]);
        card.Layout();var normal=card.Items;int initialHeight=card.Height;
        check("successful chooser has no additional failure row",normal.All(i=>i.Id!=LanguageFallbackId));
        card.languageIssue=KeyboardSwitchOutcome.Unconfirmed;card.Layout();
        var action=card.Items.Single(i=>i.Id==LanguageFallbackId);
        check("unconfirmed chooser preserves original rows and exposes named native fallback",
            card.Items.Take(normal.Length).SequenceEqual(normal)&&action.Enabled&&action.Role==Role.Button&&
            action.Name.Contains("Смена не подтверждена")&&action.Name.Contains("Win+Пробел")&&
            action.Bounds.Y>normal[^1].Bounds.Y+normal[^1].Bounds.H&&action.Bounds.Y+action.Bounds.H<card.Height&&card.Height>initialHeight);
        card.Activate(LanguageFallbackId);
        check("explicit failure row routes native settings exactly once; fixture starts no settings",routes.SequenceEqual(new[]{LanguageFallbackId}));
        card.languageIssue=KeyboardSwitchOutcome.Unavailable;card.Layout();
        check("unavailable window has truthful distinct label",card.Items.Single(i=>i.Id==LanguageFallbackId).Name.Contains("Окно недоступно"));
        card.languageIssue=null;card.Layout();
        check("resetting chooser restores exact original dimensions and rows",card.Items.SequenceEqual(normal)&&card.Height==initialHeight);
    }
    // Real production paging on three synthetic window handles. Never activate, close, or capture a window.
    internal static bool ReviewFixtureShelfPages(nint a,nint b,nint c){
        using var panel=new Card(null!,static (_,_)=>{},static _=>{});
        panel.Config=new(){Audio=false,Theme=Theme.Dark,Effects=Effects.Eco,Motion=0,Pins=[]};
        panel.tile=new(new("fixture","Synthetic","fixture"),[new(a,Environment.ProcessId,"one","fixture"),new(b,Environment.ProcessId,"two","fixture"),new(c,Environment.ProcessId,"three","fixture")],true);
        panel.Layout();
        bool first=panel.Items.Any(x=>x.Id==8&&x.Enabled)&&panel.Items.Any(x=>x.Id==20&&x.Name.StartsWith("one",StringComparison.Ordinal))&&panel.Items.Any(x=>x.Id==21&&x.Name.StartsWith("two",StringComparison.Ordinal));
        panel.Activate(8);
        return first&&panel.Items.Any(x=>x.Id==20&&x.Enabled&&x.Name.StartsWith("three",StringComparison.Ordinal))&&!panel.Items.Any(x=>x.Id==21);
    }
}
