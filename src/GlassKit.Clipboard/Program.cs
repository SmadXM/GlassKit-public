global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using GlassKit.Core;
global using GlassKit.Design;
global using static GlassKit.Design.Kit;
using System.Security.Principal;
using System.Diagnostics;

namespace GlassKit.Clipboard;
internal static class Program{
    [STAThread] static int Main(string[] args){
        var app=new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        if(args is ["--review",var path]){app.ShutdownMode=ShutdownMode.OnExplicitShutdown;return Review.Run(path);}
        if(args.Length>0&&args is not ["--show"])return 2;
        using var id=WindowsIdentity.GetCurrent();
        using var current=Process.GetCurrentProcess();
        string key=$"Local\\GlassKit.Clipboard.{id.User?.Value}.{current.SessionId}";
        using var visible=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Show");
        using var own=new Mutex(true,key,out bool first);
        if(!first){visible.Set();return 0;}
        var window=new Inspector(null);
        var watch=ThreadPool.RegisterWaitForSingleObject(visible,(_,_)=>window.Dispatcher.BeginInvoke(()=>{if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Show();window.Activate();}),null,-1,false);
        try{return app.Run(window);}finally{watch.Unregister(null);own.ReleaseMutex();}
    }
}
