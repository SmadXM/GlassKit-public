using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
using Windows.Storage.Streams;
using System.Windows.Media.Imaging;
using Task=System.Threading.Tasks.Task;

namespace GlassKit.ControlCenter;

record Notice(uint Id,DateTimeOffset Time,string Key,string App,string Title,string Body,RandomAccessStreamReference? Logo,string? WindowsAppId=null);

interface INotificationFeed:IDisposable{
    bool Live{get;}
    string Message{get;}
    bool CanRequest{get;}
    Notice[] Items{get;}
    Task Read(bool request);
    Task<bool> Remove(Notice[] selected);
}

sealed class NotificationSource(Action changed):INotificationFeed
{
    UserNotificationListener? subscribed;
    public bool Live=>subscribed!=null;
    public string Message{get;private set;}="";
    public bool CanRequest{get;private set;}
    public Notice[] Items{get;private set;}=[];
    int generation;
    bool closed;

    void OnChange(UserNotificationListener sender,UserNotificationChangedEventArgs args)=>changed();
    public void Dispose(){
        closed=true;generation++;
        try{if(subscribed!=null)subscribed.NotificationChanged-=OnChange;}catch(Exception){}
        Items=[];subscribed=null;
    }
    static Notice Map(UserNotification item){
        string key="",app="Windows";
        RandomAccessStreamReference? logo=null;
        string[] lines=[];
        try{
            var info=item.AppInfo;
            key=info.AppUserModelId;
            app=info.DisplayInfo.DisplayName;
            logo=info.DisplayInfo.GetLogo(new Windows.Foundation.Size(36,36));
        }catch(Exception){}
        try{
            lines=item.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
                .Select(x=>x.Text).Where(x=>!string.IsNullOrWhiteSpace(x)).ToArray()??[];
        }catch(Exception){}
        return new(item.Id,item.CreationTime,string.IsNullOrEmpty(key)?"#"+item.Id:key,app,
            lines.FirstOrDefault()??"Текст недоступен",string.Join("\n",lines.Skip(1)),logo,string.IsNullOrEmpty(key)?null:key);
    }
    public async Task Read(bool request){
        if(closed)return;
        int version=++generation;
        CanRequest=false;
        try{
            var api=UserNotificationListener.Current;
            var status=request?await api.RequestAccessAsync():api.GetAccessStatus();
            if(version!=generation)return;
            if(status!=UserNotificationListenerAccessStatus.Allowed){
                Items=[];
                CanRequest=status==UserNotificationListenerAccessStatus.Unspecified;
                Message=CanRequest?"Разрешите чтение уведомлений Windows":"Windows не разрешила доступ";
                return;
            }
            if(subscribed==null)try{api.NotificationChanged+=OnChange;subscribed=api;}catch(Exception){}
            var data=await api.GetNotificationsAsync(NotificationKinds.Toast);
            if(version!=generation)return;
            if(api.GetAccessStatus()!=UserNotificationListenerAccessStatus.Allowed)throw new UnauthorizedAccessException();
            Items=data.Select(Map).OrderByDescending(x=>x.Time).ToArray();
            Message="";
        }catch(Exception){
            if(version!=generation)return;
            Items=[];Message="Нет доступа к уведомлениям Windows";
        }
    }

    public async Task<bool> Remove(Notice[] selected){
        if(closed)return false;
        try{
            var api=UserNotificationListener.Current;
            if(api.GetAccessStatus()!=UserNotificationListenerAccessStatus.Allowed)return false;
            foreach(var item in selected){
                var current=api.GetNotification(item.Id);
                if(current!=null&&current.CreationTime==item.Time)api.RemoveNotification(item.Id);
            }
        }catch(Exception){/* Reconcile even after partial success. */}
        await Read(false);
        return !closed&&Message==""&&!Items.Any(x=>selected.Any(s=>s.Id==x.Id&&s.Time==x.Time));
    }

    public static async Task LoadLogo(Image target,RandomAccessStreamReference logo){
        try{
            using var stream=await logo.OpenReadAsync();
            if(stream.Size>512*1024)return;
            using var input=stream.AsStreamForRead();
            var icon=new BitmapImage();
            icon.BeginInit();icon.CacheOption=BitmapCacheOption.OnLoad;
            icon.DecodePixelWidth=36;icon.StreamSource=input;icon.EndInit();icon.Freeze();
            target.Source=icon;
        }catch(Exception){}
    }
}
