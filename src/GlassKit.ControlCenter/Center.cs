global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using System.Windows.Input;
global using GlassKit.Design;
global using GlassKit.Core;
global using GlassKit.Audio;
global using static GlassKit.Design.Kit;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Diagnostics;
using Windows.Networking.Connectivity;

namespace GlassKit.ControlCenter;

sealed partial class Center:Window
{
    [STAThread] static void Main(string[] args){
        if(args is ["--review-control-layouts",var layoutDirectory]){Environment.ExitCode=ReviewControlLayouts(layoutDirectory);return;}
        if(args is ["--review-inbox-open",var inboxDirectory]){ReviewInboxOpenOnly(inboxDirectory);return;}
        if(args is ["--review-inbox-lifetime",var lifetimeDirectory]){ReviewInboxLifetimeOnly(lifetimeDirectory);return;}
        if(args is ["--review-opening",var openingDirectory]){ReviewOpeningOnly(openingDirectory);return;}
        if(args is ["--review-panels",var directory]){ReviewPanels(directory);return;}
        if(args is ["--review-pearl",var pearlDirectory]){ReviewPanels(pearlDirectory,Theme.Light);return;}
        if(args is ["--review-input-inventory",var report]){CaptureInputs.ReportCount(report);return;}
        if(args is ["--review-media-inventory",var transportReport]){Task.Run(()=>ReportMedia(transportReport)).GetAwaiter().GetResult();return;}
        if(args is ["--review-bluetooth",var bluetoothReport]){Environment.ExitCode=ReviewBluetooth(bluetoothReport);return;}
        bool bluetooth=args.Contains("--bluetooth");
        using var bluetoothSignal=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Bluetooth);
        bool widgets=args.Contains("--widgets");
        using var widgetSignal=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Widgets);
        bool notifications=args.Contains("--notifications");
        using var notices=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Notices);
        using var toggle=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Toggle,out bool first);
        if(!first){(bluetooth?bluetoothSignal:widgets?widgetSignal:notifications?notices:toggle).Set();return;}
        using var dismiss=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Dismiss);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Center();
        var bt=ThreadPool.RegisterWaitForSingleObject(bluetoothSignal,(_,_)=>window.Dispatcher.BeginInvoke(()=>window.Toggle(false,false,true)),null,-1,false);
        var showWidgets=ThreadPool.RegisterWaitForSingleObject(widgetSignal,(_,_)=>window.Dispatcher.BeginInvoke(()=>window.Toggle(false,true)),null,-1,false);
        var inbox=ThreadPool.RegisterWaitForSingleObject(notices,(_,_)=>window.Dispatcher.BeginInvoke(()=>window.Toggle(true)),null,-1,false);
        var open=ThreadPool.RegisterWaitForSingleObject(toggle,(_,_)=>window.Dispatcher.BeginInvoke(()=>window.Toggle(false)),null,-1,false);
        var close=ThreadPool.RegisterWaitForSingleObject(dismiss,(_,_)=>window.Dispatcher.BeginInvoke(()=>window.HidePanel(true)),null,-1,false);
        app.Startup+=(_,_)=>window.Toggle(notifications,widgets,bluetooth);
        try{app.Run();}finally{bt.Unregister(null);showWidgets.Unregister(null);inbox.Unregister(null);open.Unregister(null);close.Unregister(null);window.HidePanel(true);}
    }

    [StructLayout(LayoutKind.Sequential)] struct Bounds{public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo{public int Size;public Bounds Full,Work;public int Flags;}
    [DllImport("user32")] static extern nint MonitorFromWindow(nint h,int flags);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint h,ref MonitorInfo info);
    [DllImport("user32")] static extern bool GetWindowRect(nint h,out Bounds rect);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] static extern uint GetDpiForWindow(nint h);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,int flags);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h,int id,in int val,int length);
    [DllImport("user32")] static extern bool PostMessageW(nint h,int msg,nint a,nint b);
    delegate void WinEvent(nint hook,uint ev,nint h,int obj,int child,uint tid,uint time);
    [DllImport("user32")] static extern nint SetWinEventHook(uint first,uint last,nint module,WinEvent fn,uint pid,uint tid,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(nint hook);
    readonly WinEvent events;
    [DllImport("user32")] static extern bool GetCursorPos(out System.Drawing.Point p);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32")] static extern nint MonitorFromPoint(System.Drawing.Point point,uint flags);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint monitor,int type,out uint x,out uint y);
    nint hook,handle,tray,focusHook,invokingMonitor,invokingWindow;
    uint invokingPid;
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint GetPropW(nint h,string name);
    bool reviewMacMode;
    bool IsTopTray(nint h){
        if(h==0||!IsWindowVisible(h)||GetPropW(h,CenterLink.MacBarSentinel)!=1||GetWindowThreadProcessId(h,out uint pid)==0)return false;
        try{using var process=Process.GetProcessById((int)pid);return process.ProcessName.Equals("GlassKit.Dock",StringComparison.OrdinalIgnoreCase);}
        catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}catch(System.ComponentModel.Win32Exception){return false;}
    }
    bool LiveTopTray=>IsTopTray(tray)&&CenterLink.FindWindowW(null,CenterLink.MacBarTitle)==tray;
    bool MacMode=>reviewMode?reviewMacMode:LiveTopTray;
    bool LiveTray=>LiveTopTray||tray!=0&&IsWindowVisible(tray)&&CenterLink.FindWindowW(inWidgets?"GlassKit.Dock.Widgets":"GlassKit.Dock.Tray",null)==tray;
    nint PlacementMonitor=>LiveTray?MonitorFromWindow(tray,2):invokingMonitor;
    bool Work(out MonitorInfo mi){
        mi=new(){Size=Marshal.SizeOf<MonitorInfo>()};
        return PlacementMonitor!=0&&GetMonitorInfoW(PlacementMonitor,ref mi);
    }
    void CaptureInvoker(){
        var h=GetForegroundWindow();if(h!=0&&h!=handle&&IsWindowVisible(h)){
            invokingWindow=h;GetWindowThreadProcessId(h,out invokingPid);invokingMonitor=MonitorFromWindow(h,2);
        }else if(h!=handle||invokingMonitor==0){
            invokingWindow=0;invokingPid=0;invokingMonitor=GetCursorPos(out var p)?MonitorFromPoint(p,2):0;
        }
    }
    void ReturnToInvoker(){
        if(reviewMode||invokingWindow==0||!IsWindowVisible(invokingWindow)||
            GetWindowThreadProcessId(invokingWindow,out uint pid)==0||pid!=invokingPid)return;
        SetForegroundWindow(invokingWindow);
    }
    static (int X,int Y) FallbackPosition(Bounds work,int w,int h,double scale){
        int mx=(int)Math.Round(16*scale),my=(int)Math.Round(16*scale);
        return(Math.Max(work.L,work.R-w-mx),Math.Max(work.T,work.B-h-my));
    }
    enum BackStep{Home,WidgetHome,EndEdit,CollapseNotice,Close}
    static BackStep BackTarget(bool widgets,bool editor,string widget,bool inbox,bool hasExpanded,string current)=>
        widgets&&editor?BackStep.EndEdit:widgets&&widget.Length>0?BackStep.WidgetHome:
        inbox&&hasExpanded?BackStep.CollapseNotice:!widgets&&!inbox&&current.Length>0?BackStep.Home:BackStep.Close;
    void Back(){
        if(inNotifications&&CloseCalendarPicker())return;
        if(MacMode&&inNotifications&&BackMacShelf())return;
        switch(BackTarget(inWidgets,editing,detail,inNotifications,expanded.Count!=0,page)){
            case BackStep.Home:Go("");break;
            case BackStep.WidgetHome:VisitWidget("");break;
            case BackStep.EndEdit:editing=false;DrawWidgets();FocusControl("Настроить виджеты");if(!reviewMode)StartSampling();break;
            case BackStep.CollapseNotice:CollapseTopNotice();break;
            default:
                bool restore=!reviewMode&&GetForegroundWindow()==handle;
                HidePanel(true);if(restore)ReturnToInvoker();break;
        }
    }
    bool OverTray()=>LiveTray&&GetWindowRect(tray,out var r)&&GetCursorPos(out var p)&&
        p.X>=r.L&&p.X<r.R&&p.Y>=r.T&&p.Y<r.B;
    readonly DispatcherTimer idle=new(){Interval=TimeSpan.FromMinutes(2)}; // Reuse loaded WPF resources; providers stop immediately while hidden.
    readonly DispatcherTimer fade=new(){Interval=TimeSpan.FromMilliseconds(Tokens.Close)};
    Kit kit=null!;
    CenterOptions options=new();
    Engine? engine;
    Snapshot sound=Snapshot.Empty;
    int epoch;
    bool opened,reviewMode;
    string page="",warning="";
    readonly Border frame=new(){Padding=new Thickness(24,16,24,16),BorderThickness=new Thickness(1)};
    readonly ScrollViewer scroll=new(){HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden};
    Center(){
        Title="Glass Control Center";Width=368;Height=150;ShowInTaskbar=false;Topmost=true;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;UseLayoutRounding=true;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(0),
            GlassFrameThickness=new Thickness(-1),UseAeroCaptionButtons=false});
        SizeToContent=SizeToContent.Manual;
        viewport.ClipToBounds=true;
        viewport.Children.Add(scroll);viewport.Children.Add(rail);frame.Child=viewport;Content=frame;
        scroll.ScrollChanged+=(_,_)=>TrackScroll();
        rail.DragDelta+=(_,e)=>{
            double travel=scroll.ViewportHeight-rail.Height;
            if(travel>0)scroll.ScrollToVerticalOffset(scroll.VerticalOffset+e.VerticalChange*scroll.ScrollableHeight/travel);
        };
        idle.Tick+=(_,_)=>{idle.Stop();if(!opened)Application.Current.Shutdown();};
        fade.Tick+=(_,_)=>{fade.Stop();if(!opened){Hide();ClearClosedContent();}};
        Closing+=(_,e)=>{if(opened){e.Cancel=true;HidePanel();}};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&opened&&!e.Handled){e.Handled=true;Back();}};
        LostMouseCapture+=(_,_)=>SchedulePending();
        LostKeyboardFocus+=(_,_)=>SchedulePending();
        // The non-activating tray takes mouse capture on down and sends Toggle on up.
        Deactivated+=(_,_)=>{if(!reviewMode&&!OverTray())HidePanel();};
        SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(WindowPositionMessage);

        DpiChanged+=(_,e)=>{
            if(e.OldDpi.DpiScaleX==e.NewDpi.DpiScaleX)return;
            Dispatcher.BeginInvoke(()=>{
                if(!opened)return;
                if(inWidgets)DrawWidgets();
                if(inNotifications&&inboxScale!=ScaleFactor)DrawInbox();
                Position();
            });
        };
        events=Observe;
    }
    readonly System.Windows.Controls.Primitives.Thumb rail=new(){
        Width=5,Height=24,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right,
        Visibility=Visibility.Collapsed,Cursor=Cursors.Hand,Opacity=.65,
        Template=new ControlTemplate(typeof(System.Windows.Controls.Primitives.Thumb)){
            VisualTree=RailVisual()
        }
    };
    static FrameworkElementFactory RailVisual(){
        var v=new FrameworkElementFactory(typeof(Border));
        v.SetValue(Border.CornerRadiusProperty,new CornerRadius(3));
        v.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){
            RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
        return v;
    }
    bool longList;
    double targetHeight;
    void TrackScroll(){
        bool needed=longList&&scroll.ScrollableHeight>1&&scroll.ViewportHeight>0;
        rail.Visibility=needed?Visibility.Visible:Visibility.Collapsed;
        if(!needed)return;
        rail.Background=kit.Secondary;
        rail.Height=Math.Max(24,scroll.ViewportHeight*scroll.ViewportHeight/scroll.ExtentHeight);
        rail.Margin=new Thickness(0,(scroll.ViewportHeight-rail.Height)*scroll.VerticalOffset/scroll.ScrollableHeight,0,0);
    }
    [StructLayout(LayoutKind.Sequential)] struct WindowPos{public nint Window,After;public int X,Y,Width,Height,Flags;}
    nint WindowPositionMessage(nint hwnd,int msg,nint a,nint b,ref bool handled){
        // Keep the bottom edge fixed in the same native size transaction as the WPF frame.
        if(msg==0x46&&opened&&!reviewMode&&b!=0){
            var p=Marshal.PtrToStructure<WindowPos>(b);
            if((p.Flags&1)==0&&p.Width>0&&p.Height>0&&Anchor(p.Width,p.Height,out p.X,out p.Y)){
                p.Flags&=~2;Marshal.StructureToPtr(p,b,false);
            }
        }
        return 0;
    }
    void Observe(nint _,uint ev,nint h,int obj,int child,uint tid,uint time){
        if(!opened||obj!=0||child!=0||h==0)return;
        if(ev==3&&h!=handle&&h!=tray&&!OverTray()){HidePanel();return;}
        if(h==tray){
            if(ev is 0x8001 or 0x8003)HidePanel(true);
            else if(ev==0x800b)Position();
        }
        if(ev==0x8002&&(h==CenterLink.FindWindowW("GlassKit023","Glass Audio")||h==CenterLink.FindWindowW("GlassKit.Dock.Card",null)))HidePanel(true);
    }
    double ScaleFactor{
        get{
            if(reviewMode)return 1;
            if(LiveTray&&GetDpiForWindow(tray) is uint dpi&&dpi>0)return dpi/96d;
            if(PlacementMonitor!=0&&GetDpiForMonitor(PlacementMonitor,0,out uint target,out _)==0&&target>0)return target/96d;
            return handle!=0&&GetDpiForWindow(handle) is uint last&&last>0?last/96d:1;
        }
    }
    bool Anchor(int width,int height,out int x,out int y){
        x=y=0;
        if(!LiveTray||!GetWindowRect(tray,out var r)){
            if(!Work(out var fallback))return false;
            (x,y)=FallbackPosition(fallback.Work,width,height,ScaleFactor);return true;
        }
        double scale=ScaleFactor;
        bool top=LiveTopTray;
        int requested=(int)GetPropW(tray,CenterLink.MacAnchorProperty);
        int cx=top&&requested>0&&requested<=r.R-r.L?r.L+requested-1:(r.L+r.R)/2;
        x=top?cx-width*3/4:cx-width/2;
        y=top?r.B+(int)Math.Round(6*scale):r.T+(int)Math.Round((r.B-r.T>dockHeight*scale+16?20:-12)*scale)-height;
        var mi=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        if(GetMonitorInfoW(MonitorFromWindow(tray,2),ref mi)){
            int margin=(int)(10*scale);
            x=Math.Clamp(x,mi.Full.L+margin,Math.Max(mi.Full.L+margin,mi.Full.R-width-margin));
            if(y<mi.Full.T)y=r.B+margin;
            int minY=top?Math.Max(mi.Work.T,r.B+(int)Math.Round(6*scale)):mi.Full.T;
            int maxY=top?mi.Work.B-height:mi.Full.B-height;
            y=Math.Clamp(y,minY,Math.Max(minY,maxY));
        }
        return true;
    }
    int? AvailableAnchorHeight(){
        if(reviewMode||!LiveTray||!GetWindowRect(tray,out var r)||!Work(out var mi))return null;
        int gap=(int)Math.Round(16*ScaleFactor);
        return Math.Max(0,LiveTopTray?mi.Work.B-Math.Max(mi.Work.T,r.B)-gap:r.T-mi.Work.T-gap);
    }
    void Position(){
        if(handle==0)return;
        if(Anchor((int)Math.Round(Width*ScaleFactor),(int)Math.Round(Height*ScaleFactor),out var x,out var y))
            SetWindowPos(handle,0,x,y,0,0,0x15);

    }
    double dockHeight=52;
    readonly Grid viewport=new();
    bool inNotifications,inWidgets;
    void Toggle(bool notifications,bool widgets=false,bool bluetooth=false){
        if(opened&&!inNotifications&&!inWidgets&&bluetooth&&page!="bt"){
            if(!options.Has("bluetooth")&&radio==null&&!radioLoading){radioLoading=true;LoadRadio(epoch);}
            Go("bt");LoadPaired();return;
        }
        if(opened&&inNotifications==notifications&&inWidgets==widgets){HidePanel();return;}
        if(opened)HidePanel(true);else if(IsVisible){Hide();ClearClosedContent();}
        CaptureInvoker();PrepareOpening();
        inNotifications=notifications;inWidgets=widgets;
        frame.Child=notifications?null:viewport;
        BeginAnimation(HeightProperty,null);
        frame.RenderTransform=Transform.Identity;
        idle.Stop();fade.Stop();BeginAnimation(OpacityProperty,null);Opacity=1;
        CenterLink.CloseAudio();
        var style=SharedLook.Load();
        kit=new(style.Theme,style.Effects,Material.Hybrid,style.Motion,style:style.Material);
        handle=new WindowInteropHelper(this).EnsureHandle();
        int dark=kit.Dark?1:0,back=kit.BackdropType(GlassWindowRole.Transient),corners=2;
        DwmSetWindowAttribute(handle,20,dark,4);DwmSetWindowAttribute(handle,33,corners,4);
        bool glass=DwmSetWindowAttribute(handle,38,back,4)==0&&!kit.Solid;
        Background=glass?Brushes.Transparent:kit.Raised;
        HwndSource.FromHwnd(handle)!.CompositionTarget.BackgroundColor=Colors.Transparent;
        panelNativeBackdrop=glass;
        tray=CenterLink.FindWindowW(null,CenterLink.MacBarTitle);
        if(!IsTopTray(tray))tray=CenterLink.FindWindowW(widgets?"GlassKit.Dock.Widgets":"GlassKit.Dock.Tray",null);
        if(!IsWindowVisible(tray))tray=0;
        if(!notifications&&!widgets)options=CenterOptions.Load(SharedLook.Root,MacMode);
        ApplyPanelVisual();
        double available=SystemParameters.WorkArea.Width;
        if(Work(out var area))available=(area.Work.R-area.Work.L)/ScaleFactor;
        Width=Math.Min(notifications?426:widgets?456:MacMode?410:456,Math.Max(180,available-24));
        try{
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(SharedLook.Root,"modules","dock","settings.json")));
            dockHeight=Math.Clamp(json.RootElement.GetProperty("Size").GetInt32(),48,60);
        }catch(Exception){dockHeight=52;}
        opened=true;int session=++epoch;page=bluetooth?"bt":"";warning="";parentControl=null;sound=Snapshot.Empty;
        targetHeight=0;
        if(widgets){StartWidgets();PresentPanel(false);return;}
        if(notifications){OpenInbox();return;}
        BeginFocusUi();connection=("Сеть","Проверка подключения…","\uE839",false,"");StartOpening();
        if(options.Has("volume"))engine=new Engine(s=>Dispatcher.BeginInvoke(()=>{
            if(session!=epoch)return;
            bool list=sound.Default!=s.Default||!sound.Outputs.SequenceEqual(s.Outputs)||sound.Master?.Muted!=s.Master?.Muted||sound.Master?.Actual!=s.Master?.Actual;
            sound=s;
            if(list&&page is "" or "audio")Refresh("volume");else if(s.Master!=null)SyncLevel(s.Master.Level);InitialReady(session,OpeningProvider.Audio);
        }),true);
        if(options.Has("network")){try{NetworkInformation.NetworkStatusChanged+=NetworkChanged;}catch(Exception){}LoadConnection(session);}
        StartDevices(session);
        if(options.Has("media"))StartMedia(session);
    }
    void ClearClosedContent(){
        if(inNotifications)frame.Child=null;
        scroll.Content=null;ForgetPanel();level=null;number=null;mediaHost=null;
    }
    void HidePanel(bool immediate=false){
        if(!opened){if(immediate&&IsVisible){Hide();ClearClosedContent();}return;}
        opened=false;epoch++;CancelOpening();EndFocusUi();
        if(hook!=0)UnhookWinEvent(hook);hook=0;
        if(focusHook!=0)UnhookWinEvent(focusHook);focusHook=0;
        if(!immediate&&kit.Motion&&IsVisible){
            var drop=new TranslateTransform();frame.RenderTransform=drop;
            drop.BeginAnimation(TranslateTransform.YProperty,Curve(0,5,Tokens.Close,true));
            BeginAnimation(OpacityProperty,Curve(Opacity,0,Tokens.Close));fade.Start();
        }else{Hide();ClearClosedContent();}
        idle.Start();
        if(inWidgets){StopWidgets();return;}
        if(inNotifications){StopInbox();return;}
        if(options.Has("network"))try{NetworkInformation.NetworkStatusChanged-=NetworkChanged;}catch(Exception){}
        StopMedia();StopDevices();sound=Snapshot.Empty;inputs=new([],"");inputsLoading=false;connection=("Сеть","Проверка подключения…","\uE839",false,"");
        if(engine is {} old){engine=null;_=System.Threading.Tasks.Task.Run(old.Dispose);}
    }
    void NetworkChanged(object sender)=>Dispatcher.BeginInvoke(()=>{if(opened&&!inWidgets&&!inNotifications){LoadConnection(epoch);if(page=="network")LoadNetworks();}});
    string? parentControl;
    void RememberControl(){
        if(!reviewMode&&frame.IsKeyboardFocusWithin&&Keyboard.FocusedElement is DependencyObject focused)
            parentControl=System.Windows.Automation.AutomationProperties.GetName(focused);
    }
    void FocusControl(string? name){
        if(reviewMode||string.IsNullOrEmpty(name)||!opened||!IsActive)return;
        frame.UpdateLayout();
        var match=Children<Button>(frame).FirstOrDefault(b=>b.IsVisible&&b.IsEnabled&&System.Windows.Automation.AutomationProperties.GetName(b)==name);
        match?.Focus();
    }
    void Go(string next){
        if(next!=""&&page=="")RememberControl();
        page=next;warning="";Render(true);SyncBluetoothVisibility();FocusControl(next==""?parentControl:"Назад");
        if(next=="")parentControl=null;
    }
    void SystemPage(string path){
        try{Process.Start(new ProcessStartInfo("ms-settings:"+path){UseShellExecute=true})?.Dispose();HidePanel(true);}
        catch(Exception){Error("Не удалось открыть параметры Windows");}
    }
    void Settings(){
        if(CenterLink.Signal(CenterLink.Settings)||CenterLink.Launch("Hub","--center"))HidePanel(true);
        else Error("Откройте настройки в GlassKit Hub");
    }
    void Mixer(){
        var h=CenterLink.FindWindowW("GlassKit.Audio.Tray.1","Glass Audio · Tray");
        if(h!=0){HidePanel(true);PostMessageW(h,0x8005,0,0);}
        else if(CenterLink.Launch("Audio","--mixer"))HidePanel(true);
        else SystemPage("apps-volume");
    }
    void Error(string text){warning=text;Refresh();}
}
