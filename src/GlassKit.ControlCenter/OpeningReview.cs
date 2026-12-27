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
        }catch(Exception e){File.WriteAllText(Path.Combine(directory,"opening-failure.txt"),e.ToString());Environment.ExitCode=1;}finally{window.opened=false;window.Close();app.Shutdown();}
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
        frame.Child=viewport;inWidgets=inNotifications=false;options=new CenterOptions{Order=["quiet","night","network"]};page="";
        var before=bodySwaps;firstFramePending=true;
        Refresh();RequestMediaRefresh();
        Check(bodySwaps==before&&queuedRefresh==null,"no premature tree mount from opening callback");
        stopwatch.Restart();Render();UpdateLayout();PaintFixture();
        firstFramePending=false;
        Check(bodySwaps==before+1,"one initial measured content mount");
        rows.Add($"Synthetic first center content measure/arrange/offscreen bitmap: {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
        var mounted=scroll.Content;var unchanged=Children<Button>((DependencyObject)mounted).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="Ночной свет");
        var providerBefore=homeSlots["network"].Content;
        connection=("Fixture network","Fixture ready","\uE839",true,"fixture");dirtyParts.Add("network");
        before=bodySwaps;pending=true;QueueRefresh();var op=queuedRefresh;pendingMedia=true;QueueRefresh();QueueRefresh();
        Check(ReferenceEquals(op,queuedRefresh),"adjacent provider requests share one queue entry");
        Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>{}));
        Check(bodySwaps==before&&ReferenceEquals(mounted,scroll.Content)&&Children<Button>((DependencyObject)mounted).Contains(unchanged),"coalesced late provider updates preserve mounted root and unaffected action");
        Check(!ReferenceEquals(providerBefore,homeSlots["network"].Content)&&Children<TextBlock>((DependencyObject)mounted).Any(t=>t.Text=="Fixture ready"),"late network snapshot updates its own retained slot");
        var requests=new ProviderRequests();int oldRead=requests.Begin(),newRead=requests.Begin();
        Check(!requests.IsCurrent(oldRead,epoch,epoch,true)&&requests.IsCurrent(newRead,epoch,epoch,true)&&!requests.IsCurrent(newRead,epoch,epoch+1,true)&&!requests.IsCurrent(newRead,epoch,epoch,false),"provider generations discard late results and closed sessions");
        var paired=DistinctDeviceIdentities(new[]{(Id:"a",Name:"Headphones"),(Id:"b",Name:"Headphones"),(Id:"a",Name:"Duplicate")},d=>d.Id);
        Check(paired.Length==2&&paired.All(d=>d.Name=="Headphones"),"different Bluetooth identities with equal names are retained");
        using(var started=new ManualResetEventSlim())using(var release=new ManualResetEventSlim())using(var latestDone=new ManualResetEventSlim()){
            var target=new object();var applied=new List<int>();
            var writer=new LatestValueWriter<object>((_,value)=>{if(value==1){started.Set();if(!release.Wait(2000))throw new TimeoutException();}applied.Add(value);},(_,_,error)=>{if(error==null&&applied.LastOrDefault()==3)latestDone.Set();});
            writer.Enqueue(target,1);Check(started.Wait(2000),"brightness fixture starts first write");
            var stale=writer.Enqueue(target,2);var recent=writer.Enqueue(target,3);release.Set();
            Check(latestDone.Wait(2000)&&!writer.IsLatest(target,stale)&&writer.IsLatest(target,recent),"latest queued brightness result wins");
            Check(writer.Close().Wait(2000)&&applied.SequenceEqual([1,3])&&writer.Enqueue(target,4)==0,"brightness queue serializes, coalesces, and rejects writes after close");
        }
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
