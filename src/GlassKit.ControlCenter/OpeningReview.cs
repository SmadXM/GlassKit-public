using System.Diagnostics;

namespace GlassKit.ControlCenter;

sealed partial class Center{
    static void ReviewOpeningOnly(string directory){
        Directory.CreateDirectory(directory);
        var entry=Stopwatch.StartNew();
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Center{Width=456,ShowActivated=false,ShowInTaskbar=false,Topmost=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.reviewMode=true;window.opened=true;
        window.kit=new(Theme.Dark,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);
        window.Background=window.kit.Raised;window.frame.Background=window.kit.Shell;window.frame.BorderBrush=window.kit.Rim;
        try{
            window.Show();
            File.WriteAllText(Path.Combine(directory,"opening-host.txt"),$"Synthetic host from review entry to nonactivating offscreen Show: {entry.Elapsed.TotalMilliseconds:F2}ms; not installed process cold start.");
            window.ReviewOpening(directory);
        }finally{window.opened=false;window.Close();app.Shutdown();}
    }
    // Synthetic, deterministic providers; no OS provider, account, device or clipboard access.
    void ReviewOpening(string directory){
        using var process=Process.GetCurrentProcess();
        long privateBefore=process.PrivateMemorySize64;
        var stopwatch=Stopwatch.StartNew();
        void PaintFixture(){
            var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(frame.ActualWidth),(int)Math.Ceiling(frame.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(frame);
        }
        var gate=new OpeningBatch();
        var rows=new List<string>();
        void Check(bool good,string name){if(!good)throw new InvalidOperationException(name);rows.Add("PASS "+name);}
        var all=OpeningProvider.Audio|OpeningProvider.Radio|OpeningProvider.Lights|OpeningProvider.Media|OpeningProvider.Network;
        gate.Begin(all);
        Check(gate.Waiting&&!gate.Complete(OpeningProvider.Radio)&&!gate.Complete(OpeningProvider.Audio),"initial snapshots do not mount separately");
        Check(!gate.Complete(OpeningProvider.Audio)&&!gate.Complete(OpeningProvider.Media),"duplicate samples cannot complete another provider");
        Check(!gate.Complete(OpeningProvider.Lights)&&gate.Complete(OpeningProvider.Network)&&!gate.Waiting&&!gate.Expire(),"all ready mounts once; deadline cannot repeat");
        gate.Begin(all);
        Check(gate.Expire()&&!gate.Waiting&&!gate.Complete(OpeningProvider.Lights),"deadline permits late data without second opening");
        gate.Begin(all);gate.Cancel();
        Check(!gate.Expire()&&!gate.Complete(all),"dismiss cancels pending presentation");
        gate.Begin(OpeningProvider.None);
        Check(gate.Expire()&&!gate.Expire(),"no providers presents once immediately");
        // Actual WPF tree and dispatcher paths. Only synthetic focus/night blocks;
        // no real media, network, audio, radio or notification state is requested.
        frame.Child=viewport;inWidgets=inNotifications=false;options=new CenterOptions{Order=["quiet","night"]};page="";
        var before=bodySwaps;firstFramePending=true;
        Refresh();RequestMediaRefresh();
        Check(bodySwaps==before&&queuedRefresh==null,"no premature tree mount from opening callback");
        stopwatch.Restart();Render();UpdateLayout();PaintFixture();
        firstFramePending=false;
        Check(bodySwaps==before+1,"one initial measured content mount");
        rows.Add($"Synthetic first center content measure/arrange/offscreen bitmap: {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        before=bodySwaps;pending=true;QueueRefresh();var op=queuedRefresh;pendingMedia=true;QueueRefresh();QueueRefresh();
        Check(ReferenceEquals(op,queuedRefresh),"adjacent provider requests share one queue entry");
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        Check(bodySwaps==before+1,"coalesced late provider update still renders once");
        before=bodySwaps;pending=true;QueueRefresh();epoch++;
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        Check(bodySwaps==before,"stale epoch cannot mount a new tree");
        CancelQueuedRefresh();
        stopwatch.Restart();Render();UpdateLayout();PaintFixture();
        rows.Add($"Synthetic warm center content measure/arrange/offscreen bitmap: {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        var previousKit=kit;kit=new(kit.Dark?Theme.Dark:Theme.Light,Effects.Glass,Material.Hybrid,true,style:GlassStyle.Liquid);
        inWidgets=true;PrepareWidgetReview();firstFramePending=true;
        stopwatch.Restart();DrawWidgets();UpdateLayout();PaintFixture();
        Check(!((FrameworkElement)scroll.Content).HasAnimatedProperties,"first widget body has no nested fade");
        rows.Add($"Synthetic widget content measure/arrange/offscreen bitmap: {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        firstFramePending=false;inWidgets=false;kit=previousKit;
        process.Refresh();rows.Add($"Fixture process private bytes before/after: {privateBefore}/{process.PrivateMemorySize64} (whole review process, not hidden installed host)");
        rows.Add("Timings measure WPF fixture measure/arrange and bitmap, not actual desktop first paint, provider latency or process startup.");
        File.WriteAllLines(Path.Combine(directory,"opening-batch.txt"),rows);
    }
}
