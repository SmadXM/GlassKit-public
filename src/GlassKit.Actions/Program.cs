using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Windows;

namespace GlassKit.Actions;

internal static class Program{
    [STAThread] static int Main(string[] args){
        // No default startup, registration, command string or arbitrary path.
        if(args is not ["--show"])return 2;
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var kit=new Kit(Theme.System,Effects.Balanced,Material.Hybrid,false,style:GlassStyle.Liquid);
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassKit");
        RecipeStore store;
        try{store=new RecipeStore(root);}
        catch(Exception e) when(e is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException){
            MessageBox.Show("Локальная библиотека сценариев недоступна.","Glass Actions",MessageBoxButton.OK,MessageBoxImage.Warning);return 3;
        }
        var session=new ActionsSession(store,ActionRecipeRoutes.Bundled(),()=>Environment.TickCount64);
        using var pane=new ActionsPane(kit,session,false);
        var win=new Window{Title="Glass Actions",Width=1000,Height=760,MinWidth=840,MinHeight=590,Content=pane,
            Background=kit.Raised,FontFamily=kit.Font,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
        win.Loaded+=(_,_)=>pane.Initialize();
        win.Deactivated+=(_,_)=>pane.CancelPending();
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape){e.Handled=true;pane.CancelPending();}};
        win.Closing+=(_,e)=>{if(pane.Busy){e.Cancel=true;pane.RequestClose(()=>win.Close());}else pane.Dispose();};
        app.MainWindow=win;
        return app.Run(win);
    }
}
