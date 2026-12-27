using System.IO;
using System.Windows;
using GlassKit.Core;
using GlassKit.Core.WorkspacePro;
using GlassKit.Design;

namespace GlassKit.WorkspacePro;

internal static class Program
{
    [STAThread] static int Main(string[] args){
        if(args is not ["--show"])return 2; // explicit standalone only, no current suite registration
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        try{
            var session=new EditorSession(WorkspaceProStore.ForLocalAppData(),new ReadOnlyWindowsCapture());
            using var view=new EditorView(session,Theme.System,false);
            var window=new Window{Title="Glass Workspace Pro",Width=1140,Height=760,MinWidth=960,MinHeight=680,
                Content=view.Root,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
            window.Closing+=(_,e)=>{if(view.Busy){e.Cancel=true;return;}if(session.Edit!=null&&MessageBox.Show(window,"Закрыть без сохранения черновика?","Workspace Pro",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)e.Cancel=true;else session.Cancel();};
            app.MainWindow=window;return app.Run(window);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){
            MessageBox.Show("Локальная библиотека Workspace Pro недоступна.","Workspace Pro",MessageBoxButton.OK,MessageBoxImage.Warning);return 3;
        }
    }
}
