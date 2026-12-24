using GlassKit.Audio;
using System.Diagnostics;
using System.Runtime.InteropServices;

static class PlayerRoute
{
    static string Tone()
    {
        string path=Path.GetFullPath("artifacts/031/GlassKit-route.wav");
        const int steps=48000*18;
        using var file=File.Create(path);
        using var w=new BinaryWriter(file);
        w.Write("RIFF"u8); w.Write(steps*2+36); w.Write("WAVEfmt "u8);w.Write(16);w.Write(0x10001);
        w.Write(48000);w.Write(96000);w.Write(0x100002);w.Write("data"u8);w.Write(steps*2);
        for(int i=0;i<steps;i++)w.Write((short)(16*Math.Sin(i*Math.PI/48)));
        return path;
    }
    public static int Run(Snapshot initial,string mode)
    {
        string file=Tone();
        var output=initial.Outputs.FirstOrDefault(x=>x.Form==9 && x.Id!=initial.Default);
        if(output==null)throw new Exception("No secondary monitor endpoint");
        bool vlc=mode=="vlc";
        string exe=vlc ? Path.GetFullPath("artifacts/031/vlc/vlc-3.0.24/vlc.exe") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Windows Media Player","wmplayer.exe");
        if(Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Any())throw new Exception("Player in use");
        var info=new ProcessStartInfo(exe){UseShellExecute=false};
        foreach(var arg in vlc?new[]{"--ignore-config","--no-media-library","--no-one-instance","--intf=dummy","--no-video","--play-and-exit","--no-metadata-network-access",file}:new[]{"/play","/close",file})info.ArgumentList.Add(arg);
        using var p=Process.Start(info)!;
        bool Alive(int id)=>id==p.Id&&!p.HasExited;
        using var adapter=new AppRouting();
        var clock=Stopwatch.StartNew();
        float Peak(string device)=>Physical.Peak(device,p.Id);
        bool Measure(string phase)
        {
            float a=Peak(initial.Default),b=Peak(output.Id);
            Console.WriteLine($"{mode} {phase} t={clock.Elapsed.TotalSeconds:F2} default={a:F7} target={b:F7}");
            return b>0 && a==0;
        }
        while(!p.HasExited&&clock.ElapsedMilliseconds<22000&&Peak(initial.Default)==0)Thread.Sleep(120);
        if(p.HasExited||Peak(initial.Default)==0){Console.WriteLine("NOT TESTED player has no signal");if(!p.HasExited&&!vlc)p.CloseMainWindow();return 2;}
        var old=adapter.Read(p.Id);
        if(old!=""||adapter.Read(p.Id,0)!="")throw new Exception("Player already has a custom route");
        Measure("before");
        try{
            if(!adapter.Assign([p.Id],output.Id,Alive))throw new Exception("Policy failed");
            bool moved=false;
            foreach(int delay in new[]{250,500,1300,1600})
            {
                Thread.Sleep(delay);
                moved|=Measure("requested");
            }
            Console.WriteLine($"active migration={moved}");
        }finally{
            if(!adapter.Assign([p.Id],old,Alive)||adapter.Read(p.Id)!=old||adapter.Read(p.Id,0)!=old)
                throw new Exception("Policy restore failed");
            Thread.Sleep(2200);Measure("restored");
        }
        if(!p.WaitForExit(22000)&&!vlc)p.CloseMainWindow();
        return 0;
    }
}
