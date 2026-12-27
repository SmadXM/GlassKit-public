using System.IO;
using System.Windows;
using GlassKit.Core;
using GlassKit.Core.Studio;

namespace GlassKit.Studio;

internal static class Program
{
    [STAThread] static int Main(string[] args){
        // No service registration, auto-start, IPC, global hotkey or live Hub
        // route. User explicitly opens this executable; unknown args fail.
        if(args.Length!=0&&args is not ["--review-studio",_])return 2;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        if(args is ["--review-studio",var output]){
            // No real monitor enumeration, factory, or user profile path.
            try{return StudioReview.Run(output);}finally{app.Shutdown();}
        }
        try{
            var session=new StudioEditorSession(StudioProfileStore.ForLocalAppData());
            var view=new StudioEditorView(session,Theme.Light,DisplayHints.Read(),fixture:false,observe:()=>StudioReadOnlyLayoutReader.ForManagedLocalAppData().Capture());
            var window=new Window{Title="GlassKit Studio",Width=1140,Height=760,MinWidth=960,MinHeight=680,
                Content=view.Root,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
            window.Closing+=(_,e)=>{
                if(session.Dirty&&MessageBox.Show(window,"Черновик не сохранён. Закрыть без записи?","GlassKit Studio",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)e.Cancel=true;
            };
            window.Closed+=(_,_)=>app.Shutdown();
            return app.Run(window);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){
            MessageBox.Show("Локальное хранилище Studio недоступно. Никакие настройки оболочки не изменены.","GlassKit Studio",
                MessageBoxButton.OK,MessageBoxImage.Error);app.Shutdown();return 1;
        }
    }
}
