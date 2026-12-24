using System.Windows.Threading;
using System.Diagnostics;

namespace GlassKit.ControlCenter;

[Flags] enum OpeningProvider{None=0,Audio=1,Radio=2,Lights=4,Media=8,Network=16,Inbox=32}
sealed class OpeningBatch{
    OpeningProvider remaining;
    public bool Waiting{get;private set;}
    public void Begin(OpeningProvider wanted){remaining=wanted;Waiting=true;}
    public bool Complete(OpeningProvider completed){
        if(!Waiting)return false;
        remaining&=~completed;
        return remaining==OpeningProvider.None&&Expire();
    }
    public bool Expire(){if(!Waiting)return false;Waiting=false;return true;}
    public void Cancel()=>Waiting=false;
}

sealed partial class Center{
    readonly OpeningBatch openingBatch=new();
    readonly DispatcherTimer openingDeadline=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(100)};
    readonly Stopwatch openingClock=new();
    bool firstFramePending;
    void PrepareOpening(){
        openingClock.Restart();firstFramePending=true;
        openingDeadline.Tick-=OpeningExpired;openingDeadline.Tick+=OpeningExpired;
    }
    void StartOpening(){
        var wanted=OpeningProvider.None;
        if(options.Has("volume"))wanted|=OpeningProvider.Audio;
        if(options.Has("bluetooth"))wanted|=OpeningProvider.Radio;
        if(options.Has("brightness"))wanted|=OpeningProvider.Lights;
        if(options.Has("media"))wanted|=OpeningProvider.Media;
        if(options.Has("network"))wanted|=OpeningProvider.Network;
        openingDeadline.Interval=TimeSpan.FromMilliseconds(100);
        openingBatch.Begin(wanted);
        if(wanted==OpeningProvider.None){openingBatch.Expire();PresentPanel(true);return;}
        openingDeadline.Start();
    }
    void InitialReady(int token,OpeningProvider provider){
        if(token==epoch&&opened&&openingBatch.Complete(provider))PresentPanel(true);
    }
    void OpeningExpired(object? sender,EventArgs e){
        openingDeadline.Stop();
        if(!opened||!openingBatch.Expire())return;
        if(inNotifications){DrawInbox(true);PresentPanel(false);}else PresentPanel(true);
    }
    void CancelOpening(){openingDeadline.Stop();openingBatch.Cancel();firstFramePending=false;CancelQueuedRefresh();}
    void PresentPanel(bool render){
        if(!opened||!firstFramePending)return;
        openingDeadline.Stop();
        if(!reviewMode&&(render||inNotifications)){
            // A click in another app while providers are pending must not steal focus.
            var foreground=GetForegroundWindow();
            if(invokingWindow!=0&&IsWindowVisible(invokingWindow)&&foreground!=0&&foreground!=invokingWindow&&foreground!=handle&&foreground!=tray){HidePanel(true);return;}
        }
        if(render)Render();
        firstFramePending=false;
        if(!reviewMode){
            hook=SetWinEventHook(0x8001,0x800b,0,events,0,0,2);
            focusHook=SetWinEventHook(3,3,0,events,0,0,2);
            Position();Show();Activate();Focus();
        }else Show();
        if(kit.Motion){
            BeginAnimation(OpacityProperty,Curve(0,1,Tokens.Open));
            var lift=new TranslateTransform();frame.RenderTransform=lift;
            lift.BeginAnimation(TranslateTransform.YProperty,Curve(MacMode?-7:7,0,Tokens.Open));
        }
        Debug.WriteLine($"GlassKit panel first measured show: {openingClock.ElapsedMilliseconds}ms (widgets={inWidgets}, inbox={inNotifications})");
    }
}
