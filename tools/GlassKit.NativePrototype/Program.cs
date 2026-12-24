using GlassKit.Preview;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Win32;

namespace GlassKit.NativePrototype;

internal static class Program
{
    static string[] args=[];
    static Application app=null!;
    static Window? panel;
    static StreamWriter? log;
    static readonly AudioView audio=new();
    static bool benchmark;
    static Kit Style()=>new(args.Contains("--light")?Theme.Light:args.Contains("--dark")?Theme.Dark:Theme.System,
        args.Contains("--solid")?Effects.Eco:Effects.Glass,Material.Hybrid);

    [STAThread]
    static void Main(string[] command)
    {
        args=command;
        benchmark=args.Contains("--bench");
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        audio.English=args.Contains("--en");
        audio.Expanded=args.Contains("--expanded");
        if(benchmark)
        {
            log=new StreamWriter("docs/design/021/performance/"+args[1]+".csv"){AutoFlush=true};
            log.WriteLine("phase,startUTC,endUTC,durationMs,workingMiB,privateMiB,managedMiB,cpuPercent,threads,handles,p50ms,p95ms");
            using var p=Process.GetCurrentProcess();
            var cpu=p.TotalProcessorTime;
            var start=DateTime.UtcNow;
            Thread.Sleep(2500);
            Record("beforeWpf",start,cpu,[]);
        }
        if(args.Contains("--software"))RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        app=new Application { ShutdownMode=benchmark?ShutdownMode.OnExplicitShutdown:ShutdownMode.OnLastWindowClose };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative) });
        if(benchmark)
        {
            app.Startup+=async (_,_)=>{
                try { await Benchmark(args[1]=="reuse");app.Shutdown(); }
                catch(Exception e){File.WriteAllText("artifacts/021/error.txt",e.ToString());app.Shutdown(1);}
                finally{log!.Dispose();}
            };
        }
        else
        {
            SystemEvents.UserPreferenceChanged+=Preferences;
            app.Exit+=(_,_)=>SystemEvents.UserPreferenceChanged-=Preferences;
            Show();
        }
        app.Run();
    }

    static void Preferences(object sender,UserPreferenceChangedEventArgs e)=>app.Dispatcher.BeginInvoke(()=>{if(panel!=null)Paint(panel);});
    static void Paint(Window w)
    {
        var kit=Style();
        GlassKit.Preview.Frame.Attach(w,kit);
        bool accent=args.Contains("--accent") && kit.NativeBackdrop && AccentExperiment.Apply(w,kit.Dark);
        if(args.Contains("--accent") && !accent)GlassKit.Preview.Frame.Attach(w,kit);
        w.Content=args.Contains("--blank")?new Border{Width=332,Height=181}:audio.Create(kit);
        w.Title="GlassKit Native · "+(kit.Dark?"Dark":"Light")+" · "+(accent?"Accent":kit.NativeBackdrop?"DWM":"Solid");
    }

    static void Show()
    {
        if(panel==null)
        {
            var w=new Window { ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                Topmost=args.Contains("--review"),ShowActivated=!benchmark,SizeToContent=SizeToContent.WidthAndHeight,Background=Brushes.Transparent,
                WindowStartupLocation=WindowStartupLocation.Manual };
            panel=w;
            var work=SystemParameters.WorkArea;
            w.Left=benchmark?work.Right-354:work.Left+(work.Width-332)/2;
            w.Top=benchmark?work.Bottom-280:work.Top+(work.Height-256)/2;
            w.SourceInitialized+=(_,_)=>Paint(w);
            if(args.Contains("--detach"))w.Closing+=(_,_)=>GlassKit.Preview.Frame.Detach(w);
            w.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)w.DragMove();};
            w.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();else if(e.Key==Key.F2)audio.Expand?.Invoke();};
            w.Closed+=(_,_)=>{w.Content=null;panel=null;audio.Expand=null;audio.Slider=null!;};
        }
        panel.Show();
    }

    static void Record(string phase,DateTime start,TimeSpan initial,List<double> times)
    {
        using var p=Process.GetCurrentProcess();
        var end=DateTime.UtcNow;
        double ms=(end-start).TotalMilliseconds;
        double cpu=(p.TotalProcessorTime-initial).TotalMilliseconds*100/ms/Environment.ProcessorCount;
        times.Sort();
        string P(double q)=>times.Count==0?"":times[(int)Math.Ceiling(q*times.Count)-1].ToString("F2");
        log!.WriteLine($"{phase},{start:O},{end:O},{ms:F1},{p.WorkingSet64/1048576d:F2},{p.PrivateMemorySize64/1048576d:F2},{GC.GetTotalMemory(false)/1048576d:F2},{cpu:F4},{p.Threads.Count},{p.HandleCount},{P(.5)},{P(.95)}");
    }

    static async Task Benchmark(bool reuse)
    {
        var times=new List<double>();
        async Task Phase(string name,Func<Task> run)
        {
            using var p=Process.GetCurrentProcess();
            var initial=p.TotalProcessorTime;
            var start=DateTime.UtcNow;
            times.Clear();
            await run();
            Record(name,start,initial,times);
        }
        async Task Open()
        {
            var sw=Stopwatch.StartNew();
            Show();
            var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void Once(object? sender,EventArgs e){CompositionTarget.Rendering-=Once;done.TrySetResult();}
            CompositionTarget.Rendering+=Once;
            panel!.InvalidateVisual();
            await done.Task.WaitAsync(TimeSpan.FromSeconds(4));
            times.Add(sw.Elapsed.TotalMilliseconds);
        }
        async Task Cycle(int count)
        {
            for(int i=0;i<count;i++)
            {
                await Open();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(reuse)panel!.Hide();else panel!.Close();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
        }
        if(args.Contains("--control"))
        {
            await Phase("warmup",()=>Cycle(10));
            await Phase("test",()=>Cycle(120));
            await Phase("idle",()=>Task.Delay(3000));
            return;
        }
        await Phase("lazy",()=>Task.Delay(3000));
        await Phase("first",Open);
        await Phase("visible",()=>Task.Delay(5000));
        panel!.Hide();
        await Phase("hidden",()=>Task.Delay(4000));
        panel.Close();
        await Phase("released",()=>Task.Delay(4000));
        await Phase("recreate",Open);
        panel!.Close();
        await Phase("cycles100",()=>Cycle(100));
        await Phase("cycles1000",()=>Cycle(1000));
        await Phase("idle",()=>Task.Delay(60000));
        panel?.Close();
    }
}
