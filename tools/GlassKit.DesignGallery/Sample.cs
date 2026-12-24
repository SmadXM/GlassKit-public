using System.Diagnostics;
using System.Globalization;

namespace GlassKit.DesignGallery;

partial class Studio
{
    // Exercise the actual gallery backdrop and moving content together.
    async Task Sample()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        using var output=new StreamWriter(Path.Combine(Root,"021","performance",Profile+"-scene.csv"));
        output.WriteLine("phase,startUTC,endUTC,cpuPercent,workingMiB,privateMiB");
        using var process=Process.GetCurrentProcess();
        async Task Run(string phase,Action<int>? step)
        {
            Render();
            await Task.Delay(900);
            process.Refresh();
            var cpu=process.TotalProcessorTime;
            var start=DateTime.UtcNow;
            var timer=Stopwatch.StartNew();
            int i=0;
            while(timer.ElapsedMilliseconds<5600)
            {
                step?.Invoke(i++);
                await Task.Delay(step==null ? 5600 : Page==1 ? 230 : 16);
            }
            process.Refresh();
            var load=(process.TotalProcessorTime-cpu).TotalSeconds*100/timer.Elapsed.TotalSeconds/Environment.ProcessorCount;
            output.WriteLine($"{phase},{start:O},{DateTime.UtcNow:O},{load:F4},{process.WorkingSet64/1048576d:F2},{process.PrivateMemorySize64/1048576d:F2}");
        }
        await Run("idle",null);
        await Run("slider",i=>VolumeSlider!.Value=50+49*Math.Sin(i*.08));
        Page=1;
        await Run("dock",i=>{
            double zoom=i%2==0?1.16:1;
            K.Tween(DockScale!,ScaleTransform.ScaleXProperty,zoom,190);
            K.Tween(DockScale!,ScaleTransform.ScaleYProperty,zoom,190);
        });
    }
}
