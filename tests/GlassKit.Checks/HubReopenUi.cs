using GlassKit.Core;
using GlassKit.Hub;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

internal static class HubReopenUi
{
    static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    internal static void Run(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Hub(new(Theme.Dark,Effects.Glass),_=>throw new InvalidOperationException("Unexpected settings write")){ShowInTaskbar=false,ShowActivated=false};
        var realHwnd=new WindowInteropHelper(window).EnsureHandle();
        var dispatcher=window.Dispatcher; var frame=new DispatcherFrame();
        string name="GlassKit.Test.Hub.UI."+Guid.NewGuid().ToString("N"); using var stop=new CancellationTokenSource();
        var listener=HubReopen.Listen(name,window.RequestRoute,stop.Token);
        Exception? error=null;
        async Task Drive(){
            try{
                foreach(var (arg,title) in new[]{("--clipboard","Glass Clipboard"),("--drop","Glass Drop"),("","Glass Drop"),("--dock","Glass Dock")}){
                    if(!await HubReopen.Forward(name,HubReopen.Parse([arg]),false,1500))throw new Exception("No page ACK: "+arg);
                    await dispatcher.InvokeAsync(()=>{
                        var content=(FrameworkElement)window.Content;content.Measure(new Size(1080,720));content.Arrange(new Rect(0,0,1080,720));content.UpdateLayout();
                        if(window.IsVisible||realHwnd==0||!Tree<TextBlock>(content).Any(x=>x.Text==title&&Math.Abs(x.FontSize-30)<.01))
                            throw new Exception("No matching page title on the hidden Hub HWND: "+title);
                        Console.WriteLine("PASS hidden WPF Hub actual page: "+title);
                    });
                }
            }catch(Exception ex){error=ex;}finally{await dispatcher.InvokeAsync(()=>frame.Continue=false);}
        }
        _=Task.Run(Drive); Dispatcher.PushFrame(frame); stop.Cancel(); listener.GetAwaiter().GetResult();
        window.Close(); app.Shutdown();
        if(error!=null)throw new InvalidOperationException("Hidden Hub fixture",error);
    }
}
