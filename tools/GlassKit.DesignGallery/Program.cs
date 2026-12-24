using System.Windows.Interop;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GlassKit.DesignGallery;

partial class Studio
{
    Window? shell;
    Window window => shell ??= new() { Title="GlassKit   /   Design Gallery", Width=1270, Height=810,
        MinWidth=870,MinHeight=600,WindowStartupLocation=WindowStartupLocation.CenterScreen,Background=Ink("131A23") };
    string[] args = [];
    static readonly string Root = Path.GetFullPath("docs/design");
    [STAThread]
    static void Main(string[] args)
    {
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative) });
        var studio = new Studio { args=args };
        studio.Start();
        app.Run(studio.window);
    }

    void Start()
    {
        English=args.Contains("--en");
        if(args.Contains("--dock")){DesktopDock();return;}
        bool export = args.Contains("--export"), bench = args.Contains("--bench") || args.Contains("--sample");
        if (bench) Profile = Enum.Parse<Effects>(args[1]);
        Refresh = Render;
        if (!export && !bench)
        {
            SystemEvents.UserPreferenceChanged += PreferenceChanged;
            window.Deactivated+=(_,_)=>stop?.Invoke();
            window.Closed += (_,_)=> { stop?.Invoke(); SystemEvents.UserPreferenceChanged -= PreferenceChanged; };
            Render();
        }
        else
        {
            window.Width=1120;window.Height=800;
            window.Loaded += async (_,_) =>
            {
                try
                {
                    if (export) await Export();
                    else if (args.Contains("--sample")) await Sample();
                    else await Bench();
                    window.Close();
                }
                catch(Exception e)
                {
                    File.WriteAllText(Path.Combine(Root,"error.log"),e.ToString());
                    Application.Current.Shutdown(1);
                }
            };
        }
    }

    void PreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => window.Dispatcher.BeginInvoke(Refresh);

    void Render()
    {
        window.Title=T("GlassKit   /   Галерея","GlassKit   /   Design Gallery");
        var stage = Scene();
        var k = K;
        var rail = Stack(Row((32,k.Icon("logo",22,k.Accent)),(0,k.Label("GlassKit",18,k.Text,600))),Gap(12));
        string[] icons = ["audio","dock","island","drop","modules","settings","paint"];
        for (int i=0;i<Pages.Length;i++)
        {
            int p=i;
            var button=k.GlassNavigation(Pages[i],icons[i],Page==i,()=>{Page=p;State=0;Render();});
            button.Height=32;
            rail.Children.Add(button);
        }
        void Pick(string[] options,int index,Action<int> change)
        {
            rail.Children.Add(Gap(6));
            rail.Children.Add(k.GlassDropdown(options,index,v=>{change(v);Render();},null,32));
        }
        Pick(["Русский","English"],English?1:0,v=>English=v==1);
        if(Page is 1 or 2)rail.Children.Add(k.Button(T("Показать переход","Play motion"),Play,"Primary",32));
        Pick(States[Page],State,v=>State=v);
        Pick(Themes,(int)Theme,v=>Theme=(Theme)v);
        Pick(Materials,(int)Finish,v=>Finish=(Material)v);
        Pick(Profiles,(int)Profile,v=>Profile=(Effects)v);
        Pick(L("Светлый фон|Тёмный фон|Цветной фон|Фото|Однотонный","Light background|Dark background|Color|Photo|Solid"),Wall,v=>Wall=v);
        rail.Children.Add(Stack(Gap(8),Row((0,k.Label(T("Анимации","Motion"),13)),(48,k.GlassToggle(T("Анимации","Motion"),Animate,v=>{Animate=v;Render();}))),
            Row((0,k.Label(T("Контраст","Contrast"),13)),(48,k.GlassToggle(T("Контраст","Contrast"),SimulateContrast,v=>{SimulateContrast=v;Render();}))),
            Gap(6),k.Button(T("Звук  ·  DWM","Audio  ·  DWM"),()=>NativeAudio(),height:32)));
        if (Page==4)
        {
            rail.Children.Add(Row((0,k.Label(T("Ширина 800","Width 800"),13)),(48,k.GlassToggle(T("Размер","Size"),Small,v=>{Small=v;Render();}))));
            if (Accent==AccentMode.Custom)
            {
                var hex = new TextBox { Text=Custom,MaxLength=6,Foreground=k.Text,CaretBrush=k.Text,Background=k.Inset,
                    BorderBrush=k.Edge,Padding=new Thickness(8,4,8,4),ToolTip=k.Tip("RRGGBB · Enter") };
                hex.KeyDown += (_,e)=>{if(e.Key!=Key.Enter)return;
                    if(hex.Text.Length==6 && hex.Text.All(Uri.IsHexDigit)){Custom=hex.Text;Render();}else hex.BorderBrush=k.Error;};
                rail.Children.Add(hex);
            }
        }
        var side = new Border { Background=k.Raised,Padding=new Thickness(16),Child=new ScrollViewer { Content=rail,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Hidden }};
        window.Content=Row((202,side),(0,stage));
        if (k.Motion && Page is 0 or 2 or 3) stage.Loaded += (_,_) =>
        {
            var host = (Viewbox)stage.Children[stage.Children.Count-1];
            var move = new TranslateTransform(0,6);
            var scale = new ScaleTransform(.98,.98);
            host.RenderTransformOrigin = new Point(.5,.5);
            host.RenderTransform = new TransformGroup { Children = {scale,move} };
            host.BeginAnimation(UIElement.OpacityProperty,Curve(0,1,160));
            k.Tween(move,TranslateTransform.YProperty,0,160);
            k.Tween(scale,ScaleTransform.ScaleXProperty,1,160);
            k.Tween(scale,ScaleTransform.ScaleYProperty,1,160);
        };
    }

    Window NativeAudio(bool modal=true)
    {
        var popup=new Window {Owner=window,ShowInTaskbar=false,WindowStyle=WindowStyle.None,
            SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.Transparent};
        var demo=new GlassKit.Preview.AudioView {English=English,Expanded=Page==0 && State==1};
        popup.SourceInitialized+=(_,_)=>{
            var kit=Style();
            GlassKit.Preview.Frame.Attach(popup,kit);
            popup.Content=demo.Create(kit);
        };
        popup.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)popup.Close();};
        if(modal)
        {
            void Dismiss(object? sender,EventArgs e)=>popup.Close();
            popup.Deactivated+=Dismiss;
            popup.Closing+=(_,_)=>popup.Deactivated-=Dismiss;
        }
        popup.Show();
        return popup;
    }

    void DesktopDock()
    {
        Page=1;
        K=Style();
        var w=window;
        w.Title="GlassKit Dock · 02.1";
        w.WindowStyle=WindowStyle.None;
        w.WindowStartupLocation=WindowStartupLocation.Manual;
        w.ResizeMode=ResizeMode.NoResize;
        w.SizeToContent=SizeToContent.WidthAndHeight;
        w.MinWidth=w.MinHeight=0;
        w.ShowInTaskbar=false;
        w.SourceInitialized+=(_,_)=>{GlassKit.Preview.Frame.Attach(w,K);w.Content=Dock();};
        w.SizeChanged+=(_,_)=>{
            var r=SystemParameters.WorkArea;
            w.Left=r.Left+(r.Width-w.ActualWidth)/2;
            w.Top=r.Bottom-w.ActualHeight-12;
        };
        w.Deactivated+=(_,_)=>stop?.Invoke();
        w.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();if(e.Key==Key.Space)Play();};
    }
}
