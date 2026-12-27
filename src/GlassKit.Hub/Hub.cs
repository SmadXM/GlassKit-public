global using System.IO;
global using System.Diagnostics;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using GlassKit.Core;
global using GlassKit.Design;
global using Microsoft.Win32;
global using static GlassKit.Design.Kit;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassKit.Hub;

sealed partial class Hub : Window
{
    // SDK project Version is the build authority; strip the assembly revision
    // (usually .0) and never report a version from a different installed module.
    static readonly Version? BuildVersion=typeof(Hub).Assembly.GetName().Version;
    static readonly string DisplayVersion=BuildVersion is {Build:>=0} version?version.ToString(3):BuildVersion?.ToString()??"—";
    [STAThread] static int Main(string[] args){
        if(args is ["--review-center-editor",var controlDirectory])return ReviewCenterEditor(controlDirectory);
        if(args is ["--review-hub-polish",var directory])return HubPolishReview.Run(directory);
        using var mutex=new Mutex(true,@"Local\GlassKit.Hub.1",out bool first);
        byte route=HubReopen.Parse(args);
        if(!first){
            if(HubReopen.Forward(HubReopen.Name,route,true,1600).GetAwaiter().GetResult())return 0;
            // An older Hub can be raised but cannot open the requested page.
            // Never report an explicit deep link as delivered when the receiver didn't acknowledge it.
            if(route!=0)return 2;
            using var self=Process.GetCurrentProcess();
            foreach(var p in Process.GetProcessesByName("GlassKit.Hub")){
                using(p)try{
                    if(p.SessionId!=self.SessionId||p.MainWindowHandle==0||p.MainWindowTitle!="GlassKit Hub")continue;
                    if(IsIconic(p.MainWindowHandle))ShowWindowAsync(p.MainWindowHandle,9);
                    SetForegroundWindow(p.MainWindowHandle);return 0;
                }catch(InvalidOperationException){}
            }
            return 2;
        }
        var app=new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var hub=new Hub();
        if(route!=0)hub.page=route;
        using var lifetime=new CancellationTokenSource();
        var listener=HubReopen.Listen(HubReopen.Name,hub.RequestRoute,lifetime.Token);
        using var settings=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.Settings);
        var subscription=ThreadPool.RegisterWaitForSingleObject(settings,(_,_)=>hub.Dispatcher.BeginInvoke(()=>{
            hub.OpenRoute(8);
        }),null,-1,false);
        using var widgets=new EventWaitHandle(false,EventResetMode.AutoReset,CenterLink.WidgetSettings);
        var edit=ThreadPool.RegisterWaitForSingleObject(widgets,(_,_)=>hub.Dispatcher.BeginInvoke(()=>{
            hub.OpenRoute(10);
        }),null,-1,false);
        try{return app.Run(hub);}finally{
            edit.Unregister(null);subscription.Unregister(null);
            lifetime.Cancel();listener.GetAwaiter().GetResult();
        }
    }

    internal Task<bool> RequestRoute(byte target,CancellationToken token)=>
        Dispatcher.InvokeAsync(()=>OpenRoute(target),DispatcherPriority.Normal,token).Task;

    bool OpenRoute(byte target){
        if(closed||busy||Dispatcher.HasShutdownStarted)return false;
        // The review window never becomes visible and never takes desktop focus.
        if(reviewSave==null){
            if(WindowState==WindowState.Minimized)SystemCommands.RestoreWindow(this);
            if(!IsVisible)Show();
            Activate();
        }
        if(target!=0&&(page!=target||query.Length!=0))Navigate(target);
        return true;
    }

    [DllImport("user32")] static extern bool IsIconic(nint hwnd);

    [DllImport("user32")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] static extern bool ShowWindowAsync(nint hwnd,int command);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int key,in int value,int size);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2.5)};
    readonly string[] pages=["Главная","Модули","Внешний вид","Интеграции","Обновления","Настройки","О проекте","Glass Dock","Control Center","Уведомления","Виджеты","Поиск","Glass Clipboard","Glass Look","Glass Workspace","Glass Drop","Glass Studio","Glass Actions","Glass Workspace Pro"];
    readonly string[] symbols=["home","modules","paint","link","reset","settings","info","dock","audio","bell","widgets","search","clipboard","look","layers","folder","paint","settings","layers"];
    readonly ScrollViewer viewport=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    Kit kit=null!;
    int page,filter;
    bool busy,polling,closed;
    readonly Dictionary<string,Module> modules=new();
    readonly Dictionary<string,TextBlock> metrics=new();
    readonly TextBlock sum=new();
    readonly Action<SharedLook>? reviewSave;
    internal Hub(SharedLook? sample=null,Action<SharedLook>? sampleSink=null){
        reviewSave=sampleSink;
        style=sample ?? (File.Exists(Path.Combine(SharedLook.Root,"appearance-v1.json"))?SharedLook.Load():new(Audio:true,Dock:true));
        Icon=HubMark.Icon(new Kit(style.Theme,style.Effects,Material.Hybrid,false,style:style.Material));
        Title="GlassKit Hub";MinWidth=860;MinHeight=580;
        Width=Math.Min(1120,SystemParameters.WorkArea.Width);Height=Math.Min(746,SystemParameters.WorkArea.Height);
        WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
        // The system owns caption buttons, resize borders, Snap, system menu and caption drag/double-click.
        WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;
        SourceInitialized+=(_,_)=>Draw();
        PreviewKeyDown+=FindKeys;
        Closed+=(_,_)=>EndFeaturePage();
        // The visual check uses the real window and controls, but no polling, IPC or profile writes.
        if(sampleSink!=null){page=2;return;}
        Restore();
        try{Directory.CreateDirectory(root);File.WriteAllText(Path.Combine(root,"application.txt"),Environment.ProcessPath!);}
        catch(IOException){}catch(UnauthorizedAccessException){}
        Loaded+=OnLoaded;
        timer.Tick+=async (_,_)=>await Poll();
        StateChanged+=(_,_)=>{if(WindowState==WindowState.Minimized)timer.Stop();else timer.Start();};
        Closing+=(_,e)=>{if(busy){e.Cancel=true;return;}closed=true;timer.Stop();SaveBounds();SystemEvents.UserPreferenceChanged-=Changed;};
        SystemEvents.UserPreferenceChanged+=Changed;
    }
    void Changed(object? sender,UserPreferenceChangedEventArgs e){
        if(e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
            Dispatcher.BeginInvoke(()=>{if(!closed&&!busy)Draw();});
    }
    TextBlock T(string s,double size=14,Brush? b=null,int weight=400)=>kit.Label(s,size,b,weight);
    TextBlock Glyph(string s,Brush? brush=null,double size=17){
        var t=T(s,size,brush);t.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");return t;
    }
    Border Box(UIElement content,int pad=20,Brush? bg=null,int radius=12)=>new(){
        Background=bg??kit.Inset,CornerRadius=new(radius),BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0),
        Padding=new(pad),Child=content};
    void Draw(){
        kit=new(style.Theme,style.Effects,Material.Hybrid,style.Motion,style:style.Material){ToggleLabels=("Вкл","Выкл")};
        var h=new WindowInteropHelper(this).Handle;
        FontFamily=kit.Font;
        Icon=HubMark.Icon(kit);
        bool glass=ApplyCaption(h);Background=glass?Brushes.Transparent:kit.Raised;
        var layer=new DockPanel{Background=glass?kit.Shell:kit.Raised};
        var rail=new DockPanel{Width=201,Margin=new(14,12,14,14)};
        var identity=Row((38,Mark("Hub",28)),(0,T("GlassKit",17,null,600)));
        identity.Height=38;identity.Margin=new(9,0,0,6);DockPanel.SetDock(identity,Dock.Top);rail.Children.Add(identity);
        var finder=Finder();DockPanel.SetDock(finder,Dock.Top);rail.Children.Add(finder);
        Button Nav(int i){
            bool on=i==page;
            var fg=on?kit.Text:kit.Secondary;
            var icon=new Border{Width=25,Height=25,CornerRadius=new(8),HorizontalAlignment=HorizontalAlignment.Left,Background=Brushes.Transparent,Child=kit.Icon(symbols[i],16,on?kit.Accent:kit.Secondary)};
            var btn=kit.Button(pages[i],()=>Navigate(i),"Ghost",36,Row((34,icon),(0,T(pages[i],14,fg,on?620:450))));
            btn.HorizontalContentAlignment=HorizontalAlignment.Stretch;btn.Padding=new(13,0,5,0);
            btn.Margin=new(0,0,0,3);
            if(on){btn.Background=kit.Selection;btn.BorderBrush=kit.Contrast?kit.Text:Brushes.Transparent;}
            return btn;
        }
        var foot=Stack(Nav(6),Gap(2),Row((17,Gap(1)),(0,T("GlassKit   /   "+DisplayVersion,12,kit.Muted))));
        DockPanel.SetDock(foot,Dock.Bottom);rail.Children.Add(foot);
        var groups=Stack();
        void Group(string heading,params int[] entries){
            var label=T(heading,11,kit.Muted,650);label.Margin=new(15,9,0,6);groups.Children.Add(label);
            foreach(var entry in entries)groups.Children.Add(Nav(entry));
        }
        Group("Обзор",0,1); Group("Рабочий стол",7,11,13,14,15,10,8,9,12); Group("Инструменты",16,17,18); Group("Параметры",2,3,4,5);
        rail.Children.Add(kit.ScrollChrome(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=groups}));
        layer.Children.Add(rail);
        if(viewport.Parent is Border parent)parent.Child=null;
        // One quiet reading surface. Navigation remains on the window material.
        var work=Box(kit.ScrollChrome(viewport),0,kit.ContentPlate,16);
        work.Margin=new(0,0,15,15);layer.Children.Add(work);Content=layer;
        RenderPage();
    }
    void Navigate(int i){query="";page=i;viewport.ScrollToTop();Draw();if(reviewSave==null)_=Poll();}
    void RenderPage(){
        EndFeaturePage(); // invalidate immediately before any page/query/theme replacement
        if(HasQuery){Results();return;}
        metrics.Clear();sum.Text="";
        if(sum.Parent is Grid old)old.Children.Remove(sum);
        var body=page switch{0=>Home(),1=>Catalog(),2=>AppearancePage(),3=>Integration(),4=>Updates(),5=>SettingsPage(),7=>TaskbarPage(),8=>CenterPage(),9=>NotificationsPage(),10=>WidgetsPage(),11=>LauncherPage(),12=>ClipboardPage(),13=>LookPage(),14=>WorkspacePage(),15=>DropPage(),16=>StudioPage(),17=>ActionsPage(),18=>WorkspaceProPage(),_=>About()};
        var category=page switch{0 or 1=>"Обзор",7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15=>"Рабочий стол",16 or 17 or 18=>"Инструменты",_=>"Параметры"};
        var content=Stack(T(category,12,kit.Secondary,550),Gap(3),T(page==0?"Ваш GlassKit":pages[page],30,null,600),Gap(20),body);
        content.Margin=new(30,26,30,26);viewport.Content=content;
        if(kit.Motion)content.BeginAnimation(OpacityProperty,new DoubleAnimation(.68,1,TimeSpan.FromMilliseconds(155)));
    }
    FrameworkElement Mark(string id,int size=54){
        if(id=="Hub")return new Image{Source=Icon,Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Left};
        if(id=="Clipboard")return new Image{Source=ClipboardMark.Icon(kit),Width=size,Height=size,HorizontalAlignment=HorizontalAlignment.Left};
        var art=new Canvas{Width=56,Height=56};
        var fill=kit.Inset;
        art.Children.Add(new Border{Width=56,Height=56,CornerRadius=new(17),Background=fill,BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0)});
        if(id=="Audio"){
            int[] heights=[10,22,34,19,12];
            for(int i=0;i<5;i++){
                var bar=new Border{Width=4,Height=heights[i],Background=kit.Accent,CornerRadius=new(2)};
                Canvas.SetLeft(bar,12+i*7);Canvas.SetTop(bar,28-heights[i]*.5);art.Children.Add(bar);
            }
        }else for(int i=0;i<3;i++){
            var path=new System.Windows.Shapes.Path{Data=Geometry.Parse("M 12,17 L 28,24 44,17"),
                Stroke=kit.Accent,StrokeThickness=3,StrokeLineJoin=PenLineJoin.Round,Opacity=1-i*.19};
            Canvas.SetTop(path,i*8);art.Children.Add(path);
        }
        return new Viewbox{Height=size,Width=size,Child=art,HorizontalAlignment=HorizontalAlignment.Left};
    }
    FrameworkElement Home(){
        var available=modules.Values.Where(m=>m.Path!=null).ToArray();
        var body=Stack(T(modules.Count==0?"Проверяем модули…":$"Установлено: {available.Length}   ·   Работает: {available.Count(m=>m.Running)}",14,kit.Secondary));
        body.Children.Add(Gap(18));body.Children.Add(T("Модули",18,null,620));body.Children.Add(Gap(8));
        if(available.Length==0)body.Children.Add(kit.Button("Открыть каталог модулей",()=>Navigate(1),"Primary",40));
        else{
            var moduleRows=Stack();
            foreach(var m in available){
                if(moduleRows.Children.Count!=0)moduleRows.Children.Add(new Border{Height=1,Background=kit.Edge,Margin=new(12,0,12,0)});
                moduleRows.Children.Add(Tile(m));
            }
            body.Children.Add(Box(moduleRows,5,kit.Inset,12));
        }
        body.Children.Add(Gap(20));body.Children.Add(T("Панели рабочего стола",18,null,620));body.Children.Add(Gap(8));
        FrameworkElement Shortcut(int id,string icon,string label){
            var b=kit.Button(label,()=>Navigate(id),"Secondary",52,Row((30,kit.Icon(icon,18,kit.Accent)),(0,T(label,14,null,550)),(12,T("›",16,kit.Muted))));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;return b;
        }
        body.Children.Add(Row((0,Shortcut(8,"settings","Пункт управления")),(8,Gap(1)),(0,Shortcut(10,"widgets","Виджеты"))));
        body.Children.Add(Gap(8));body.Children.Add(Row((0,Shortcut(12,"clipboard","Glass Clipboard · история")),(8,Gap(1)),(0,Shortcut(13,"look","Glass Look · просмотр"))));
        body.Children.Add(Gap(8));body.Children.Add(Row((0,Shortcut(14,"layers","Glass Workspace · раскладки окон")),(8,Gap(1)),(0,Shortcut(15,"folder","Glass Drop · файловая полка"))));
        body.Children.Add(Gap(8));body.Children.Add(Row((0,Shortcut(16,"paint","Glass Studio · профили")),(8,Gap(1)),(0,Shortcut(17,"settings","Glass Actions · сценарии"))));
        body.Children.Add(Gap(8));body.Children.Add(Shortcut(18,"layers","Glass Workspace Pro · редактор раскладок v2"));
        body.Children.Add(Gap(18));
        body.Children.Add(Row((0,T("Оформление",18,null,620)),(-1,kit.Button(style.Material+"  ›",()=>Navigate(2),"Ghost",34))));
        body.Children.Add(Selectors());body.Children.Add(Gap(17));
        sum.FontFamily=kit.Font;sum.Foreground=kit.Secondary;sum.FontSize=13;sum.VerticalAlignment=VerticalAlignment.Center;
        body.Children.Add(Row((30,kit.Icon("performance",16,kit.Muted)),(0,T("Ресурсы модулей",14,kit.Secondary)),(-1,sum)));
        if(available.Any(m=>Offer(m)!=null)){body.Children.Add(Gap(10));body.Children.Add(kit.Button("Доступны локальные обновления  →",()=>Navigate(4)));}
        return body;
    }
    Border Tile(Module m){
        var status=T(m.State+"   ·   "+m.Version,12,m.Fault?kit.Warning:m.Running?kit.Success:kit.Secondary,550);
        var toggle=kit.GlassToggle(m.Name,m.Running,_=>Run(()=>Switch(m)));toggle.IsEnabled=m.CanControl;
        var action=kit.Button("Настройки "+m.Name,()=>Run(()=>Configure(m)),"Ghost",36,kit.Icon("settings",16,kit.Secondary));
        action.IsEnabled=m.CanControl;action.ToolTip=kit.Tip("Настройки "+m.Name);
        return new Border{Padding=new(10,8,7,8),Child=Row((52,Mark(m.Id,36)),(0,Stack(T(m.Name,16,null,625),Gap(2),status)),(40,action),(48,toggle))};
    }
}
