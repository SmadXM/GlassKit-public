using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GlassKit.Dock;

// Called only after DockInteractionFixture has entered and verified its new
// never-switched private desktop. No real pointer or keyboard is changed.
internal static class DockFloatingRetryFixture
{
    [DllImport("user32")] static extern nint SendMessageW(nint h,uint m,nint w,nint l);

    internal static void Run(Action<string,bool> check)
    {
        check("floating exit retries only when unresolved cursor or outside button is held",
            FloatingHideRetry.Decide(false,false,false)==FloatingHideAction.Retry&&
            FloatingHideRetry.Decide(true,true,true)==FloatingHideAction.Retry&&
            FloatingHideRetry.Decide(true,false,true)==FloatingHideAction.Stop&&
            FloatingHideRetry.Decide(true,false,false)==FloatingHideAction.Stop&&
            FloatingHideRetry.Decide(true,true,false)==FloatingHideAction.Evaluate);
        var missing=new FloatingHideRetry();
        check("floating unavailable cursor is bounded even on inaccessible desktop",
            Enumerable.Range(0,5).Select(_=>missing.NextMilliseconds(false)).SequenceEqual(new[]{120,240,480,520,0}));
        var delays=new FloatingHideRetry();
        int[] cadence=Enumerable.Range(0,8).Select(_=>delays.NextMilliseconds()).ToArray();
        delays.Reset();
        check("floating transient cadence bounded; real fresh leave resets it",
            cadence.SequenceEqual(new[]{120,240,480,520,520,520,520,520})&&delays.NextMilliseconds()==120);

        // Route the actual release message only to the fixture's second HWND.
        // Its state feeds the same production pending-hide policy; we do not
        // fake a global GetAsyncKeyState or claim a physical pointer test.
        using var dock=new HwndSource(new HwndSourceParameters("Private floating edge"){Width=120,Height=45});
        using var other=new HwndSource(new HwndSourceParameters("Private release destination"){Width=130,Height=70});
        var retry=new FloatingHideRetry();
        bool pressed=true,outside=true,parked=false,timeout=false;
        int leaves=0,ownRelease=0,foreignRelease=0,rounds=0,retries=0;
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(520)};
        var release=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
        var watchdog=new DispatcherTimer{Interval=TimeSpan.FromSeconds(4)};
        dock.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{
            if(m==0x2a3){leaves++;retry.Reset();timer.Start();handled=true;}
            if(m==0x202){ownRelease++;handled=true;}
            return 0;
        });
        other.AddHook((nint h,int m,nint w,nint l,ref bool handled)=>{
            if(m==0x202){foreignRelease++;pressed=false;handled=true;}
            return 0;
        });
        timer.Tick+=(_,_)=>{
            timer.Stop();rounds++;
            switch(FloatingHideRetry.Decide(true,outside,pressed)){
                case FloatingHideAction.Retry:
                    retries++;if(retries==1)release.Start();timer.Interval=TimeSpan.FromMilliseconds(retry.NextMilliseconds());timer.Start();break;
                case FloatingHideAction.Evaluate:
                    retry.Reset();parked=true;frame.Continue=false;break;
                default:retry.Reset();frame.Continue=false;break;
            }
        };
        release.Tick+=(_,_)=>{release.Stop();SendMessageW(other.Handle,0x202,0,0);};
        watchdog.Tick+=(_,_)=>{watchdog.Stop();timeout=true;frame.Continue=false;};
        SendMessageW(dock.Handle,0x2a3,0,0);
        watchdog.Start();
        bool stoppedBeforeCleanup=false;
        try{Dispatcher.PushFrame(frame);stoppedBeforeCleanup=!timer.IsEnabled;}
        finally{watchdog.Stop();release.Stop();timer.Stop();}
        check("actual isolated HWND release elsewhere, no second Dock event, pending timer reaches hide",
            !timeout&&parked&&leaves==1&&foreignRelease==1&&ownRelease==0&&rounds>=2&&retries>=1&&stoppedBeforeCleanup);
        check("floating retry can restart clean only on new outside transient",
            FloatingHideRetry.Decide(true,false,true)==FloatingHideAction.Stop&&retry.NextMilliseconds()==120);
    }
}
