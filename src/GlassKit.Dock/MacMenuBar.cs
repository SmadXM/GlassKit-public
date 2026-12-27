using GlassKit.Design;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WPoint=System.Windows.Point;

namespace GlassKit.Dock;

// An opt-in application desktop toolbar, owned by this process. No changes to
// Explorer menus or other applications' WndProcs. Disposing removes only our AppBar.
sealed class MacMenuBar : IDisposable
{
    internal const int HeightDip=30;
    // The tightest usable top bar must fit the logo/app/window area, the
    // permanent local Control Center and one explicit overflow affordance.
    const int MenuMargin=8,MinLeftWidth=120,CenterWidth=36,MoreWidth=34;
    internal const int MinMenuWidthDip=2*MenuMargin+MinLeftWidth+CenterWidth+MoreWidth;
    internal static bool FitsMenuWidth(int physicalWidth,double scale)=>
        double.IsFinite(scale)&&scale>0&&physicalWidth>=Math.Ceiling(MinMenuWidthDip*scale);
    [StructLayout(LayoutKind.Sequential)] struct AppBarData{
        public int Size;
        public nint Window;
        public uint Callback,Edge;
        public Rect Bounds;
        public nint State;
    }
    [StructLayout(LayoutKind.Sequential)] struct Margins{public int Left,Right,Top,Bottom;}
    [DllImport("shell32")] static extern nuint SHAppBarMessage(uint message,ref AppBarData data);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,int flags);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetWindowTextW(nint h,string title);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessageW(string message);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetPropW(nint h,string name,nint value);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint RemovePropW(nint h,string name);
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassNameW(nint h,StringBuilder name,int n);
    [DllImport("user32")] static extern bool IsZoomed(nint h);
    [DllImport("user32")] static extern nint GetSystemMenu(nint h,bool revert);
    [DllImport("user32")] static extern uint GetMenuState(nint menu,uint id,uint flags);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h,int attr,in int value,int bytes);
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(nint h,in Margins margins);
    readonly HwndSource host;
    readonly Action<int,int> invoke;
    readonly Action refresh;
    readonly uint callback=RegisterWindowMessageW("GlassKit.MenuBar.AppBar.1");
    readonly uint restart=RegisterWindowMessageW("TaskbarCreated");
    readonly MenuSurface surface;
    readonly DispatcherTimer statusTimer=new(){Interval=TimeSpan.FromSeconds(5)};
    readonly MacStatusSampler sampler;
    void SampleStatus()=>_ = sampler.SampleAsync();
    AppBarData data;
    Rect? placed;
    Screen? screen;
    bool registered,changing,queued,disposed,fullscreenSuspended;
    bool nativeBackdrop;
    Options? options;
    (bool Light,bool Contrast,bool Motion,bool Transparency,bool Remote,int Tier)? environment;
    internal bool Active=>registered&&placed.HasValue&&!disposed&&IsWindowVisible(host.Handle);
    internal int Bottom=>placed?.B??0;
    internal bool MenuOpen=>surface.PopupOpen;
    internal bool InvokeCornerStatus(int id){
        if(!Active||screen==null||placed is not {} r||id is not (5 or 9))return false;
        int x=r.R-Math.Clamp((int)Math.Round((id==9?75:165)*screen.Scale),1,r.Width);
        Dispatch(id,x);return true;
    }
    internal bool Contains(Point p)=>Active&&placed!.Value.Contains(p);
    internal MacMenuBar(Action<int,int> invoke,Action refresh){
        this.invoke=invoke;this.refresh=refresh;
        host=new HwndSource(new HwndSourceParameters(CenterLink.MacBarTitle){
            WindowStyle=unchecked((int)0x80000000),
            ExtendedWindowStyle=0x08000088, // NOACTIVATE | TOOLWINDOW | TOPMOST
            Width=1,Height=1
        });
        host.AddHook(Message);
        SetWindowTextW(host.Handle,CenterLink.MacBarTitle);
        SetPropW(host.Handle,CenterLink.MacBarSentinel,1);
        surface=new MenuSurface(Dispatch,Overflow.Close);
        sampler=new MacStatusSampler(host.Dispatcher,()=>Active,MacStatusSnapshot.ReadAsync,surface.UpdateSystemStatus);
        surface.BindOwner(host.Handle);
        host.RootVisual=surface.Root; statusTimer.Tick+=(_,_)=>SampleStatus();
        data=new(){Size=Marshal.SizeOf<AppBarData>(),Window=host.Handle,Callback=callback,Edge=1};
    }
    internal static nint ZOrder(bool fullscreenNotice)=>(nint)(fullscreenNotice?1:-1); // HWND_BOTTOM / HWND_TOPMOST
    internal static Rect RequestedBounds(Screen monitor){
        var b=monitor.Full;
        return b with{B=b.T+Math.Max(1,(int)Math.Ceiling(HeightDip*monitor.Scale))};
    }
    internal static Rect QueriedBounds(Rect queried,Screen monitor)=>queried with{
        B=queried.T+RequestedBounds(monitor).Height};
    internal bool Place(Screen monitor,Options next){
        if(disposed||changing||callback==0||!FitsMenuWidth(monitor.Full.Width,monitor.Scale))return false;
        screen=monitor;
        try{
            changing=true;
            if(!registered){
                registered=SHAppBarMessage(0,ref data)!=0;
                if(!registered)return false;
            }
            data.Bounds=RequestedBounds(monitor);
            if(SHAppBarMessage(2,ref data)==0)return false;
            data.Bounds=QueriedBounds(data.Bounds,monitor);
            var expected=data.Bounds;
            if(!FitsMenuWidth(expected.Width,monitor.Scale)||expected.T<monitor.Full.T||expected.B>monitor.Full.B)return false;
            if(placed!=expected||monitor.Area.T<expected.B){
                if(SHAppBarMessage(3,ref data)==0)return false;
                var r=data.Bounds;
                if(!FitsMenuWidth(r.Width,monitor.Scale)||r.Height<=0||r.T<monitor.Full.T||r.B>monitor.Full.B)return false;
                if(!SetWindowPos(host.Handle,ZOrder(fullscreenSuspended),r.L,r.T,r.Width,r.Height,0x0050))return false;
                placed=r;
            }else if(!IsWindowVisible(host.Handle)){
                if(!SetWindowPos(host.Handle,ZOrder(fullscreenSuspended),expected.L,expected.T,expected.Width,expected.Height,0x0050))return false;
            }
            var now=(Kit.Preference("AppsUseLightTheme"),SystemParameters.HighContrast,SystemParameters.ClientAreaAnimation,
                Kit.Preference("EnableTransparency"),SystemParameters.IsRemoteSession,RenderCapability.Tier);
            if(options==null||next.Theme!=options.Theme||next.Effects!=options.Effects||next.Material!=options.Material||next.Motion!=options.Motion||environment!=now){
                Appearance(next);environment=now;surface.InvalidateStyle();
            }
            options=next;
            surface.Set(next,placed!.Value.Width/monitor.Scale,nativeBackdrop);
            if(!statusTimer.IsEnabled){statusTimer.Start();SampleStatus();}
            return Active;
        }finally{changing=false;}
    }
    void Appearance(Options next){
        var kit=new Kit(next.Theme,next.Effects,Material.Hybrid,next.Motion>0,style:next.Material);
        int d=kit.Dark?1:0,b=kit.BackdropType(GlassWindowRole.Transient),none=1;
        DwmSetWindowAttribute(host.Handle,20,d,4);
        DwmSetWindowAttribute(host.Handle,33,none,4); // full-width edge; do not round the screen away
        var margins=new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1};
        nativeBackdrop=!kit.Solid&&DwmSetWindowAttribute(host.Handle,38,b,4)==0&&DwmExtendFrameIntoClientArea(host.Handle,margins)==0;
        if(!nativeBackdrop){
            int disable=1;DwmSetWindowAttribute(host.Handle,38,disable,4);
            DwmExtendFrameIntoClientArea(host.Handle,new Margins());
        }
        host.CompositionTarget!.BackgroundColor=nativeBackdrop?Colors.Transparent:
            kit.Raised is SolidColorBrush solid?solid.Color:Colors.Black;
    }
    internal void Update(Indicators status,MenuWindow? active,bool widgets)=>surface.Update(status,active,widgets);
    internal bool OwnsFocus(nint hwnd)=>hwnd==host.Handle||surface.OwnsFocus(hwnd);
    void Dispatch(int id,int px){
        if(!Active||screen==null||Fullscreen(screen))return;
        if(placed is {} r)SetPropW(host.Handle,CenterLink.MacAnchorProperty,Math.Clamp(px-r.L+1,1,r.Width));
        invoke(id,px);
    }
    nint Message(nint hwnd,int message,nint w,nint l,ref bool handled){
        if(message==0x21){handled=true;return 3;} // ordinary mouse interaction does not steal focus
        if(message==restart&&restart!=0){
            statusTimer.Stop();sampler.Invalidate();
            registered=false;placed=null;fullscreenSuspended=false;surface.Close();surface.ForgetFocus();
            SetWindowPos(host.Handle,0,0,0,0,0,0x0097);
            QueueRefresh();
        }else if(message==callback&&w==2){ // ABN_FULLSCREENAPP: notification covers all monitors.
            fullscreenSuspended=l!=0;
            if(fullscreenSuspended){surface.Close();surface.ForgetFocus();}
            if(registered)SetWindowPos(host.Handle,ZOrder(fullscreenSuspended),0,0,0,0,0x0013);
            // Lower promptly, then re-evaluate the actual primary monitor in Dock.Refresh.
            // A fullscreen event on a different monitor must not release this work area.
            QueueRefresh(force:true);
        }else if((message==callback&&w==1)||message is 0x7e or 0x2e0)
            QueueRefresh();
        return 0;
    }
    void QueueRefresh(bool force=false){
        if(disposed||changing&&!force||queued)return;
        queued=true;
        host.Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>{queued=false;if(!disposed)refresh();});
    }
    internal bool Focus(bool status){
        if(!Active)return false;
        var previous=GetForegroundWindow();
        if(previous!=host.Handle&&!surface.OwnsFocus(previous))surface.RememberFocus(previous);
        if(!SetForegroundWindow(host.Handle)||!OwnsFocus(GetForegroundWindow())){surface.ForgetFocus();return false;}
        if(surface.Focus(status))return true;
        surface.RestoreFocus();return false;
    }
    internal void Dismiss()=>surface.Close();
    public void Dispose(){
        if(disposed)return;disposed=true;statusTimer.Stop();sampler.Dispose();
        surface.Close();surface.ForgetFocus();
        RemovePropW(host.Handle,CenterLink.MacAnchorProperty);
        RemovePropW(host.Handle,CenterLink.MacBarSentinel);
        if(registered){registered=false;SHAppBarMessage(1,ref data);}
        placed=null;
        if(!host.IsDisposed){
            SetWindowPos(host.Handle,0,0,0,0,0,0x0097);
            host.Dispose();
        }
    }

    // Only offer the system commands exposed by the real foreground task's
    // own system menu; capture its identity and revalidate at the time of use.
    internal record MenuWindow(WindowInfo Window,string App,string Class);
    internal static MenuWindow? Target(Tile[] tiles,nint hwnd){
        var root=NormalizeAppWindow(hwnd);
        if(root==0||ShellSurface(root))return null;
        foreach(var tile in tiles)
        foreach(var w in tile.Windows)
            if(w.Handle==root&&Valid(w)){
                string cls=ClassOf(root);
                return cls.Length>0?new(w,tile.App.Name,cls):null;
            }
        // A task intentionally excluded from the lower Dock may still be the
        // active app. Name its process without collecting a window's document title.
        int thread=GetWindowThreadProcessId(root,out int pid);
        string name=ImageName(pid)??"",clsName=ClassOf(root);
        if(thread==0||pid==Environment.ProcessId||name.Length==0||clsName is "WorkerW" or "Progman" or "Shell_TrayWnd"||clsName.Length==0)return null;
        var fallback=new WindowInfo(root,pid,"",name,thread);
        return Valid(fallback)?new(fallback,name.Equals("explorer.exe",StringComparison.OrdinalIgnoreCase)?"Проводник":Path.GetFileNameWithoutExtension(name),clsName):null;
    }
    static string ClassOf(nint hwnd){
        var b=new StringBuilder(160);
        return GetClassNameW(hwnd,b,b.Capacity)>0?b.ToString():"";
    }
    static bool Current(MenuWindow w)=>Valid(w.Window)&&ClassOf(w.Window.Handle)==w.Class;
    static uint State(MenuWindow w,uint command){
        if(!Current(w))return uint.MaxValue;
        var menu=GetSystemMenu(w.Window.Handle,false);
        return menu==0?uint.MaxValue:GetMenuState(menu,command,0);
    }
    static bool Enabled(MenuWindow w,uint command){
        uint v=State(w,command);
        return v!=uint.MaxValue&&(v&3)==0;
    }
    static void Command(MenuWindow w,uint command){
        if(Enabled(w,command))PostMessageW(w.Window.Handle,0x112,(nint)command,0);
    }

    internal record StatusItem(int Id,int Width,string Name,string Icon);
    internal static (StatusItem[] Shown,StatusItem[] Overflow) PlanStatus(BarPlan p,int width){
        var items=new List<StatusItem>();
        if(p.Widgets)items.Add(new(1,34,"Виджеты","widgets"));
        if(p.Tray){
            if(p.Overflow)items.Add(new(2,34,"Дополнительно","down"));
            if(p.Language)items.Add(new(3,48,"Раскладка клавиатуры",""));
            if(p.Volume)items.Add(new(6,34,"Glass Audio","sound"));
        }
        items.Add(new(10,34,"Поиск","search"));
        if(p.Tray&&p.Network)items.Add(new(20,30,"Сеть · параметры Windows","network"));
        if(p.Tray&&p.Bluetooth)items.Add(new(21,30,"Bluetooth · список устройств","bluetooth"));
        if(p.Tray&&p.Battery)items.Add(new(22,36,"Питание · параметры Windows","battery"));
        // Control Center is a local GlassKit command, not a network, battery,
        // Bluetooth or Explorer tray indicator. It remains when Tray is off.
        items.Add(new(5,CenterWidth,"Пункт управления","settings"));
        if(p.Tray&&(p.Clock||p.Date||p.Notices)){
            bool text=p.Clock||p.Date;
            int clockWidth=p.Clock&&p.Date?(width<620?100:148):p.Clock?62:width<620?64:100;
            items.Add(new(9,text?clockWidth:34,p.Notices?"Календарь, уведомления и виджеты":"Календарь",text?"":"bell"));
        }
        // Invalid physical widths are refused by Place before reserving space.
        // At supported compact widths reserve CC + More, leaving at least the
        // existing 120 DIP of left app/menu chrome. Never strand or duplicate CC.
        if(width<MinMenuWidthDip-2*MenuMargin)return([],items.ToArray());
        int available=Math.Max(CenterWidth+MoreWidth,width-170);
        if(items.Sum(i=>i.Width)<=available)return(items.ToArray(),[]);
        var more=new StatusItem(8,MoreWidth,"Ещё","down");
        var keep=new HashSet<int>();
        int remaining=available-more.Width;
        foreach(int id in new[]{5,9,10,3,6,20,21,22,1,2})
            if(items.FirstOrDefault(q=>q.Id==id) is {} item&&item.Width<=remaining){
                keep.Add(id);remaining-=item.Width;
            }
        var show=items.Where(i=>keep.Contains(i.Id)).ToList();
        int clock=show.FindIndex(i=>i.Id==9);
        show.Insert(clock<0?show.Count:clock,more);
        return(show.ToArray(),items.Where(i=>!keep.Contains(i.Id)).ToArray());
    }
    internal enum StatusRoute { Invoke, Language, Additional, More }
    internal static StatusRoute RouteStatus(int id)=>id switch{
        2=>StatusRoute.Additional,3=>StatusRoute.Language,8=>StatusRoute.More,_=>StatusRoute.Invoke};
    internal record AdditionalItem(int Id,string Name,string Icon,string? Detail=null);
    // This is a menu of our real actions, not a reconstruction of Explorer's
    // notification-area icons. Only the final explicit handoff invokes id 2.
    internal static AdditionalItem[] PlanAdditional(IEnumerable<StatusItem> hidden,bool nativeHandoff){
        var items=hidden.Where(i=>i.Id is 1 or 3 or 5 or 6 or 9 or 10 or 20 or 21 or 22)
            .DistinctBy(i=>i.Id).Select(i=>new AdditionalItem(i.Id,i.Name,
                i.Icon.Length!=0?i.Icon:i.Id==3?"keys":"clock")).ToList();
        if(nativeHandoff){
            items.Add(new(15,"Glass Hub","home"));
            items.Add(new(16,"Настройки Glass Dock","settings"));
            items.Add(new(13,"Файловая полка Glass Drop","drop"));
            items.Add(new(2,"Скрытые значки Windows (родной трей)","down","Откроется внизу Windows"));
        }
        return items.ToArray();
    }
    internal static bool DismissMenuKey(Key key)=>key==Key.Escape;
    internal static FocusNavigationDirection? MoveMenuKey(Key key)=>key switch{
        Key.Up=>FocusNavigationDirection.Previous,Key.Down=>FocusNavigationDirection.Next,_=>null};
    internal record struct FocusToken(nint Hwnd,int Pid,int Tid);
    internal static bool MayRestore(FocusToken? saved,FocusToken? current,bool foregroundOwned)=>
        foregroundOwned&&saved is {} target&&target.Hwnd!=0&&target.Pid>0&&target.Tid>0&&current==target;
    static FocusToken? FocusIdentity(nint h){
        if(h==0||!IsWindowVisible(h))return null;
        int tid=GetWindowThreadProcessId(h,out int pid);
        return tid>0&&pid>0?new(h,pid,tid):null;
    }
    // Shared production/fixture visual tree; fixture never constructs HWND/AppBar.
    sealed class MenuSurface(Action<int,int> invoke,Action? beforeMenu=null)
    {
        public Border Root {get;}=new(){UseLayoutRounding=true,SnapsToDevicePixels=true};
        readonly ResourceDictionary resources=new(){Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)};
        Kit kit=null!;
        Options? style;
        int available;
        bool native;
        Grid grid=null!;
        TextBlock appName=null!;
        Button? windowButton,logoButton;
        readonly Dictionary<int,Button> statusButtons=[];
        readonly Dictionary<int,TextBlock> statusText=[];
        Popup? popup;
        MenuWindow? current;
        Indicators? last; MacStatusSnapshot systemStatus=default;
        FocusToken? previousFocus;
        nint ownerHandle;
        bool widgets;
        bool keyboardFocus;
        static int X(FrameworkElement b)=>b.IsLoaded?(int)Math.Round(b.PointToScreen(new WPoint(b.ActualWidth/2,b.ActualHeight)).X):0;
        internal bool PopupOpen=>popup?.IsOpen==true;
        internal bool FocusMarkVisible=>statusText.TryGetValue(9,out var text)&&text.Text.StartsWith("☾ ",StringComparison.Ordinal)||
            statusButtons.TryGetValue(9,out var bell)&&bell.Tag is ValueTuple<bool,bool> state&&state.Item1;
        internal bool OwnsFocus(nint hwnd)=>popup?.IsOpen==true&&popup.Child is {} visual&&PresentationSource.FromVisual(visual) is HwndSource source&&source.Handle==hwnd;
        internal void BindOwner(nint hwnd)=>ownerHandle=hwnd;
        bool ForegroundOwned(nint hwnd)=>hwnd!=0&&(hwnd==ownerHandle||OwnsFocus(hwnd));
        internal void RememberFocus(nint hwnd){previousFocus=FocusIdentity(hwnd);keyboardFocus=true;}
        internal void ForgetFocus(){previousFocus=null;keyboardFocus=false;}
        Button? FocusButton(bool right)=>right?statusButtons.GetValueOrDefault(5):logoButton;
        internal bool Focus(bool right){
            var b=FocusButton(right);
            return b!=null&&Keyboard.Focus(b)!=null;
        }
        internal void RestoreFocus(){
            if(!keyboardFocus)return;
            var previous=previousFocus;
            ForgetFocus();
            if(previous is {} target&&MayRestore(previous,FocusIdentity(target.Hwnd),ForegroundOwned(GetForegroundWindow())))
                SetForegroundWindow(target.Hwnd);
        }
        internal void InvalidateStyle()=>style=null;
        internal void Set(Options o,double width,bool backdrop){
            int w=Math.Max(1,(int)Math.Floor(width));
            if(style==o&&available==w&&native==backdrop)return;
            Close();style=o;available=w;native=backdrop;
            kit=new(o.Theme,o.Effects,Material.Hybrid,o.Motion>0,style:o.Material);
            Root.Background=backdrop&&!kit.Solid?kit.ClearChrome:kit.Raised;
            Root.BorderBrush=kit.Edge;Root.BorderThickness=new Thickness(0,0,0,1);
            Root.Resources.MergedDictionaries.Clear();Root.Resources.MergedDictionaries.Add(resources);
            Root.Height=HeightDip;Root.Width=w;
            grid=new Grid{Margin=new Thickness(MenuMargin,0,MenuMargin,0)};
            grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var plan=PlanStatus(o.Bar,w-2*MenuMargin);
            var left=new Grid();
            left.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            left.ColumnDefinitions.Add(new(){Width=GridLength.Auto,MaxWidth=Math.Max(30,Math.Min(260,w-2*MenuMargin-plan.Shown.Sum(i=>i.Width)-90))});
            left.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            logoButton=Button("GlassKit",kit.Icon("logo",18),32,()=>SystemMenu());
            logoButton.ToolTip=kit.Tip("Меню GlassKit");
            Grid.SetColumn(logoButton,0);left.Children.Add(logoButton);
            appName=kit.Label(current?.App??"Рабочий стол",13,kit.Text,600);
            appName.Margin=new Thickness(8,0,8,0);
            Grid.SetColumn(appName,1);left.Children.Add(appName);
            windowButton=Button("Окно",kit.Label("Окно",13),58,()=>WindowMenu());
            windowButton.IsEnabled=current!=null;
            Grid.SetColumn(windowButton,2);left.Children.Add(windowButton);
            left.HorizontalAlignment=HorizontalAlignment.Stretch;grid.Children.Add(left);
            var right=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            Grid.SetColumn(right,1);grid.Children.Add(right);
            statusText.Clear();statusButtons.Clear();
            foreach(var item in plan.Shown){
                FrameworkElement child;
                if(item.Icon.Length>0)child=kit.Icon(item.Icon,17);
                else {var label=kit.Label(item.Id==9?"—":item.Id==3?"—":item.Name,12,kit.Text,500);statusText[item.Id]=label;child=label;}
                Button b=null!;
                b=Button(item.Name,child,item.Width,()=>{
                    switch(RouteStatus(item.Id)){
                        case StatusRoute.Language:LanguageMenu(b);break;
                        case StatusRoute.Additional:OpenServices(b,[]);break;
                        case StatusRoute.More:OpenMore(b,plan.Overflow);break;
                        default:Run(item.Id,b);break;
                    }
                });
                if(item.Id==5){
                    b.ToolTip=kit.Tip("Пункт управления GlassKit");
                    AutomationProperties.SetHelpText(b,"Открывает локальный пункт управления GlassKit независимо от системных индикаторов.");
                }else b.ToolTip=kit.Tip(item.Name);
                statusButtons[item.Id]=b;right.Children.Add(b);
            }
            Root.Child=grid;
            grid.PreviewKeyDown+=(_,e)=>{
                if(e.Key==Key.Escape){Close();RestoreFocus();e.Handled=true;return;}
                if(e.Key is not(Key.Left or Key.Right)||Keyboard.FocusedElement is not FrameworkElement item)return;
                item.MoveFocus(new TraversalRequest(e.Key==Key.Left?FocusNavigationDirection.Previous:FocusNavigationDirection.Next));e.Handled=true;
            };
            KeyboardNavigation.SetTabNavigation(grid,KeyboardNavigationMode.Cycle);
            if(last is {} state)Update(state,current,widgets); UpdateSystemStatus(systemStatus);
        }
        Button Button(string name,FrameworkElement child,double width,Action run,bool menu=false){
            var b=new Button{Style=(Style)resources["GlassButton"],Background=Brushes.Transparent,Foreground=kit.Text,
                BorderBrush=Brushes.Transparent,Height=menu?34:HeightDip-2,Width=width,
                Margin=new Thickness(0),Padding=new Thickness(menu?8:4,0,menu?8:4,0),
                HorizontalContentAlignment=menu?HorizontalAlignment.Left:HorizontalAlignment.Center,
                Content=child,Cursor=Cursors.Hand};
            AutomationProperties.SetName(b,name);b.Click+=(_,_)=>run();
            return b;
        }
        void Run(int id,FrameworkElement b){
            Close();invoke(id,X(b));
        }
        internal void Update(Indicators st,MenuWindow? next,bool hasWidgets){
            if(current?.Window.Identity!=next?.Window.Identity&&popup?.IsOpen==true)Close();
            current=next;last=st;widgets=hasWidgets;
            if(keyboardFocus&&!ForegroundOwned(GetForegroundWindow()))ForgetFocus();
            if(kit==null)return;
            appName.Text=next?.App??"Рабочий стол";windowButton!.IsEnabled=next!=null;
            if(statusText.TryGetValue(9,out var time)){
                var now=DateTime.Now;var opts=style!.Bar;
                var date=opts.Date?now.ToString(available<620?"ddd d":"ddd d MMM",CultureInfo.CurrentCulture):"";
                var clock=opts.Clock?now.ToString("HH:mm",CultureInfo.CurrentCulture):"";
                var formatted=string.Join("  ",new[]{date,clock}.Where(s=>s.Length>0));
                bool unseen=opts.Notices&&st.Unseen;
                time.Text=st.FocusActive?"☾ "+formatted:unseen?"• "+formatted:formatted;
                time.Foreground=st.FocusActive||unseen?kit.Accent:kit.Text;
                if(statusButtons.TryGetValue(9,out var timeButton))timeButton.ToolTip=kit.Tip(st.FocusActive?"Фокус GlassKit · Календарь":"Календарь, уведомления и виджеты");
            }
            if(statusButtons.TryGetValue(9,out var notices)&&!statusText.ContainsKey(9)){
                bool unseen=style!.Bar.Notices&&st.Unseen;var state=(st.FocusActive,unseen);
                if(notices.Tag is not ValueTuple<bool,bool> old||old!=state){notices.Content=kit.Icon(st.FocusActive?"moon":"bell",17,st.FocusActive||unseen?kit.Accent:kit.Text);notices.Tag=state;}
                notices.ToolTip=kit.Tip(st.FocusActive?"Фокус GlassKit · Уведомления":"Уведомления и виджеты");
            }
            if(statusText.TryGetValue(3,out var language))language.Text=st.Layout;
            if(statusButtons.TryGetValue(6,out var sound)){
                var icon=st.Sound?.Muted==true?"mute":"sound";
                if(sound.Tag as string!=icon){sound.Content=kit.Icon(icon,17);sound.Tag=icon;}
                sound.ToolTip=kit.Tip(st.Sound is {} level?$"Glass Audio · {level.Level}%":"Glass Audio");
            }
        }
        internal void UpdateSystemStatus(MacStatusSnapshot snapshot){
            systemStatus=snapshot;
            if(kit==null)return;
            foreach(int id in new[]{20,21,22}){
                if(!statusButtons.TryGetValue(id,out var button))continue;
                var glyph=snapshot.Presentation(id);
                if(button.Tag is MacStatusPresentation previous&&previous==glyph)continue;
                button.Tag=glyph;
                button.Content=kit.Icon(glyph.Icon,17,glyph.Active?kit.Text:kit.Secondary);
                button.ToolTip=kit.Tip(glyph.Label);
                AutomationProperties.SetName(button,glyph.Label);
            }
        }
        void SystemMenu(){
            var b=logoButton!;
            Show(b,[new("Glass Hub",()=>Run(15,b)),new("Настройки Glass Dock",()=>Run(16,b)),
                new("Пункт управления",()=>Run(5,b)),new("Пуск Windows",()=>Run(11,b)),new("Рабочий стол",()=>Run(12,b)),
                new("Файловая полка Glass Drop",()=>Run(13,b)),new("Вернуть панель Windows",()=>Run(19,b))]);
        }
        void WindowMenu(){
            var b=windowButton!;
            if(current is not {} w)return;
            uint zoom=IsZoomed(w.Window.Handle)?0xF120u:0xF030u;
            Show(b,[new("Свернуть",()=>Command(w,0xF020),Enabled(w,0xF020)),
                new(zoom==0xF120?"Восстановить размер":"Развернуть",()=>Command(w,zoom),Enabled(w,zoom)),
                new("Закрыть окно",()=>Command(w,0xF060),Enabled(w,0xF060))]);
        }
        void LanguageMenu(Button anchor){
            if(current is not {} w||!Current(w)){Run(14,anchor);return;}
            var choices=KeyboardChoice.Read(w.Window.Handle);
            var items=choices.Select(ch=>new MenuEntry((ch.Active?"✓  ":"    ")+ch.Title,()=>{
                if(Current(w)&&!ch.Active)PostMessageW(w.Window.Handle,0x50,0,ch.Layout);
            })).Append(new("Настройки раскладки Windows",()=>Run(14,anchor))).ToArray();
            Show(anchor,items);
        }
        MenuEntry[] AdditionalEntries(Button anchor,StatusItem[] hidden,bool nativeHandoff)=>
            PlanAdditional(hidden,nativeHandoff).Select(item=>new MenuEntry(item.Name,()=>{
                if(item.Id==3){anchor.Dispatcher.BeginInvoke(()=>LanguageMenu(anchor));return;}
                Run(item.Id,anchor);
            },Icon:item.Icon,Detail:item.Detail,Separate:item.Id==2)).ToArray();
        void OpenServices(Button anchor,StatusItem[] hidden)=>
            Show(anchor,AdditionalEntries(anchor,hidden,true),"Служебные",300);
        void OpenMore(Button anchor,StatusItem[] hidden){
            // On narrow layouts the chevron itself can move into More. Merge
            // that submenu with the remaining hidden controls, once only.
            if(hidden.Any(i=>i.Id==2))OpenServices(anchor,hidden);
            else Show(anchor,AdditionalEntries(anchor,hidden,false));
        }
        record MenuEntry(string Name,Action Action,bool Enabled=true,string Icon="",string? Detail=null,bool Separate=false);
        void Show(Button anchor,MenuEntry[] actions,string? header=null,int desiredWidth=248){
            if(popup?.IsOpen==true&&popup.PlacementTarget==anchor){Close();return;}
            Close();
            beforeMenu?.Invoke();
            var (p,_)=CreatePopup(anchor,actions,header,desiredWidth);
            popup=p;p.IsOpen=true;
        }
        (Popup Popup,StackPanel List) CreatePopup(Button anchor,MenuEntry[] actions,string? header,int desiredWidth){
            int width=header is null?desiredWidth:Math.Clamp(available-20,200,desiredWidth);
            var list=new StackPanel{Margin=new Thickness(5)};
            if(header!=null){
                var title=kit.Label(header,14,kit.Text,600);title.Margin=new Thickness(8,5,8,2);
                var hint=kit.Label("Действия GlassKit",12,kit.Secondary);hint.Margin=new Thickness(8,0,8,7);
                list.Children.Add(title);list.Children.Add(hint);
            }
            UIElement child=list;
            if(header!=null){
                child=new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
                    MaxHeight=Math.Max(120,SystemParameters.WorkArea.Height-HeightDip-20)};
            }
            var panel=new Border{Child=child,Background=kit.Raised,BorderBrush=kit.Edge,
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14)};
            Popup? p=null;
            p=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,VerticalOffset=6,
                AllowsTransparency=true,StaysOpen=false,PopupAnimation=PopupAnimation.None,Child=panel};
            foreach(var item in actions){
                if(item.Separate)list.Children.Add(new Border{Height=1,Background=kit.Edge,Margin=new Thickness(8,5,8,5),IsHitTestVisible=false});
                var label=kit.Label(item.Name,13);
                FrameworkElement rowContent=label;
                if(item.Detail!=null){
                    label.TextWrapping=TextWrapping.Wrap;label.TextTrimming=TextTrimming.None;
                    var hint=kit.Label(item.Detail,11,kit.Secondary);hint.TextWrapping=TextWrapping.Wrap;
                    rowContent=Kit.Stack(label,hint);
                }
                if(item.Icon.Length>0)rowContent=Kit.Row((26,kit.Icon(item.Icon,16,kit.Secondary)),(0,rowContent));
                var row=Button(item.Name,rowContent,width,()=>{
                    p.IsOpen=false;item.Action();
                },menu:true);
                if(item.Detail!=null){
                    row.Height=52;row.ToolTip=kit.Tip(item.Name+" · "+item.Detail);
                    AutomationProperties.SetHelpText(row,item.Detail);
                }
                row.IsEnabled=item.Enabled;list.Children.Add(row);
            }
            KeyboardNavigation.SetTabNavigation(panel,KeyboardNavigationMode.Cycle);
            panel.PreviewKeyDown+=(_,e)=>{
                if(DismissMenuKey(e.Key)){p.IsOpen=false;anchor.Focus();e.Handled=true;}
                else if(MoveMenuKey(e.Key) is {} direction&&Keyboard.FocusedElement is UIElement element){
                    element.MoveFocus(new TraversalRequest(direction));e.Handled=true;
                }
            };
            p.Opened+=(_,_)=>{
                panel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                if(kit.Motion){
                    panel.BeginAnimation(UIElement.OpacityProperty,Kit.Curve(0,1,Tokens.Open));
                    var shift=new TranslateTransform();panel.RenderTransform=shift;
                    shift.BeginAnimation(TranslateTransform.YProperty,Kit.Curve(-4,0,Tokens.Open));
                }
            };
            p.Closed+=(_,_)=>{if(ReferenceEquals(popup,p))popup=null;};
            return(p,list);
        }
        // Build the exact production popover without opening a native Popup or
        // sending any system input. The supplied invoke callback is synthetic.
        internal bool ReviewAdditionalPopup(string imagePath){
            var plan=PlanStatus(style!.Bar,available-2*MenuMargin);
            bool merged=plan.Overflow.Any(i=>i.Id==2);
            var anchor=statusButtons.GetValueOrDefault(merged?8:2);
            if(anchor==null)return false;
            var hidden=merged?plan.Overflow:[];
            var entries=AdditionalEntries(anchor,hidden,true);
            var (p,list)=CreatePopup(anchor,entries,"Служебные",300);
            var rows=list.Children.OfType<Button>().ToArray();
            if(rows.Length!=entries.Length||!ReferenceEquals(p.PlacementTarget,anchor)||
                p.Placement!=PlacementMode.Bottom||p.VerticalOffset!=6||p.StaysOpen||p.IsOpen||
                p.Child==null||KeyboardNavigation.GetTabNavigation(p.Child)!=KeyboardNavigationMode.Cycle||
                AutomationProperties.GetName(rows[^1])!="Скрытые значки Windows (родной трей)"||
                !AutomationProperties.GetHelpText(rows[^1]).Contains("внизу Windows")||
                rows.Any(b=>AutomationProperties.GetName(b).Contains("Clipboard",StringComparison.OrdinalIgnoreCase)||AutomationProperties.GetName(b)=="Пункт управления"))return false;
            // Export a genuine production WPF tree without opening a Popup HWND.
            var visual=p.Child;visual.Measure(new Size(400,600));var size=visual.DesiredSize;
            if(size.Width<1||size.Height<1)return false;
            visual.Arrange(new System.Windows.Rect(0,0,size.Width,size.Height));
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(size.Width*1.5),(int)Math.Ceiling(size.Height*1.5),144,144,PixelFormats.Pbgra32);
            bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=File.Create(imagePath))encoder.Save(file);
            var hub=rows.SingleOrDefault(b=>AutomationProperties.GetName(b)=="Glass Hub");
            if(hub==null)return false;
            hub.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            rows[^1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            popup=p;Close();return popup==null&&!p.IsOpen;
        }
        // Offscreen real WPF tree: no HwndSource, Popup.Open or system action.
        internal bool ReviewControlCenterButton(string imagePath,double dpi){
            Root.Measure(new Size(Root.Width,HeightDip));Root.Arrange(new System.Windows.Rect(0,0,Root.Width,HeightDip));Root.UpdateLayout();
            int pixelWidth=(int)Math.Ceiling(Root.Width*dpi/96),pixelHeight=(int)Math.Ceiling(HeightDip*dpi/96);
            var bmp=new RenderTargetBitmap(pixelWidth,pixelHeight,dpi,dpi,PixelFormats.Pbgra32);
            bmp.Render(Root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var file=File.Create(imagePath))encoder.Save(file);
            if(!statusButtons.TryGetValue(5,out var b))return false;
            WPoint origin=b.TranslatePoint(new WPoint(0,0),Root);
            bool useful=b.IsEnabled&&b.Focusable&&b.IsTabStop&&ReferenceEquals(FocusButton(true),b)&&b.ActualWidth>=CenterWidth&&b.ActualHeight>=28&&
                origin.X>=0&&origin.X+b.ActualWidth<=Root.Width+.5&&origin.Y>=0&&origin.Y+b.ActualHeight<=HeightDip+.5&&
                AutomationProperties.GetName(b)=="Пункт управления"&&AutomationProperties.GetHelpText(b).Contains("GlassKit")&&
                KeyboardNavigation.GetTabNavigation(grid)==KeyboardNavigationMode.Cycle;
            // Direct WPF click event is a test of the actual wired action, not physical input.
            b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            return useful;
        }
        internal void Close(){
            if(popup is not {} p)return;
            popup=null;p.IsOpen=false;
        }
    }
    internal static int Review(string folder){
        Directory.CreateDirectory(folder);
        var lines=new List<string>();
        bool ok=true;
        void Check(string n,bool pass){lines.Add((pass?"PASS ":"FAIL ")+n);ok&=pass;}
        Check("Windows retains existing fixed icon and utility controls",DockLayout.Plan(1000,30,30,false)==new DockLayout(30,17,true));
        Check("Mac fits 22 apps without paging by reducing icon pitch",DockLayout.Plan(900,36,22,true) is {Utilities:false,Capacity:>=22,Icon:<36});
        Check("Mac fits typical widescreen row without unnecessary scaling",DockLayout.Plan(1300,30,12,true) is {Utilities:false,Capacity:>=12,Icon:30});
        Check("Mac very narrow still has valid fallback paging",DockLayout.Plan(280,36,90,true) is {Utilities:false,Capacity:>0 and <29,Icon:>=20});
        Check("Mac respects native width and safe paint bounds",DockLayout.Plan(3440,36,200,true) is {Utilities:false,Capacity:<=34,Icon:>=20});
        Check("native Clear chrome has lighter coverage than Regular Liquid, solid Eco preserved",new[]{true,false}.All(light=>Kit.ChromeDensity(GlassStyle.Liquid,light,Effects.Glass)<SurfaceInk.Density(GlassStyle.Liquid,light,Effects.Glass)&&Kit.ChromeDensity(GlassStyle.Liquid,light,Effects.Eco)==1));
        var p=new BarPlan(AutoHideFloating:true,MacMode:true);
        Check("legacy floating hides centre",!Dock.CenterVisible(p with{MacMode=false},false,false,false,false));
        Check("permanent setting shows centre independent of Mac mode",
            Dock.CenterVisible(p with{MacMode=false,KeepCenterVisible=true},false,false,false,false)&&
            Dock.CenterVisible(p with{KeepCenterVisible=true},false,false,false,false));
        Check("turning off keep restores automatic hiding",!Dock.CenterVisible(p,false,false,false,false));
        Check("real fullscreen and transient hide override both pins",
            !Dock.CenterVisible(p with{KeepCenterVisible=true},true,false,true,true)&&
            !Dock.CenterVisible(p with{KeepCenterVisible=true},false,true,true,true));
        Check("Mac focus chords map only opt-in free Ctrl+F2/F3/F8",Dock.MacKey(86)==0x71&&Dock.MacKey(87)==0x72&&Dock.MacKey(88)==0x77&&Dock.MacKey(84)==0);
        Check("normal maximized ordinary windows use same non-full policy",
            Dock.CenterVisible(p with{KeepCenterVisible=true},false,false,false,false));
        Check("top AppBar reservation scales and honors queried edge",RequestedBounds(new("fixture",new(0,0,1920,1040),new(0,0,1920,1080),1))==new Rect(0,0,1920,30)&&
            QueriedBounds(new(-1910,12,0,1080),new("fixture",new(-1920,0,0,1080),new(-1920,0,0,1080),1.75))==new Rect(-1910,12,0,65));
        foreach(int width in new[]{430,640,1366,1920}){
            var (show,more)=PlanStatus(p,width);
            Check($"status {width}: ten actions reachable without duplicates; Clipboard absent",
                show.Concat(more).Select(i=>i.Id).Where(id=>id!=8).Order().SequenceEqual(new[]{1,2,3,5,6,9,10,20,21,22})&&
                show.Sum(i=>i.Width)<=Math.Max(0,width-170)&&
                (more.Length==0||show.Any(i=>i.Id==8)));
        }
        Check("Mac chevron advertises a local additional menu, not native Explorer",
            PlanStatus(p,1366).Shown.Single(i=>i.Id==2).Name=="Дополнительно"&&
            RouteStatus(2)==StatusRoute.Additional&&RouteStatus(8)==StatusRoute.More&&RouteStatus(6)==StatusRoute.Invoke);
        Check("network, Bluetooth and battery independent and individually hideable",PlanStatus(p with{Network=false},1366).Shown.All(i=>i.Id!=20)&&PlanStatus(p with{Bluetooth=false},1366).Shown.All(i=>i.Id!=21)&&PlanStatus(p with{Battery=false},1366).Shown.All(i=>i.Id!=22)&&PlanStatus(p,1366).Shown.Any(i=>i.Id==20)&&PlanStatus(p,1366).Shown.Any(i=>i.Id==21)&&PlanStatus(p,1366).Shown.Any(i=>i.Id==22));
        Check("no internet profile is not asserted as all network disconnected",new MacStatusSnapshot(MacNetwork.Disconnected,MacBluetooth.Unknown).Presentation(20).Label.Contains("профиль"));
        Check("battery indicator differentiates 25 and 85 percent",new MacStatusSnapshot(MacNetwork.Unknown,MacBluetooth.Unknown,25).Presentation(22).Icon!=new MacStatusSnapshot(MacNetwork.Unknown,MacBluetooth.Unknown,85).Presentation(22).Icon);
        Check("Bluetooth absent, unknown and off are never labelled active",new[]{MacBluetooth.Missing,MacBluetooth.Unknown,MacBluetooth.Off}.All(b=>!new MacStatusSnapshot(MacNetwork.Unknown,b).Presentation(21).Active));
        var directUtilities=PlanAdditional([],true);
        Check("Additional menu contains real utilities and only final native tray handoff, no Clipboard",
            directUtilities.Select(i=>i.Id).SequenceEqual(new[]{15,16,13,2})&&directUtilities[^1].Detail=="Откроется внизу Windows");
        var narrowPlan=PlanStatus(p,430);
        var mergedUtilities=PlanAdditional(narrowPlan.Overflow,true);
        Check("narrow hidden actions merge once, stay disjoint from direct actions, and native handoff stays last",
            narrowPlan.Overflow.Any(i=>i.Id==2)&&mergedUtilities[^1].Id==2&&
            mergedUtilities.Select(i=>i.Id).Distinct().Count()==mergedUtilities.Length&&
            !mergedUtilities.Any(i=>i.Id==7||narrowPlan.Shown.Any(d=>d.Id==i.Id))&&
            narrowPlan.Overflow.Where(i=>i.Id!=2).All(i=>mergedUtilities.Any(m=>m.Id==i.Id)));
        Check("no native handoff when overflow setting disabled",!PlanAdditional([new(1,34,"Виджеты","widgets")],false).Any(i=>i.Id==2||i.Id==7));
        Check("keyboard menu policy: Escape dismisses, arrows navigate, no unrelated keys intercepted",
            DismissMenuKey(Key.Escape)&&!DismissMenuKey(Key.Enter)&&MoveMenuKey(Key.Up)==FocusNavigationDirection.Previous&&
            MoveMenuKey(Key.Down)==FocusNavigationDirection.Next&&MoveMenuKey(Key.Tab)==null);
        foreach(int width in new[]{206,236,430,1366}){
            var calls=new List<int>();var menu=new MenuSurface((id,_)=>calls.Add(id));
            menu.Set(new Options{Theme=Theme.Dark,Material=GlassStyle.Liquid,Bar=p,Motion=0},width,false);
            Check($"local top additional popover {width}: bottom anchor, click-away policy, keyboard cycle, actual explicit handoff only",
                calls.Count==0&&menu.ReviewAdditionalPopup(Path.Combine(folder,$"AdditionalMenu-{width}.png"))&&calls.SequenceEqual(new[]{15,2}));
        }
        var hidden=p with{Overflow=false,Language=false,Volume=false,Clock=false,Date=false,Notices=false,Network=false,Bluetooth=false,Battery=false,Widgets=false};
        var hiddenWide=PlanStatus(hidden,1366);
        var hiddenNarrow=PlanStatus(hidden,220);
        Check("disabled status actions stay disabled even in overflow",
            hiddenWide.Shown.Concat(hiddenWide.Overflow).Select(i=>i.Id).Where(id=>id!=8).Order().SequenceEqual(new[]{5,10})&&
            hiddenNarrow.Shown.Concat(hiddenNarrow.Overflow).Select(i=>i.Id).Where(id=>id!=8).Order().SequenceEqual(new[]{5,10}));
        var noticesOnly=PlanStatus(hidden with{Notices=true},1366).Shown.SingleOrDefault(i=>i.Id==9);
        Check("notifications-only status is a bell, not a clock",noticesOnly?.Icon=="bell");
        var noTray=PlanStatus(p with{Tray=false},1366);
        Check("master tray opt-out hides actual status items while keeping local Control Center",noTray.Shown.Select(i=>i.Id).SequenceEqual(new[]{1,10,5}));
        foreach(int width in new[]{190,220,260,300,430,640,1366})
        foreach(var flags in new[]{p,p with{Network=false,Bluetooth=false,Battery=false},hidden,p with{Tray=false},hidden with{Tray=false}}){
            var plan=PlanStatus(flags,width);
            var ids=plan.Shown.Concat(plan.Overflow).Where(x=>x.Id!=8).Select(x=>x.Id).ToArray();
            var expected=new List<int>{5,10};
            if(flags.Widgets)expected.Add(1);
            if(flags.Tray){
                if(flags.Overflow)expected.Add(2);
                if(flags.Language)expected.Add(3);
                if(flags.Volume)expected.Add(6);
                if(flags.Clock||flags.Date||flags.Notices)expected.Add(9);
                if(flags.Network)expected.Add(20);
                if(flags.Bluetooth)expected.Add(21);
                if(flags.Battery)expected.Add(22);
            }
            Check($"local CC direct and all enabled actions reachable: {width}/{flags.Tray}/{flags.Network}/{flags.Widgets}",
                plan.Shown.Count(i=>i.Id==5)==1&&plan.Overflow.All(i=>i.Id!=5)&&
                ids.Order().SequenceEqual(expected.Order())&&plan.Shown.Sum(i=>i.Width)<=width-120&&
                (plan.Overflow.Length!=0)==plan.Shown.Any(i=>i.Id==8));
        }
        foreach(double scale in new[]{1d,1.25,1.5,1.75,2d}){
            int minPixels=(int)Math.Ceiling(MinMenuWidthDip*scale);
            Check($"minimum top-bar geometry at {scale:0.00} DPI scale",
                FitsMenuWidth(minPixels,scale)&&!FitsMenuWidth(minPixels-1,scale)&&
                !FitsMenuWidth(0,scale)&&PlanStatus(p,MinMenuWidthDip-2*MenuMargin).Shown.Any(i=>i.Id==5)&&
                PlanStatus(p,MinMenuWidthDip-2*MenuMargin-1).Shown.Length==0);
        }
        Check("physically impossible or unavailable top bar retains requested Mac and effective Windows fallback",
            !FitsMenuWidth(0,1)&&!FitsMenuWidth(100,double.NaN)&&
            ShellModeStatus.Resolve(true,false,false) is {RequestedMac:true,Mode:ShellPresentation.WindowsFallback});
        // Old profiles keep their exact status settings. No new required JSON field.
        var oldOptions=new Options{Bar=p with{Tray=false,Network=false,Bluetooth=false,Battery=false}};
        var oldJson=System.Text.Json.JsonSerializer.Serialize(oldOptions);
        var roundTrip=Options.Read(oldJson);
        Check("legacy status-disabled profile remains unchanged and still has local CC",roundTrip.Bar==oldOptions.Bar&&
            PlanStatus(roundTrip.Bar,220).Shown.Any(i=>i.Id==5));
        foreach(var theme in new[]{Theme.Light,Theme.Dark})
        foreach(double dpi in new[]{96d,144d,168d})
        foreach(var configuration in new[]{(Name:"NoStatuses",Plan: p with{Network=false,Bluetooth=false,Battery=false},Width:640),
            (Name:"NoTray",Plan:p with{Tray=false},Width:430),(Name:"Compact",Plan:p,Width:236),(Name:"Min",Plan:p,Width:206)}){
            var calls=new List<int>();var view=new MenuSurface((id,_)=>calls.Add(id));
            view.Set(new Options{Theme=theme,Material=GlassStyle.Liquid,Bar=configuration.Plan,Motion=0},configuration.Width,false);
            view.Update(new("РУС","17:26","24.12",new("fixture",62,false,true,"Фон",null)),new(new(0,2,"Fixture",""),"Проводник",""),true);
            view.UpdateSystemStatus(new(MacNetwork.Online,MacBluetooth.On,76,false,false,true));
            var imagePath=Path.Combine(folder,$"CC-{configuration.Name}-{theme}-{dpi}.png");
            Check($"real WPF local Control Center / geometry / named focusable route {configuration.Name}/{theme}/{dpi}",
                view.ReviewControlCenterButton(imagePath,dpi)&&calls.SequenceEqual(new[]{5}));
        }
        var token=new FocusToken(42,123,456);
        Check("foreground token restores only while still owned and identity matches",MayRestore(token,token,true)&&!MayRestore(token,token,false)&&!MayRestore(token,token with{Pid=124},true)&&!MayRestore(token,token with{Tid=457},true)&&!MayRestore(token,null,true));
        Check("global ABN fullscreen notice lowers bar then restores topmost without deciding monitor reservation",ZOrder(true)==1&&ZOrder(false)==-1);
        Check("clock-only and date-only remain real independent text controls",PlanStatus(hidden with{Clock=true},1366).Shown.Single(i=>i.Id==9).Width==62&&PlanStatus(hidden with{Date=true},1366).Shown.Single(i=>i.Id==9).Width==100);
        foreach(var theme in new[]{Theme.Light,Theme.Dark})
        foreach(var material in Enum.GetValues<GlassStyle>())
        foreach(int width in new[]{640,1366}){
            var visual=new MenuSurface((_,_)=>throw new InvalidOperationException("fixture is not interactive"));
            var opts=new Options{Theme=theme,Material=material,Bar=p,Motion=0};
            visual.Set(opts,width,false);
            visual.Update(new("РУС","17:26","24.12",new("fixture",62,false,true,"Фон",null)),new(new(0,2,"Fixture",""),"Проводник",""),true);
            visual.UpdateSystemStatus(new(MacNetwork.Online,MacBluetooth.On,76,false,false,true));
            visual.Root.Measure(new Size(width,HeightDip));visual.Root.Arrange(new System.Windows.Rect(0,0,width,HeightDip));
            var bmp=new RenderTargetBitmap(width,HeightDip,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual.Root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            string path=Path.Combine(folder,$"MenuBar-{theme}-{material}-{width}.png");
            using(var f=File.Create(path))enc.Save(f);
            Check($"{theme}/{material}/{width}: production tree rendered",new FileInfo(path).Length>600);
        }
        var focusView=new MenuSurface((_,_)=>throw new InvalidOperationException("synthetic focus status is not interactive"));
        var focusOptions=new Options{Theme=Theme.Dark,Material=GlassStyle.Liquid,Bar=p,Motion=0};
        var focusData=new Indicators("РУС","17:26","24.12",null,FocusActive:true);
        focusView.Set(focusOptions,1366,false);focusView.Update(focusData,null,true);
        Check("Focus state is actually visible in rendered clock and vanishes on expiry",focusView.FocusMarkVisible);
        focusView.Root.Measure(new Size(1366,HeightDip));focusView.Root.Arrange(new System.Windows.Rect(0,0,1366,HeightDip));
        var focusBmp=new RenderTargetBitmap(1366,HeightDip,96,96,PixelFormats.Pbgra32);focusBmp.Render(focusView.Root);
        var focusEnc=new PngBitmapEncoder();focusEnc.Frames.Add(BitmapFrame.Create(focusBmp));
        using(var focusFile=File.Create(Path.Combine(folder,"MenuBar-Focus-Dark.png")))focusEnc.Save(focusFile);
        focusView.Update(focusData with{FocusActive=false},null,true);
        Check("Focus mark is removed after state clears",!focusView.FocusMarkVisible);
        lines.Add("LIMIT: no system AppBar, real fullscreen or desktop activation in this fixture.");
        lines.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(folder,"MacShell.txt"),lines);
        return ok?0:6;
    }
}
