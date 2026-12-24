using System.Diagnostics;
using System.Globalization;

namespace GlassKit.DesignGallery;

partial class Studio
{
    static Task Frame()
    {
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Once(object? sender,EventArgs e)
        {
            CompositionTarget.Rendering-=Once;
            done.TrySetResult();
        }
        CompositionTarget.Rendering+=Once;
        return done.Task.WaitAsync(TimeSpan.FromSeconds(4));
    }

    async Task Bench()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string folder=Path.Combine(Root,"021","performance");
        using var proc=Process.GetCurrentProcess();
        using var csv=new StreamWriter(Path.Combine(folder,Profile+".csv")) { AutoFlush=true };
        csv.WriteLine("phase,startUTC,endUTC,seconds,workingMiB,privateMiB,cpuPercent,handles,threads,openMsMedian,openMsP95");
        var times=new List<double>();
        async Task Measure(string name,Func<Task> run)
        {
            times.Clear();
            var start=DateTime.UtcNow;
            proc.Refresh();
            var cpu=proc.TotalProcessorTime;
            var timer=Stopwatch.StartNew();
            await run();
            proc.Refresh();
            var seconds=timer.Elapsed.TotalSeconds;
            var load=(proc.TotalProcessorTime-cpu).TotalSeconds*100/seconds/Environment.ProcessorCount;
            times.Sort();
            string Quantile(double q)=>times.Count==0 ? "" : times[(int)Math.Ceiling(times.Count*q)-1].ToString("F2");
            csv.WriteLine($"{name},{start:O},{DateTime.UtcNow:O},{seconds:F3},{proc.WorkingSet64/1048576d:F2},{proc.PrivateMemorySize64/1048576d:F2},{load:F4},{proc.HandleCount},{proc.Threads.Count},{Quantile(.5)},{Quantile(.95)}");
        }
        // Keep the gallery shell out of the first series.
        window.Width=400;window.Height=360;
        K=Style();
        var panel=Audio();
        window.Content=panel;
        await Task.Delay(1500);
        window.Hide();
        await Measure("hidden",()=>Task.Delay(5000));
        window.Show();
        await Task.Delay(600);
        await Measure("panel",()=>Task.Delay(5000));
        await Measure("slider",async ()=>{
            for(int i=0;i<240;i++){VolumeSlider!.Value=50+49*Math.Sin(i*.08);await Task.Delay(16);}
        });
        async Task Cycle(int count)
        {
            for(int i=0;i<count;i++)
            {
                window.Hide();
                await Task.Delay(18);
                var sw=Stopwatch.StartNew();
                window.Show();
                window.InvalidateVisual();
                await Frame();
                times.Add(sw.Elapsed.TotalMilliseconds);
                await Task.Delay(24);
            }
        }
        await Measure("open",()=>Cycle(10));
        await Measure("repeat",()=>Cycle(100));
        window.Content=Dock();
        await Measure("dock",async ()=>{
            for(int i=0;i<20;i++)
            {
                double zoom=i%2==0?1.16:1;
                K.Tween(DockScale!,ScaleTransform.ScaleXProperty,zoom,190);
                K.Tween(DockScale!,ScaleTransform.ScaleYProperty,zoom,190);
                await Task.Delay(225);
            }
        });
        await Measure("themeReplay",async ()=>{
            for(int i=0;i<10;i++)
            {
                Theme=(Theme)(i%2+1);K=Style();window.Content=Audio();await Task.Delay(300);
            }
        });
        window.Width=1120;window.Height=800;
        Render();
        await Task.Delay(1200);
        await Measure("gallery",()=>Task.Delay(5000));
        var native=NativeAudio(false);
        await Measure("nativeOverlay",()=>Task.Delay(4500));
        native.Close();
        await Measure("idle",()=>Task.Delay(30000));
    }
}
