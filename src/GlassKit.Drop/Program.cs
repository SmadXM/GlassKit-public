global using System.IO;
global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
global using GlassKit.Core;
global using GlassKit.Design;
global using static GlassKit.Design.Kit;
using System.Diagnostics;
using System.Security.Principal;

namespace GlassKit.Drop;
internal static class Program
{
    [STAThread] static int Main(string[] args)
    {
        bool review=args is ["--review",_],compositionReview=args is ["--review-composition",_];
        if(!review&&!compositionReview&&args.Length!=0&&args is not ["--show"])return 2;
        var app=new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        if(review||compositionReview){
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            return compositionReview?CompositionReview.Run(args[1]):Review.Run(args[1]);
        }
        using var id=WindowsIdentity.GetCurrent();using var proc=Process.GetCurrentProcess();
        string key=$"Local\\GlassKit.Drop.{id.User!.Value}.{proc.SessionId}";
        using var visible=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Show");
        using var mutex=new Mutex(true,key,out bool first);
        if(!first){visible.Set();return 0;}
        var window=new ShelfWindow(new ShelfProfile(Path.Combine(SharedLook.Root,"Drop","shelf-v1.json")),null);
        var watch=ThreadPool.RegisterWaitForSingleObject(visible,(_,_)=>window.Dispatcher.BeginInvoke(()=>{
            window.RequestOpen();
        }),null,-1,false);
        app.MainWindow=window;app.ShutdownMode=ShutdownMode.OnMainWindowClose;
        try{window.Start();return app.Run();}finally{watch.Unregister(null);mutex.ReleaseMutex();}
    }
}