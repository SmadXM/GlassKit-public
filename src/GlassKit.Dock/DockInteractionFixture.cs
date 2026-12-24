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
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int width,int height,uint flags);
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
                Native(Check);Tray(Check);OverflowPlacement.Review(Check);Card.ReviewQuickPointer(handle,Check);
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
        // Two windows on this non-input desktop, not Explorer. Apply our real
        // collision decision to the test tray only. No global input or shell mutation.
        bool placed=SetWindowPos(dock.Handle,0,500,482,220,72,0x54)&&SetWindowPos(other.Handle,0,485,355,245,200,0x54);
        if(!placed||!GetWindowRect(dock.Handle,out var rest)||!GetWindowRect(other.Handle,out var popup)){check("private overlap fixture setup",false);return;}
        int mid=rest.L+rest.Width/2,hides=0,shows=0;bool suspended=false;
        bool Apply(Rect? actual){
            bool next=OverflowPlacement.Suspends(mid,rest.B,rest.Width,rest.Height,1,actual);
            if(next==suspended)return true;
            suspended=next;if(next)hides++;else shows++;
            return SetWindowPos(dock.Handle,0,0,0,0,0,next?0x97u:0x57u);
        }
        check("separate fixture HWNDs: suspend own tray without moving either rectangle",Apply(popup)&&suspended&&!IsWindowVisible(dock.Handle)&&GetWindowRect(dock.Handle,out var after)&&after==rest&&GetWindowRect(other.Handle,out var still)&&still==popup&&IsWindowVisible(other.Handle));
        Rect replacement=default;
        bool replaced=SetWindowPos(other.Handle,0,0,0,0,0,0x97)&&SetWindowPos(card.Handle,0,popup.L+1,popup.T,popup.Width,popup.Height,0x54)&&GetWindowRect(card.Handle,out replacement);
        check("repeated sample and stale hide while a replacement fixture HWND is visible never reveal",replaced&&Apply(popup)&&Apply(replacement)&&hides==1&&shows==0&&!IsWindowVisible(dock.Handle)&&!IsWindowVisible(other.Handle)&&IsWindowVisible(card.Handle));
        check("native close restores exact original tray once",SetWindowPos(card.Handle,0,0,0,0,0,0x97)&&Apply(null)&&Apply(null)&&shows==1&&IsWindowVisible(dock.Handle)&&GetWindowRect(dock.Handle,out var final)&&final==rest);
        check("second native activation and close repeat without anchor drift",Apply(popup)&&Apply(null)&&hides==2&&shows==2&&GetWindowRect(dock.Handle,out final)&&final==rest);
        check("non-overlapping shell rectangle leaves own tray visible",Apply(popup with {B=rest.T})&&hides==2&&shows==2&&IsWindowVisible(dock.Handle));
    }
    static void Tray(Action<string,bool> check){
        var wide=Dock.PlanTray(new(),400,52);check("wide tray order unchanged",wide.Items.Select(c=>c.Id).SequenceEqual(new[]{2,6,5,3,9})&&wide.More.Length==0&&wide.Width==267);
        var tight=Dock.PlanTray(new(),228,52);check("narrow native and suite overflow are distinct; direct keyboard and clock remain",tight.Items.Select(c=>c.Id).SequenceEqual(new[]{2,3,8,9})&&tight.More.Select(c=>c.Id).SequenceEqual(new[]{6,5}));
        foreach(var scale in new[]{1d,1.25,1.5,1.75}){
            int limit=((int)(1366/scale)-260)/2-18-14;var (list,width,more)=Dock.PlanTray(new(),limit,52);
            check($"1366px @ {scale:0.##}: direct calendar/clock and in-bounds actions",width<=limit&&list.Any(c=>c.Id==9)&&list.All(c=>c.Bounds.X>=0&&c.Bounds.X+c.Bounds.W<=width));
            var ids=list.Where(c=>c.Id!=8).Select(c=>c.Id).Concat(more.Select(c=>c.Id)).ToList();
            check($"1366px @ {scale:0.##}: no configured action lost or duplicated",ids.Distinct().Count()==ids.Count&&ids.Order().SequenceEqual(new[]{2,3,5,6,9})&&list.Any(c=>c.Id==8)==(more.Length>0));
        }
    }
}

sealed partial class Card{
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
