using GlassKit.Audio;
using Windows.Media.Control;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace GlassKit.Dock;
sealed partial class Card{
    // Do not infer identity from display name, an executable basename, a window title, or the system's current session.
    [StructLayout(LayoutKind.Sequential)]struct MediaKey{public Guid Fmt;public uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)]struct MediaValue{[FieldOffset(0)]public ushort Type;[FieldOffset(8)]public nint Data;}
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface MediaStore{
        [PreserveSig]int GetCount(out uint n);
        [PreserveSig]int GetAt(uint n,out MediaKey key);
        [PreserveSig]int GetValue(ref MediaKey key,out MediaValue value);
    }
    [DllImport("shell32")]static extern int SHGetPropertyStoreForWindow(nint hwnd,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out MediaStore store);
    [DllImport("ole32")]static extern int PropVariantClear(ref MediaValue value);
    static string WindowModel(nint h){
        var iid=typeof(MediaStore).GUID;
        if(SHGetPropertyStoreForWindow(h,ref iid,out var store)<0||store==null)return "";
        try{
            var key=new MediaKey{Fmt=new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Id=5};
            if(store.GetValue(ref key,out var data)<0)return "";
            try{return data.Type==31&&data.Data!=0?Marshal.PtrToStringUni(data.Data)??"":"";}
            finally{PropVariantClear(ref data);}
        }finally{Marshal.ReleaseComObject(store);}
    }
    // Explicit, narrow pilot: the known per-user Spotify desktop installation.
    // Other install locations, Store variants and other apps are not inferred.
    static readonly string SpotifyPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Spotify","Spotify.exe");
    static bool SpotifyTile(Tile t)=>SpotifyTile(t,SpotifyPath);
    static bool SpotifyTile(Tile t,string registeredPath)=>Path.IsPathFullyQualified(registeredPath)&&
        (t.App.Key.Equals(registeredPath,StringComparison.OrdinalIgnoreCase)||t.App.Key.StartsWith(@"shell:AppsFolder\",StringComparison.OrdinalIgnoreCase))&&
        t.Windows.Length is >0 and <=12&&t.Windows.All(w=>w.Path.Equals(registeredPath,StringComparison.OrdinalIgnoreCase));
    static HashSet<string> MediaIds(Tile t){
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(!SpotifyTile(t))return ids;
        var evidence=new List<string>();
        string groupPath=t.Windows[0].Path;
        if(!Path.IsPathFullyQualified(groupPath))return ids;
        foreach(var w in t.Windows){
            // A mixed/inaccessible group is not an unambiguous owner. Every live
            // candidate must agree, not just the first window that happened to match.
            if(!Valid(w)||!string.Equals(w.Path,groupPath,StringComparison.OrdinalIgnoreCase))return ids;
            string path=Identity.PathFor(w.Pid);
            if(!string.Equals(path,groupPath,StringComparison.OrdinalIgnoreCase))return ids;
            string specific=WindowModel(w.Handle);
            if(specific.Length!=0){evidence.Add(specific);continue;}
            string model=Identity.ModelId(w.Pid);
            if(model.Length!=0){evidence.Add(model);continue;}
            if(path.Equals(t.App.Key,StringComparison.OrdinalIgnoreCase))evidence.Add(path);
            else return ids;
        }
        if(UniqueMediaOwner(evidence) is {} owner){
            const string shell=@"shell:AppsFolder\";
            if(t.App.Key.StartsWith(shell,StringComparison.OrdinalIgnoreCase)&&
                !string.Equals(t.App.Key[shell.Length..],owner,StringComparison.OrdinalIgnoreCase))return ids;
            ids.Add(owner);
        }
        return ids;
    }
    static string? UniqueMediaOwner(IEnumerable<string> evidence){
        var all=evidence.ToArray();
        return all.Length>0&&!string.IsNullOrWhiteSpace(all[0])&&all.All(x=>string.Equals(x,all[0],StringComparison.OrdinalIgnoreCase))?all[0]:null;
    }
    // Returns a unique index or -1 (none) / -2 (ambiguous).
    static int Match(IReadOnlyCollection<string> ids,string[] sources){
        int found=-1;for(int i=0;i<sources.Length;i++){
            if(!ids.Contains(sources[i],StringComparer.OrdinalIgnoreCase))continue;
            if(found>=0)return -2;found=i;
        }
        return found;
    }
    readonly record struct MediaState(bool Match,bool Ambiguous,bool Playing,bool Previous,bool Toggle,bool Next);
    static MediaState Flags(Status s,bool prev,bool next,bool play,bool pause,bool toggle){
        bool on=s==Status.Playing,off=s is Status.Paused or Status.Stopped;
        bool usable=on||off;
        return new(true,false,on,usable&&prev,on?(pause||toggle):off&&(play||toggle),usable&&next);
    }
    static MediaState ReadFlags(Session s){
        var p=s.GetPlaybackInfo();var c=p.Controls;
        return Flags(p.PlaybackStatus,c.IsPreviousEnabled,c.IsNextEnabled,c.IsPlayEnabled,c.IsPauseEnabled,c.IsPlayPauseToggleEnabled);
    }
    static bool Allowed(MediaState s,int id)=>s.Match&&!s.Ambiguous&&(id switch{40=>s.Previous,41=>s.Toggle,42=>s.Next,_=>false});
    internal static bool MediaPolicyChecks(){
        string[] ids=["Glass.Demo!App"];
        var paused=Flags(Status.Paused,false,true,true,false,false);
        var idle=Flags(Status.Closed,true,true,true,true,true);
        const string known=@"C:\Fixture\Spotify\Spotify.exe";
        var spotify=new Tile(new(known,"Player",known),[new(10,20,"Window",known)],true);
        return SpotifyTile(spotify,known)&&!SpotifyTile(spotify with{Windows=[]},known)&&
            !SpotifyTile(spotify with{Windows=[new(10,20,"Spotify",@"D:\Other\Spotify.exe")]},known)&&
            !SpotifyTile(spotify with{Windows=[spotify.Windows[0],new(11,21,"Other",@"D:\Other\Spotify.exe")]},known)&&
            !SpotifyTile(spotify with{App=new(@"C:\Fixture\Other.exe","Spotify",known)},known)&&
            Match(ids,["Other.Player","glass.demo!app"])==1&&Match(ids,["Other.Player"])==-1&&
            Match(ids,["Glass.Demo!App","Glass.Demo!App"])==-2&&Match([@"C:\Apps\example.exe"],["example.exe"])==-1&&
            UniqueMediaOwner(["A!App","a!app"])=="A!App"&&UniqueMediaOwner(["A!App","B!App"])==null&&
            UniqueMediaOwner([])==null&&UniqueMediaOwner(["","A!App"])==null&&
            !Allowed(paused,40)&&Allowed(paused,41)&&Allowed(paused,42)&&!Allowed(idle,41)&&!Allowed(idle,40)&&!Allowed(idle,42)&&
            !Allowed(paused with{Ambiguous=true},41)&&!Allowed(paused,43)&&
            !Allowed(Flags(Status.Playing,false,false,true,false,false),41)&&!Allowed(default,41);
    }
    Manager? mediaManager;Session? mediaSession;string? mediaOwner;
    long mediaEpoch;bool mediaBusy,mediaFailed,mediaReady;MediaState media;

    void StopCardMedia(){
        mediaEpoch++;
        if(mediaManager!=null)try{mediaManager.SessionsChanged-=SessionsChanged;}catch(Exception){}
        if(mediaSession!=null)try{mediaSession.PlaybackInfoChanged-=PlaybackChanged;}catch(Exception){}
        mediaManager=null;mediaSession=null;mediaOwner=null;media=default;mediaReady=mediaBusy=mediaFailed=false;
    }
    async void StartCardMedia(){
        long epoch=mediaEpoch;
        try{
            var manager=await Manager.RequestAsync();
            _=Ui.BeginInvoke(()=>{
                if(epoch!=mediaEpoch||!showing)return;
                mediaManager=manager;manager.SessionsChanged+=SessionsChanged;RefreshMedia();
            });
        }catch(Exception){_=Ui.BeginInvoke(()=>{if(epoch!=mediaEpoch||!showing)return;mediaReady=true;MediaLayout();});}
    }
    void SessionsChanged(Manager sender,Windows.Media.Control.SessionsChangedEventArgs args){
        _=Ui.BeginInvoke(()=>{if(showing&&mediaManager==sender)RefreshMedia();});
    }
    void PlaybackChanged(Session sender,Windows.Media.Control.PlaybackInfoChangedEventArgs args){
        _=Ui.BeginInvoke(()=>{if(showing&&mediaSession==sender)RefreshMedia();});
    }
    (Session? Session,bool Ambiguous) Lookup(){
        if(mediaManager==null)return(default,false);
        var sessions=mediaManager.GetSessions();
        if(sessions.Count>64)return(default,true);
        var entries=sessions.ToArray();int n=Match(MediaIds(tile),entries.Select(s=>s.SourceAppUserModelId).ToArray());
        return(n>=0?entries[n]:null,n==-2);
    }
    void RefreshMedia(){
        bool wasReady=mediaReady;mediaReady=true;var prior=media;Session? target=null;string? owner=null;
        try{
            var pick=Lookup();target=pick.Session;
            media=target!=null?ReadFlags(target):new(false,pick.Ambiguous,false,false,false,false);
            owner=target?.SourceAppUserModelId;
        }catch(Exception){media=default;target=null;owner=null;}
        bool ownerChanged=!string.Equals(owner,mediaOwner,StringComparison.OrdinalIgnoreCase);
        mediaOwner=owner;
        if(ownerChanged||prior!=media){
            mediaFailed=false;
            if(Pressed is >=40 and <=43){ClearInteraction();interacting=false;}
        }
        if(!ReferenceEquals(target,mediaSession)){
            if(mediaSession!=null)try{mediaSession.PlaybackInfoChanged-=PlaybackChanged;}catch(Exception){}
            mediaSession=target;
            if(target!=null)try{target.PlaybackInfoChanged+=PlaybackChanged;}catch(Exception){}
        }
        if(!wasReady||ownerChanged||prior!=media)MediaLayout();
    }
    void MediaLayout(){
        if(!showing||actions||devices)return;
        int previous=Height,oldFocus=Focus;var prior=Items;
        Layout();NotifyControlsChanged(prior,oldFocus);
        if(previous!=Height)Present();else Redraw();
    }
    void MediaControls(List<Control> list,ref int y){
        if(Master||Shell||Languages!=null||tile.TrayActions!=null||!SpotifyTile(tile)||mediaFailed)return;
        var supported=new[]{40,41,42}.Where(id=>Allowed(media,id)).ToArray();
        if(supported.Length==0)return;
        int x=Pad+(ContentWidth-supported.Length*46)/2;
        for(int i=0;i<supported.Length;i++){
            int id=supported[i];
            list.Add(new(id,Role.Button,id switch{40=>"Предыдущая композиция",41=>media.Playing?"Приостановить":"Воспроизвести",_=>"Следующая композиция"},
                new(x+46*i,y,44,32),!mediaBusy));
        }
        y+=36;
    }
    void PaintMedia(ref Canvas c,Control item){
        var b=item.Bounds;float x=b.X+b.W/2,y=b.Y+b.H/2;uint fg=item.Enabled?Ink:Sub;
        if(item.Enabled&&(Hover==item.Id||item.Id==41))c.Add(Shape.Fill,b,10,Accent,Hover==item.Id?.22f:.12f);
        if(item.Id==41&&media.Playing){c.Line(x-3,y-5,x-3,y+5,fg,2);c.Line(x+3,y-5,x+3,y+5,fg,2);}
        else{
            int sign=item.Id==40?-1:1;
            c.Line(x-4*sign,y-5,x+4*sign,y,fg,1.8f);c.Line(x+4*sign,y,x-4*sign,y+5,fg,1.8f);c.Line(x-4*sign,y+5,x-4*sign,y-5,fg,1.6f);
            if(item.Id!=41)c.Line(x+7*sign,y-5,x+7*sign,y+5,fg,1.8f);
        }
        if(Focus==item.Id)c.Add(Shape.Outline,b,9,Accent,.8f);
    }
    async void ActivateMedia(int id){
        if(!showing||actions||devices||Master||Shell||Languages!=null||tile.TrayActions!=null||!SpotifyTile(tile))return;
        if(mediaBusy||mediaFailed||!Allowed(media,id)||!Items.Any(i=>i.Id==id&&i.Enabled))return;
        long epoch=mediaEpoch;var expected=mediaSession;bool ok=false;
        try{
            var pick=Lookup();var target=pick.Session;
            // Projection wrappers need not be reference-equal. Both source IDs must agree;
            // the clicked app and the unique target were independently resolved again just above.
            if(target==null||expected==null||!string.Equals(target.SourceAppUserModelId,expected.SourceAppUserModelId,StringComparison.OrdinalIgnoreCase)){RefreshMedia();return;}
            var observed=ReadFlags(target);
            if(!Allowed(observed,id)||(id==41&&observed.Playing!=media.Playing)){RefreshMedia();return;}
            var ctrl=target.GetPlaybackInfo().Controls;
            mediaBusy=true;MediaLayout();
            ok=id switch{
                40 when ctrl.IsPreviousEnabled=>await target.TrySkipPreviousAsync(),
                42 when ctrl.IsNextEnabled=>await target.TrySkipNextAsync(),
                41 when observed.Playing&&ctrl.IsPauseEnabled=>await target.TryPauseAsync(),
                41 when !observed.Playing&&ctrl.IsPlayEnabled=>await target.TryPlayAsync(),
                41 when ctrl.IsPlayPauseToggleEnabled=>await target.TryTogglePlayPauseAsync(),_=>false};
        }catch(Exception){ok=false;}
        finally{
            _=Ui.BeginInvoke(()=>{if(epoch!=mediaEpoch||!showing)return;bool attempted=mediaBusy;mediaBusy=false;if(attempted)mediaFailed=!ok;RefreshMedia();MediaLayout();});
        }
    }
}
