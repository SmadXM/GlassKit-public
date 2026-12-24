using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace GlassKit.Dock;

sealed partial class Dock
{
    readonly EventWaitHandle badgeSignal=new(false,EventResetMode.AutoReset,CenterLink.Badge);
    RegisteredWaitHandle? badgeWait;
    UserNotificationListener? listener;
    bool unseen,liveBadge,focusActive;
    readonly DispatcherTimer focusExpiry=new();
    int badgeGeneration;
    void StartBadge(){
        focusExpiry.Tick+=FocusExpiry;
        badgeWait=ThreadPool.RegisterWaitForSingleObject(badgeSignal,(_,_)=>Ui.BeginInvoke(()=>ReadBadge(true)),null,-1,false);
        ReadBadge(true);
    }
    void StopBadge(){
        focusExpiry.Stop();focusExpiry.Tick-=FocusExpiry;
        badgeGeneration++;
        badgeWait?.Unregister(null);
        badgeSignal.Dispose();
        DetachListener();
    }
    void DetachListener(){
        try{if(listener!=null)listener.NotificationChanged-=BadgeChanged;}catch(Exception){}
        listener=null;liveBadge=false;
    }
    void BadgeChanged(UserNotificationListener sender,UserNotificationChangedEventArgs args)=>
        Ui.BeginInvoke(()=>ReadBadge(false));

    void FocusExpiry(object? sender,EventArgs args){
        focusExpiry.Stop();ReadBadge(false);
    }
    async void ReadBadge(bool configure){
        if(disposed)return;
        int generation=++badgeGeneration;
        bool next=false;
        var now=DateTimeOffset.UtcNow;var focus=FocusOptions.Load(SharedLook.Root,now);
        focusExpiry.Stop();
        if(focus.ExpiryDelay(now) is TimeSpan delay){focusExpiry.Interval=delay;focusExpiry.Start();}
        bool active=focus.IsActive(now),statusChanged=focusActive!=active;
        focusActive=active;
        if(!focus.BadgeVisible(unseen,now)&&unseen){unseen=false;statusChanged=true;}
        if(statusChanged)UpdateTray();
        try{
            if(configure){
                DetachListener();
                if(NotificationOptions.Load().Indicator){
                    var api=UserNotificationListener.Current;
                    if(api.GetAccessStatus()==UserNotificationListenerAccessStatus.Allowed){
                        listener=api;
                        try{api.NotificationChanged+=BadgeChanged;liveBadge=true;}catch(Exception){}

                    }
                }
            }
            // Focus pauses only our badge reads/painting. The listener remains
            // registered, Windows keeps every notification and the inbox reads normally.
            if(!active&&listener!=null&&listener.GetAccessStatus()==UserNotificationListenerAccessStatus.Allowed){
                long.TryParse(File.Exists(NotificationOptions.Seen)?File.ReadAllText(NotificationOptions.Seen):"0",out long seen);
                var items=await listener.GetNotificationsAsync(NotificationKinds.Toast);
                next=items.Any(x=>x.CreationTime.UtcTicks>seen);
            }
        }catch(Exception){if(generation==badgeGeneration)DetachListener();}
        _=Ui.BeginInvoke(()=>{
            if(disposed||generation!=badgeGeneration||unseen==next)return;
            unseen=next;UpdateTray();
        });
    }
}
