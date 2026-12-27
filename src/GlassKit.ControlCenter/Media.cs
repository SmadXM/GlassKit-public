using Windows.Media.Control;
using System.Windows.Media.Imaging;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
namespace GlassKit.ControlCenter;

sealed partial class Center
{
    Manager? manager;
    Session? session;
    Session[] sources=[];
    string? preferred;
    string song="",artist="";
    BitmapSource? art;
    int mediaVersion;
    static string PlayerName(Session item){
        try{return Path.GetFileNameWithoutExtension(item.SourceAppUserModelId.Split('!')[0]).Split('_')[0];}
        catch(Exception){return "Проигрыватель";}
    }
    async void StartMedia(int token){
        try{
            var value=await Manager.RequestAsync();
            if(epoch!=token)return;
            manager=value;manager.CurrentSessionChanged+=Sessions;manager.SessionsChanged+=Sessions;
            Choose();
        }catch(Exception){if(epoch==token){StopMedia();InitialReady(token,OpeningProvider.Media);}}
    }
    void Sessions(Manager sender,object args)=>Dispatcher.BeginInvoke(()=>{if(manager==sender)Choose();});
    void Changed(Session sender,object args)=>Dispatcher.BeginInvoke(()=>{if(session==sender)RequestMediaRefresh();});
    void Track(Session sender,MediaPropertiesChangedEventArgs args)=>Dispatcher.BeginInvoke(()=>{if(session==sender)Metadata(sender);});
    void ReleaseSession(){
        mediaVersion++;
        if(session is {} s)try{
            s.PlaybackInfoChanged-=Changed;s.MediaPropertiesChanged-=Track;s.TimelinePropertiesChanged-=Changed;
        }catch(Exception){}
        session=null;art=null;song=artist="";
    }
    void StopMedia(){
        ReleaseSession();
        if(manager!=null)try{manager.CurrentSessionChanged-=Sessions;manager.SessionsChanged-=Sessions;}catch(Exception){}
        manager=null;sources=[];
    }
    void Choose(){
        bool hadMedia=session!=null||sources.Length!=0;
        ReleaseSession();
        try{
            sources=manager!.GetSessions().ToArray();
            session=sources.FirstOrDefault(x=>x.SourceAppUserModelId==preferred)??manager.GetCurrentSession()??sources.FirstOrDefault();
            if(session!=null){
                session.PlaybackInfoChanged+=Changed;session.MediaPropertiesChanged+=Track;session.TimelinePropertiesChanged+=Changed;
                Metadata(session);
            }
        }catch(Exception){ReleaseSession();}
        if(hadMedia||session!=null||sources.Length!=0)RequestMediaRefresh();if(session==null)InitialReady(epoch,OpeningProvider.Media);
    }
    async void Metadata(Session s){
        int version=++mediaVersion;
        try{
            var p=await s.TryGetMediaPropertiesAsync();
            if(version!=mediaVersion)return;
            string title=p.Title,by=p.Artist;BitmapSource? image=null;
            if(p.Thumbnail!=null){
                try{
                    using var input=await p.Thumbnail.OpenReadAsync();
                    if(version!=mediaVersion)return;
                    if(input.Size is >0 and <=4194304){
                        using var stream=input.AsStreamForRead();using var bytes=new MemoryStream();
                        await stream.CopyToAsync(bytes);
                        if(version!=mediaVersion)return;
                        var data=bytes.ToArray();
                        if(data.Length<=4194304)image=await Task.Run(()=>{
                            using var memory=new MemoryStream(data,false);
                            var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;
                            img.DecodePixelWidth=128;img.StreamSource=memory;img.EndInit();img.Freeze();return img;
                        });
                    }
                }catch(Exception){}
            }
            if(version!=mediaVersion)return;
            song=title;artist=by;art=image;
        }catch(Exception){}
        if(version==mediaVersion){RequestMediaRefresh();InitialReady(epoch,OpeningProvider.Media);}
    }
    async void MediaAction(Func<Session,Task<bool>> action){
        var s=session;
        if(s==null)return;
        try{if(!await action(s)&&session==s)Error("Команда недоступна");}
        catch(Exception){if(session==s)Choose();}
    }
    void MediaList(StackPanel panel){
        foreach(var s in sources)panel.Children.Add(Entry("\uE8D6",PlayerName(s),()=>{
            try{preferred=s.SourceAppUserModelId;Choose();Go("");}catch(Exception){Choose();}
        },null,s==session));
    }
    UIElement PlayerSection(ImageSource? artwork,string title,string by,Button prev,Button play,Button next,
        Button? pickSource,GlassSlider? seek,double elapsed,double duration){
        int coverSize=MacMode?44:50;
        var cover=new Border{Width=coverSize,Height=coverSize,CornerRadius=new(12),Background=kit.CardFill,BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0)};
        if(artwork!=null)cover.Background=new ImageBrush(artwork){Stretch=Stretch.UniformToFill};
        else cover.Child=kit.Icon("music",23,kit.Accent);
        play.Background=PanelBadge;play.BorderBrush=kit.Contrast?kit.Edge:Brushes.Transparent;
        var id=Stack(kit.Label(title,14,null,550),Gap(2),kit.Label(by,12,kit.Secondary));
        var transport=Row((32,prev),(36,play),(32,next));
        var content=Width>=382?Row((coverSize,cover),(10,Gap(1)),(0,id),(8,Gap(1)),(100,transport)):
            Row((coverSize,cover),(8,Gap(1)),(0,Stack(id,transport)));
        var block=Stack(SectionHeading("Сейчас играет",pickSource),Gap(MacMode?3:6),content);
        if(seek!=null){
            seek.Height=20;seek.Foreground=PanelLink;block.Children.Add(seek);
            string Clock(double t)=>$"{(int)t/60}:{(int)t%60:00}";
            block.Children.Add(Row((0,kit.Label(Clock(elapsed),12,kit.Text)),(-1,kit.Label(Clock(duration),12,kit.Text))));
        }
        return block;
    }
    enum Transport{Previous,Toggle,Play,Pause,Next}
    readonly record struct MediaKeys(bool Previous,bool Next,bool Toggle,bool Play,bool Pause,bool Playing){
        internal Transport? Main=>Toggle?Transport.Toggle:Playing?(Pause?Transport.Pause:null):(Play?Transport.Play:null);
    }
    static async Task ReportMedia(string path){
        var m=await Manager.RequestAsync();var sessions=m.GetSessions();
        var rows=new List<string>{"Read-only Windows GSMTC capabilities. No app, track or artist names; no transport action.","Sessions: "+sessions.Count};
        foreach(var s in sessions)try{
            var k=Keys(s);rows.Add($"Previous={k.Previous} Next={k.Next} PlayPause={k.Main!=null}");
        }catch(Exception){rows.Add("Session no longer available.");}
        File.WriteAllLines(path,rows);
    }
    static MediaKeys Keys(Session s){
        var playback=s.GetPlaybackInfo();var c=playback.Controls;
        return new(c.IsPreviousEnabled,c.IsNextEnabled,c.IsPlayPauseToggleEnabled,c.IsPlayEnabled,c.IsPauseEnabled,
            playback.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
    }
    (Button Prev,Button Play,Button Next) TransportRow(MediaKeys keys,Action<Transport> run){
        var prev=IconButton("Предыдущий трек","\uE892",()=>run(Transport.Previous),15);
        var play=IconButton(keys.Playing?"Пауза":"Воспроизвести",keys.Playing?"\uE769":"\uE768",()=>{if(keys.Main is {} c)run(c);},17);
        var next=IconButton("Следующий трек","\uE893",()=>run(Transport.Next),15);
        prev.Tag="transport-prev";play.Tag="transport-play";next.Tag="transport-next";
        prev.IsEnabled=keys.Previous;play.IsEnabled=keys.Main!=null;next.IsEnabled=keys.Next;
        return(prev,play,next);
    }
    async void SendTransport(Session target,Transport requested){
        if(!ReferenceEquals(target,session))return;
        try{
            var now=Keys(target);bool ok=requested switch{
                Transport.Previous when now.Previous=>await target.TrySkipPreviousAsync(),
                Transport.Next when now.Next=>await target.TrySkipNextAsync(),
                Transport.Toggle when now.Toggle=>await target.TryTogglePlayPauseAsync(),
                Transport.Play when now.Play&&!now.Playing=>await target.TryPlayAsync(),
                Transport.Pause when now.Pause&&now.Playing=>await target.TryPauseAsync(),_=>false};
            if(!ok&&ReferenceEquals(target,session))Error("Проигрыватель не подтвердил команду.");
        }catch(Exception){if(ReferenceEquals(target,session))Error("Команда сейчас недоступна у проигрывателя.");}
    }
    static bool TryTimeline(Func<(TimeSpan Start,TimeSpan End,TimeSpan Position)> read,out (TimeSpan Start,double Duration,double Elapsed) result){
        result=default;
        try{var t=read();var duration=(t.End-t.Start).TotalSeconds;
            if(duration<=0)return false;result=(t.Start,duration,Math.Clamp((t.Position-t.Start).TotalSeconds,0,duration));return true;
        }catch(Exception){return false;}
    }
    ContentControl? mediaHost;
    bool pendingMedia;
    UIElement BuildMediaHost(){
        mediaHost=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=MediaBlock()};
        return mediaHost;
    }
    void RequestMediaRefresh(){
        if(!opened||inWidgets||inNotifications||firstFramePending||page is not ("" or "media"))return;
        if(page=="media"){Refresh();return;}
        pendingMedia=true;QueueRefresh();
    }
    void RefreshMediaPart(bool remeasure=true){
        if(!opened||inWidgets||inNotifications)return;
        if(page=="media"){Refresh();return;}
        if(page!=""||mediaHost==null)return;
        Button? focused=mediaHost.IsKeyboardFocusWithin?Keyboard.FocusedElement as Button:null;
        if(mediaHost.IsMouseCaptureWithin||mediaHost.IsKeyboardFocusWithin&&focused==null){pendingMedia=true;return;}
        var key=focused?.Tag as string;
        var name=focused==null?null:System.Windows.Automation.AutomationProperties.GetName(focused);
        pendingMedia=false;mediaHost.Content=MediaBlock();
        if(focused!=null){
            mediaHost.ApplyTemplate();mediaHost.UpdateLayout();
            var buttons=Children<Button>(mediaHost).Where(b=>b.IsEnabled).ToArray();
            (buttons.FirstOrDefault(b=>key!=null?Equals(b.Tag,key):System.Windows.Automation.AutomationProperties.GetName(b)==name)??buttons.FirstOrDefault())?.Focus();
        }
        // Re-measure for the provider's optional seek controls without replacing
        // brightness, volume, their focus, or their captured pointer.
        if(remeasure&&scroll.Content is StackPanel existing)Fit(existing,false);
    }
    UIElement MediaBlock(){
        var target=session;MediaKeys keys=default;
        if(target!=null)try{keys=Keys(target);}catch(Exception){}
        var buttons=TransportRow(keys,c=>{if(target!=null)SendTransport(target,c);});
        if(target==null)return PlayerSection(null,"Нет активного проигрывателя","Управление медиа Windows",
            buttons.Prev,buttons.Play,buttons.Next,null,null,0,0);
        string source=PlayerName(target);GlassSlider? seek=null;double pos=0,duration=0;
        // A live stream or an app without timeline/seek still gets all three transport controls.
        try{
            if(target.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled&&TryTimeline(()=>{
                var t=target.GetTimelineProperties();return(t.StartTime,t.EndTime,t.Position);
            },out var timeline)){
                (var start,duration,pos)=timeline;
                seek=kit.Slider("Позиция",100*pos/duration,_=>{});
                void Commit(){if(ReferenceEquals(target,session))MediaAction(async s=>ReferenceEquals(s,target)&&await s.TryChangePlaybackPositionAsync((start+TimeSpan.FromSeconds(duration*seek.Value/100)).Ticks));}
                seek.LostMouseCapture+=(_,_)=>Commit();seek.KeyUp+=(_,_)=>Commit();seek.MouseWheel+=(_,_)=>Commit();
            }
        }catch(Exception){seek=null;}
        return PlayerSection(art,string.IsNullOrEmpty(song)?source:song,string.IsNullOrEmpty(artist)?source:artist,
            buttons.Prev,buttons.Play,buttons.Next,sources.Length>1?IconButton("Проигрыватели","\uE8FD",()=>Go("media")):null,seek,pos,duration);
    }
}
