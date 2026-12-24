using GlassKit.Design;
using System.IO;
using System.Windows;

namespace GlassKit.Look;
internal static class Program
{
    [STAThread] static int Main(string[] args)
    {
        bool review=args is ["--review",_]; int? x=null,y=null;
        if(!review && !(args is ["--preview",_] || args is ["--preview",_,"--anchor",_,_])) return 2;
        if(args.Length==5){
            if(!int.TryParse(args[3],out int xx)||!int.TryParse(args[4],out int yy)) return 2;
            x=xx;y=yy;
        }
        var app=new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        if(review){
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            app.Startup+=async (_,_)=>{
                int code=1;try{code=await Review.Run(args[1]);}catch(Exception e){Console.Error.WriteLine(e.GetType().Name);}
                app.Shutdown(code);
            };
            return app.Run();
        }
        return app.Run(new LookWindow(args[1],x,y));
    }
}