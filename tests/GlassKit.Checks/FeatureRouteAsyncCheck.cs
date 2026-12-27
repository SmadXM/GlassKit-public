using GlassKit.Core;
using GlassKit.Hub;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

// Actual WPF + controlled workers/leases only; no real executable, package discovery or user stores.
internal static class FeatureRouteAsyncCheck
{
    static void Check(bool success,string label){if(!success)throw new InvalidOperationException(label);}
    static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{
        if(root is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static Button LaunchButton(FrameworkElement page,FeatureModule module)=>Tree<Button>(page).Single(b=>AutomationProperties.GetName(b)==(module switch{FeatureModule.Studio=>"Открыть Glass Studio",FeatureModule.Actions=>"Открыть Glass Actions",FeatureModule.WorkspacePro=>"Открыть Glass Workspace Pro",_=>""}));
    static bool HasText(FrameworkElement page,string text)=>Tree<TextBlock>(page).Any(x=>x.Text==text);
    static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static void PumpUntil(Dispatcher dispatcher,Func<bool> condition,string label)
    {
        if(condition())return;
        var frame=new DispatcherFrame();var watch=Stopwatch.StartNew();var timer=new DispatcherTimer(DispatcherPriority.Background,dispatcher){Interval=TimeSpan.FromMilliseconds(10)};
        timer.Tick+=(_,_)=>{if(condition()||watch.ElapsedMilliseconds>5000){timer.Stop();frame.Continue=false;}};
        timer.Start();try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        Check(condition(),label);
    }
    static void Heartbeat(Dispatcher dispatcher,string label)
    {
        long start=Stopwatch.GetTimestamp();double elapsed=-1;
        dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(()=>elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds));
        PumpUntil(dispatcher,()=>elapsed>=0,label);
        Console.WriteLine($"PASS controlled responsive Dispatcher heartbeat {elapsed:F1} ms while slow worker is gated: {label}");
        // Bound the controlled fixture below the measured frozen synchronous Studio cost (~350 ms).
        Check(elapsed<200,"Controlled Dispatcher heartbeat exceeded 200 ms: "+elapsed.ToString("F1")+" ms. "+label);
    }
    static void Drain(Dispatcher dispatcher)
    {
        bool idle=false;dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>idle=true));
        PumpUntil(dispatcher,()=>idle,"Dispatcher did not drain delayed result.");
    }
    sealed class FakeLease(Dispatcher dispatcher):IFeatureLaunchLease
    {
        int commits,disposed,owner;
        internal int Commits=>Volatile.Read(ref commits);
        internal int Disposals=>Volatile.Read(ref disposed);
        internal bool OnOwner=>Volatile.Read(ref owner)==1;
        public bool Commit(CancellationToken token){Interlocked.Increment(ref commits);if(dispatcher.CheckAccess())Interlocked.Exchange(ref owner,1);return !token.IsCancellationRequested;}
        public void Dispose()=>Interlocked.Increment(ref disposed);
    }
    static void Hold(ManualResetEventSlim gate){if(!gate.Wait(TimeSpan.FromSeconds(4)))throw new InvalidOperationException("Controlled worker gate timed out.");}
    internal static void Run(Hub window,FeatureModule module)
    {
        var owner=window.Dispatcher;int prepared=0;
        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
            var page=window.FeaturePage(module,token=>{entered.Set();Hold(release);return !token.IsCancellationRequested;},_=>{Interlocked.Increment(ref prepared);return null;});
            window.Content=page;window.UpdateLayout();var button=LaunchButton(page,module);
            try{
                PumpUntil(owner,()=>entered.IsSet,"Availability worker never started.");
                Check(!button.IsEnabled&&HasText(page,"Проверяем комплект…")&&prepared==0,"Availability is not a launch authority.");
                Click(button);Heartbeat(owner,"Owner did not respond while availability worker held.");
                Check(!release.IsSet&&prepared==0,"Loading click launched or heartbeat depended on worker release.");
                release.Set();PumpUntil(owner,()=>button.IsEnabled,"Current availability did not reach owner.");
            }finally{release.Set();}
        }
        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
            var lease=new FakeLease(owner);int prepares=0;
            var page=window.FeaturePage(module,_=>true,token=>{Interlocked.Increment(ref prepares);entered.Set();Hold(release);return lease;});
            window.Content=page;window.UpdateLayout();var button=LaunchButton(page,module);
            PumpUntil(owner,()=>button.IsEnabled,"Ready page not enabled.");
            try{
                Click(button);PumpUntil(owner,()=>entered.IsSet,"Fresh validation worker not started.");
                Check(!button.IsEnabled&&HasText(page,"Проверяем актуальные файлы перед запуском…")&&lease.Commits==0,"Fresh verification did not disable button.");
                Click(button);Heartbeat(owner,"Owner did not respond while fresh validation worker held.");
                Check(prepares==1&&lease.Commits==0&&!release.IsSet,"Repeated loading click dispatched or stalled UI.");
                release.Set();PumpUntil(owner,()=>lease.Disposals==1&&button.IsEnabled,"Successful exact lease completion not published/disposed.");
                Check(lease.Commits==1&&lease.OnOwner&&prepares==1,"Exact launch commit not one-shot owning Dispatcher.");
                Click(button);Check(prepares==1,"Immediate repeat after committed request not debounced.");
            }finally{release.Set();}
        }
        int revoked=0;
        var revokedPage=window.FeaturePage(module,_=>true,_=>{Interlocked.Increment(ref revoked);return null;});
        window.Content=revokedPage;window.UpdateLayout();var revokedButton=LaunchButton(revokedPage,module);
        PumpUntil(owner,()=>revokedButton.IsEnabled,"Revoked fixture never ready.");Click(revokedButton);
        PumpUntil(owner,()=>HasText(revokedPage,"Комплект отсутствует, изменён или несовместим."),"Fresh revoked proof not refused.");
        Check(!revokedButton.IsEnabled&&revoked==1,"Previously available proof became launch authority.");

        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim())using(var returned=new ManualResetEventSlim()){
            int cancelled=0;
            var stale=window.FeaturePage(module,token=>{entered.Set();Hold(release);if(token.IsCancellationRequested)Interlocked.Exchange(ref cancelled,1);returned.Set();return true;},_=>throw new InvalidOperationException("Stale availability cannot prepare."));
            window.Content=stale;window.UpdateLayout();var staleButton=LaunchButton(stale,module);
            try{
                PumpUntil(owner,()=>entered.IsSet,"Stale availability worker absent.");
                var replacement=window.FeaturePage(module==FeatureModule.Studio?FeatureModule.Actions:FeatureModule.Studio,_=>false,_=>null);
                window.Content=replacement;window.UpdateLayout();release.Set();
                PumpUntil(owner,()=>returned.IsSet&&HasText(replacement,"Комплект отсутствует, изменён или несовместим."),"Replacement readiness not isolated.");Drain(owner);
                Check(cancelled==1&&!staleButton.IsEnabled,"Late stale availability enabled obsolete page.");
            }finally{release.Set();}
        }
        using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
            var late=new FakeLease(owner);int cancelled=0;
            var old=window.FeaturePage(module,_=>true,token=>{entered.Set();Hold(release);if(token.IsCancellationRequested)Interlocked.Exchange(ref cancelled,1);return late;});
            window.Content=old;window.UpdateLayout();var button=LaunchButton(old,module);
            PumpUntil(owner,()=>button.IsEnabled,"Late lease fixture never ready.");
            try{
                Click(button);PumpUntil(owner,()=>entered.IsSet,"Late fresh validation worker absent.");
                // Force Unloaded without calling FeaturePage factory; this models replacement or close of the owning surface.
                window.Content=new Border();window.UpdateLayout();Drain(owner);release.Set();
                PumpUntil(owner,()=>late.Disposals==1,"late lease disposed after page unload");
                Check(cancelled==1&&late.Commits==0&&!button.IsEnabled,"Stale prepared lease committed after page unload.");
            }finally{release.Set();}
        }
        Console.WriteLine("PASS "+module+" actual WPF async capability heartbeat, fresh verification, one owner commit, revoked proof, cross-page cancellation, late lease disposed; no real executable.");
    }
}
