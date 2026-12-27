using System.Text.Json;

namespace GlassKit.Dock;
record Options
{
    public BarPlan Bar {get;init;}=new();
    public string WeatherPoint {get;init;}="";
    public string[] RunningOrder {get;init;}=[];
    public Pin[] Pins {get;init;}=[Explorer()];
    public string[] Excluded {get;init;}=[];
    public Theme Theme {get;init;}=Theme.System;
    public Effects Effects {get;init;}=Effects.Glass;
    public int Size {get;init;}=52;
    public int Icon {get;init;}=30;
    public int Offset {get;init;}=10;
    public int Delay {get;init;}=350;
    public int Motion {get;init;}=100;
    [System.Text.Json.Serialization.JsonIgnore] public GlassStyle Material {get;init;}
    public bool Preview {get;init;}=true;
    public bool Audio {get;init;}=true;
    public bool Wheel {get;init;}=true;
    public bool Indicators {get;init;}=true;
    static Pin Explorer(){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        return new(path,"Проводник",path);
    }
    static string FileName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassKit","modules","dock","settings.json");
    public static Options Load(){
        try{return Read(File.ReadAllText(FileName));}catch(Exception){return new();}
    }
    internal static Options Read(string text){
            using var json=JsonDocument.Parse(text);
            var p=json.RootElement.Deserialize<Options>()!;
            // Existing profiles used an unconditional appbar. New profiles start floating.
            if(json.RootElement.ValueKind!=JsonValueKind.Object||p==null||p.Bar==null)throw new InvalidDataException("Недопустимый профиль Glass Dock.");
            bool legacy=!json.RootElement.TryGetProperty("Bar",out var bar)||bar.ValueKind!=JsonValueKind.Object||!bar.TryGetProperty("ReserveSpace",out _);
            if(p!=null&&p.Pins!=null&&p.RunningOrder!=null&&p.Bar is {Margin:>=14 and <=24}&&p.Size is >=48 and <=84 && p.Icon is >=26 and <=48 && p.Offset is >=10 and <=60 &&
                p.Delay is >=100 and <=1500 && p.Motion is >=0 and <=120 && p.Excluded!=null &&
                p.Pins.All(i=>i!=null&&!string.IsNullOrEmpty(i.Key)&&i.Name!=null&&i.Launch!=null)&&
                p.Pins.Select(i=>i.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count()==p.Pins.Length){
                // Upgrade the old geometry without dropping pins or exclusions.
                return p with{Size=p.Size>60?52:p.Size,Icon=p.Icon>36?30:p.Icon,Offset=10,
                    Motion=p.Motion==0?0:100,Bar=p.Bar with{ReserveSpace=legacy||p.Bar.ReserveSpace,Intensity=Math.Clamp(p.Bar.Intensity,0,2),
                        CenterPinHotkey=p.Bar.CenterPinHotkey is >=0 and <=3?p.Bar.CenterPinHotkey:0,Corners=p.Bar.Corners?.Checked()}};
            }
        throw new InvalidDataException("Недопустимый профиль Glass Dock.");
    }
    public static void OfferImport(){
        if(File.Exists(FileName))return;
        try{
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
            var value=new Options();
            if(Directory.Exists(folder)){
                var pins=new List<Pin>();
                foreach(var path in Directory.EnumerateFiles(folder,"*.lnk")){
                    try{
                        var pin=FromFile(path);
                        if(pin!=null&&!pins.Any(p=>p.Key.Equals(pin.Key,StringComparison.OrdinalIgnoreCase)))pins.Add(pin);
                    }catch(Exception){}
                }
                if(pins.Count>0&&System.Windows.MessageBox.Show(
                    $"Импортировать ярлыки панели задач Windows ({pins.Count})? Порядок можно изменить перетаскиванием.",
                    "Glass Dock",System.Windows.MessageBoxButton.YesNo,System.Windows.MessageBoxImage.Question)==System.Windows.MessageBoxResult.Yes)
                    value=value with{Pins=pins.ToArray()};
            }
            value.Save(new Options());
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
    }
    public Options Save(Options original)=>SettingsTransaction.Update(FileName,original,this,Read);
}

abstract class Surface : Panel, IDisposable
{
    readonly Dictionary<string,(nint Icon,uint Serial)> icons=new(StringComparer.OrdinalIgnoreCase);
    uint serial;
    protected readonly Dispatcher Ui=Dispatcher.CurrentDispatcher;
    readonly int thread=GetCurrentThreadId();
    protected Options Config=null!;
    protected Control[] Items=[];
    protected override Control[] Controls=>Items;
    protected bool Motion;
    protected SurfaceInk Palette;
    protected uint Ink=>Palette.Text;
    protected uint Sub=>Palette.Subtle;
    protected uint Accent=>Palette.Accent;
    protected uint Inset=>Palette.Recess;
    protected override int RenderingOptions=>(Config.Effects==Effects.Eco?1:0)|(Motion?0:2)|(Config.Effects==Effects.Glass?0:4)|((int)Config.Material<<3);
    protected override void SettingsChanged(){
        Light=Config.Theme==Theme.Light||Config.Theme==Theme.System&&Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",0) is 1;
        Palette=GlassKit.Design.Kit.NativeInk(Config.Material,Light);
        Motion=Config.Motion>0&&Config.Effects!=Effects.Eco&&SystemParametersInfoW(0x1042,0,out int enabled,0)&&enabled!=0;
    }
    protected void Show(int x,int bottom,bool slide=false)=>PostThreadMessageW(thread,0x8032,slide?11:6,(nint)(((long)bottom<<32)|(uint)x));
    protected void Redraw(int mode=3,nint data=0)=>PostThreadMessageW(thread,0x8032,mode,data);
    protected bool Visible=>Handle!=0&&IsWindowVisible(Handle);
    protected static void Dot(ref Canvas c,float x,float y,float radius,uint ink,float opacity=1)=>
        c.Add(Shape.Fill,new(x-radius,y-radius,radius*2,radius*2),radius,ink,opacity);
    protected void DrawIcon(ref Canvas c,Tile tile,Box box){
        if(!icons.TryGetValue(tile.App.Key,out var value)){
            value=(Extract(tile),++serial);icons[tile.App.Key]=value;
        }
        if(value.Icon!=0)c.Icon(value.Icon,box,value.Serial);
        else c.Label(tile.App.Name[..Math.Min(2,tile.App.Name.Length)],box,Ink,Font.Title);
    }
    protected void TrimIcons(IEnumerable<Tile> tiles){
        if(icons.Count<=40)return;
        var keep=tiles.Select(t=>t.App.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var key in icons.Keys.Where(k=>!keep.Contains(k)).ToArray()){
            if(icons.Remove(key,out var value)&&value.Icon!=0)DestroyIcon(value.Icon);
        }
    }
    public virtual void Dispose(){
        foreach(var v in icons.Values)if(v.Icon!=0)DestroyIcon(v.Icon);
    }
    protected override void Change(int id,int value){}
    protected override bool Shortcut(int key)=>false;
}

static class Program
{
    [STAThread] static int Main(string[] args){
        if(args is ["--launcher"])return Settings.Standalone();
        if(args is ["--review-launcher-icons",var iconReview])return Search.LauncherWindow.ReviewIcons(iconReview);
        if(args is ["--review-launcher-visual",var visualReview])return Search.LauncherWindow.ReviewSearchVisual(visualReview);
        if(args is ["--review-launcher-composition",var launcherComposition])return Search.LauncherWindow.ReviewSearchComposition(launcherComposition);
        if(args is ["--review-pin-order",var pins])return Settings.ReviewPinOrder(pins);
        if(args is ["--review-dock-interaction",var interaction])return DockInteractionFixture.Run(interaction);
        if(args is ["--review-dock-polish",var polish])return DockPolishFixture.Run(polish);
        if(args is ["--review-audio-badge-invalidation",var badgeReview])return AudioBadgeInvalidationFixture.Run(badgeReview);
        if(args is ["--review-dock-clicks",var clicks])return LiveClickRegressionFixture.Run(clicks);
        if(args is ["--review-mac-shell",var shell])return MacMenuBar.Review(shell);
        if(args is ["--review-mac-policy",var policy])return MacModePolicyFixture.Run(policy);
        if(args is ["--review-mac-status-dispatch",var statusDispatch])return MacStatusDispatchFixture.Run(statusDispatch);
        if(args is ["--review-guard-protocol",var guardFixture])return GuardProtocolFixture.Run(guardFixture);
        if(args is ["--review-guard-child-exit"])return 23;
        if(args is ["--review-guard-child-delay"]){Thread.Sleep(900);return 23;}
        if(args is ["--review-corners",var corners])return Dock.ReviewCorners(corners);
        if(args is ["--review-repeat-probe",var marker,var release])return RepeatProbe(marker,release);
        if(args is ["--review-repeat",var probe])return ReviewRepeat(probe);
        if(args is ["--review-optical",var optics]){
            int result=Edge.ReviewOptics(optics);if(result!=0)return result;
            Card.ReviewLanguageOptics(optics);return 0;
        }
        if(args is ["--review-geometry",var folder])return ReviewGeometry(folder);
        if(args is ["--restore"])return Recovery.Emergency()?0:1;
        if(args is ["--guard",var owner,var key,var height]){
            try{return Recovery.Watch(int.Parse(owner),key,int.Parse(height));}
            catch(Exception e){Recovery.GuardError(e);return 9;}
        }
        using var single=new Mutex(true,@"Local\GlassKit.Dock.1",out bool first);
        if(!first)return 0;
        Recovery.StartDiagnostics();
        Recovery.ParentStage("dock.initial-restore");
        if(!Recovery.Emergency()){Recovery.ParentStage("dock.initial-restore.failed");return 2;}
        Options.OfferImport();
        Recovery.ParentStage("dock.construct");
        using var dock=new Dock();
        try{
            Recovery.ParentStage("dock.start");dock.Start();Recovery.ParentStage("dock.start.complete");
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){
            Recovery.ParentError("dock.start.failed",e);
            Recovery.ParentStage("dock.start.restore",$"confirmed={Recovery.Emergency()}");
            return 3;
        }
        using var control=dock.Listen();
        Recovery.ParentStage("dock.control.ready");
        return dock.Run(hidden:true,hosted:true);
    }
    // Only the known local apphost is launched and it takes the probe branch
    // above: no real Dock, guard, profile, HWND or user apps.
    static int ReviewRepeat(string folder){
        string target=Path.Combine(AppContext.BaseDirectory,"GlassKit.Dock.exe");
        string location=Path.Combine(Path.GetFullPath(folder),"Repeat-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(location);
        string first=Path.Combine(location,"First.pid"),second=Path.Combine(location,"Second.pid"),
            release=Path.Combine(location,"Done");
        var app=new Pin(target,"Repeat fixture",target);
        System.Diagnostics.Process? Start(string marker){
            var info=RepeatLaunchTarget(app);
            if(info==null)return null;
            info.ArgumentList.Add("--review-repeat-probe");info.ArgumentList.Add(marker);info.ArgumentList.Add(release);
            return System.Diagnostics.Process.Start(info);
        }
        try{
            using var a=Start(first);
            if(a==null||!SpinWait.SpinUntil(()=>File.Exists(first)||a.HasExited,4500)||a.HasExited)return 6;
            using var b=Start(second);
            bool overlap=b!=null&&SpinWait.SpinUntil(()=>File.Exists(second)||b.HasExited,4500)&&!a.HasExited&&!b.HasExited;
            File.WriteAllText(release,"ok");
            bool both=overlap&&b!=null&&a.WaitForExit(4500)&&b.WaitForExit(4500)&&
                a.ExitCode==0&&b.ExitCode==0&&a.Id!=b.Id&&File.ReadAllText(first)==a.Id.ToString()&&File.ReadAllText(second)==b.Id.ToString();
            File.WriteAllText(Path.Combine(folder,"DockRepeat.txt"),$"Two simultaneous isolated apphost processes: {both}\n");
            return both?0:6;
        }finally{if(!File.Exists(release))File.WriteAllText(release,"end");}
    }
    static int RepeatProbe(string marker,string release){
        File.WriteAllText(marker,Environment.ProcessId.ToString());
        return SpinWait.SpinUntil(()=>File.Exists(release),10000)?0:6;
    }
    static bool ReviewLaunchRoutes(){
        const string exe=@"E:\fixture\app.exe",lnk=@"E:\fixture\app.lnk";
        var app=new Pin(exe,"Probe",exe);
        System.Diagnostics.ProcessStartInfo? Plan(Pin p)=>RepeatLaunchTarget(p,
            path=>path==exe||path==lnk,shortPath=>shortPath==lnk?exe:null,_=>false);
        WindowInfo a=new(101,20,"A",exe),b=new(102,20,"B",exe),c=new(103,21,"C",exe);
        return Plan(app)?.FileName==exe&&Plan(app with{Launch=lnk})?.FileName==exe&&
            Plan(app with{Launch=@"E:\fixture\other.exe"})==null&&Plan(app with{Launch="cmd.exe /c unsafe"})==null&&
            Plan(app with{Key=@"shell:AppsFolder\Review!App",Launch=@"shell:AppsFolder\Review!App"})==null&&
            Dock.RepeatModifier(5)&&!Dock.RepeatModifier(1)&&!Dock.RepeatModifier(13)&&
            Dock.CycleModifier(9)&&!Dock.CycleModifier(13)&&
            Dock.NextGroupWindow([c,a,b],a.Handle)==b&&Dock.NextGroupWindow([b,c,a],c.Handle)==a&&
            Dock.NextGroupWindow([b with{Presence=WindowPresence.Unavailable},a],a.Handle)==null;
    }
    // Offline validation of the same pure layout used by the real Dock. This
    // entry point exits before installation recovery, mutex, or any HWND creation.
    static int ReviewGeometry(string folder){
        var plan=new BarPlan(AutoHideFloating:true,ShowFloatingHandles:true);
        Rect b=new(-780,1000,-280,1080);
        Rect? Mark(BarPlan p,bool available=true,bool shown=false,bool full=false,bool hiding=false,double scale=1)=>
            Dock.FloatingMarkerTarget(p,b,scale,available,shown,full,hiding);
        bool masks=Mark(plan with{ShowFloatingHandles=false})==null&&Mark(plan with{AutoHideFloating=false})==null&&
            Mark(plan with{ReserveSpace=true})==null&&Mark(plan,available:false)==null&&Mark(plan,shown:true)==null&&
            Mark(plan,full:true)==null&&Mark(plan,hiding:true)==null;
        bool positions=Mark(plan)==new Rect(-551,1073,-509,1076)&&Mark(plan,scale:1.5)==new Rect(-562,1070,-499,1074);
        var wide=Dock.TrayGeometry(plan,400,52);
        var narrow=Dock.TrayGeometry(plan,267,52);
        bool tray=wide.Items.Select(c=>c.Id).SequenceEqual(new[]{2,6,5,3,9})&&wide.Width==267&&
            narrow.Items.Select(c=>c.Id).SequenceEqual(new[]{2,6,5,3,9})&&narrow.Width==267&&
            wide.Items.Zip(wide.Items.Skip(1)).All(pair=>pair.First.Bounds.X+pair.First.Bounds.W==pair.Second.Bounds.X)&&
            wide.Items[0].Bounds.X==10&&wide.Items[^1].Bounds.X+wide.Items[^1].Bounds.W==wide.Width-10;
        foreach(int limit in new[]{74,100,124,134,135,142,143,180,228,266,267,400}){
            var (items,width,more)=Dock.PlanTray(plan,limit,52);
            tray&=width<=limit&&items.Length>0&&items.Any(c=>c.Id==8)==(more.Length>0)&&
                (limit>=135?items.Last().Id==9:items.Length==1&&items[0].Id==8&&more.Any(c=>c.Id==9))&&
                items.All(c=>c.Enabled&&c.Role==Role.Button&&c.Bounds.W>=32&&c.Bounds.X>=0&&c.Bounds.X+c.Bounds.W<=width)&&
                items.Concat(more).Where(c=>c.Id!=8).Select(c=>c.Id).Order().SequenceEqual(new[]{2,3,5,6,9})&&
                items.Zip(items.Skip(1)).All(pair=>pair.First.Bounds.X+pair.First.Bounds.W==pair.Second.Bounds.X);
        }
        bool hotkey=Dock.CenterPinBinding(0)==default&&Dock.CenterPinBinding(4)==default&&
            Dock.CenterPinBinding(1)==(3u,0x20u)&&Dock.CenterPinBinding(2)==(3u,0x44u)&&Dock.CenterPinBinding(3)==(6u,0x20u)&&
            Dock.CenterCanPin(true,false,false,true)&&!Dock.CenterCanPin(true,true,false,true)&&
            !Dock.CenterCanPin(false,false,false,true)&&!Dock.CenterCanPin(true,false,true,true)&&
            !Dock.CenterCanPin(true,false,false,false)&&!Dock.FloatingNeedsLeave(true,true,false,false)&&
            Dock.FloatingNeedsLeave(false,true,false,false)&&Dock.FloatingNeedsLeave(true,true,true,false)&&
            Dock.FloatingNeedsLeave(true,true,false,true);
        Directory.CreateDirectory(folder);
        bool launch=ReviewLaunchRoutes(),clock=Edge.ReviewClock(),languages=Card.ReviewLanguages(),windowStates=Card.ReviewWindowStates(),mediaPolicy=Card.MediaPolicyChecks(),lookRoute=Search.LauncherWindow.LookRouteChecks(),workspaceRoute=Search.LauncherWindow.WorkspaceRouteChecks();
        File.WriteAllText(Path.Combine(folder,"DockGeometry.txt"),$"Visibility exclusions: {masks}\nPhysical DPI bounds: {positions}\nTray command order and narrow fallback: {tray}\nPin chords, fullscreen mask, pinned and independent edges: {hotkey}\nPer-window state, accessibility, live activation policy: {windowStates}\nShift/repeat identity and Ctrl group cycle: {launch}\nClock alignment independent of tray width or DPI: {clock}\nKeyboard chooser geometry and native capitalization: {languages}\nApp media source and capability mapping: {mediaPolicy}\nGlass Look file-only action routing: {lookRoute}\nWorkspace search and explicit launch: {workspaceRoute}\n");
        return masks&&positions&&tray&&hotkey&&launch&&clock&&languages&&windowStates&&mediaPolicy&&lookRoute&&workspaceRoute?0:6;
    }
}
