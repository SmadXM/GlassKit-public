using GlassKit.Design;
using System.IO;
using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace GlassKit.Workspace;
internal static class Program
{
    [StructLayout(LayoutKind.Sequential)] struct Margins{public int Left,Right,Top,Bottom;}
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int key,in int value,int size);
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(nint hwnd,in Margins margins);
    internal static Application App()
    {
        var a=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        a.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        return a;
    }
    [STAThread] static int Main(string[] args)
    {
        if(args is ["--review",var directory])return Review.Run(directory);
        if(args is ["--overview-review",var overviewDirectory])return OverviewFixture.Run(overviewDirectory);
        if(args is ["--overview-visual-review",var overviewVisualDirectory])return OverviewVisualReview.Run(overviewVisualDirectory);
        if(OverviewPolicy.IsOverview(args))return OverviewWindow.Run();
        if(args is not ["--show"])return 2;
        using var one=new SingleInstance();if(!one.First)return 0;
        var a=App();var look=SharedLook.Load();using var windows=new Windows();
        var store=new Store(Path.Combine(SharedLook.Root,"workspaces-v1.json"));
        var kit=new Kit(look.Theme,look.Effects,Material.Hybrid,look.Motion,style:look.Material);
        var pane=new WorkspacePane(kit,windows,store);
        var win=new Window{Title="Glass Workspace",Width=960,Height=650,MinWidth=650,MinHeight=420,Content=pane,
            Background=kit.Raised,FontFamily=kit.Font,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
        // Preserve the system caption, hit testing, resize and placement. DWM only supplies the shell.
        win.SourceInitialized+=(_,_)=>{
            nint hwnd=new WindowInteropHelper(win).Handle;
            int dark=kit.Dark?1:0,backdrop=kit.BackdropType(GlassWindowRole.Main);
            DwmSetWindowAttribute(hwnd,20,dark,4);
            var margins=new Margins{Left=-1};
            if(!kit.Solid&&DwmSetWindowAttribute(hwnd,38,backdrop,4)>=0&&DwmExtendFrameIntoClientArea(hwnd,margins)>=0){
                HwndSource.FromHwnd(hwnd)!.CompositionTarget.BackgroundColor=Colors.Transparent;
                win.Background=Brushes.Transparent;pane.Background=kit.Shell;
            }
        };
        win.Loaded+=(_,_)=>pane.Refresh();win.Activated+=(_,_)=>{if(win.IsLoaded)pane.Refresh();};
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;win.Close();}};
        var signal=one.Listen(()=>{
            if(!win.Dispatcher.HasShutdownStarted)win.Dispatcher.BeginInvoke(()=>{
                if(!win.IsLoaded)return;if(win.WindowState==WindowState.Minimized)win.WindowState=WindowState.Normal;win.Activate();
            });
        });
        win.Closed+=(_,_)=>a.Shutdown();try{return a.Run(win);}finally{signal.Unregister(null);}
    }
}