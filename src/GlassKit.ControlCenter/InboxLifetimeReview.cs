using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Runtime.CompilerServices;

namespace GlassKit.ControlCenter;

sealed partial class Center{
    // Private WPF lifecycle fixture. No production singleton, real providers,
    // settings, notification data, audio devices, or system actions.
    static void ReviewInboxLifetimeOnly(string directory){
        Directory.CreateDirectory(directory);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Center{Width=426,ShowActivated=false,ShowInTaskbar=false,Topmost=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.reviewMode=true;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        var rows=new List<string>();
        int passed=0,failed=0,skipped=0;
        void Check(bool good,string name){
            rows.Add((good?"PASS ":"FAIL ")+name);if(good)passed++;else failed++;
        }
        void Skip(string name){rows.Add("SKIP "+name);skipped++;}
        void Need(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        void Pump(int ms){
            var nested=new DispatcherFrame();
            var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(_,_)=>{timer.Stop();nested.Continue=false;};
            timer.Start();Dispatcher.PushFrame(nested);window.UpdateLayout();
        }
        void Until(Func<bool> ready,int maxMs){var clock=Stopwatch.StartNew();while(!ready()&&clock.ElapsedMilliseconds<maxMs)Pump(10);}
        Notice[] Notices(int start,string title)=>Enumerable.Range(0,6).Select(i=>
            new Notice((uint)(start+i),DateTimeOffset.UnixEpoch.AddSeconds(i),"fixture-"+i,"GlassKit",title+" "+i,
                "Synthetic lifecycle fixture; no private data",null)).ToArray();
        FixtureFeed Start(bool mac,Theme theme,Notice[] notices){
            window.HidePanel(true);
            window.idle.Stop();window.fade.Stop();
            window.BeginAnimation(OpacityProperty,null);window.Opacity=1;
            window.frame.RenderTransform=Transform.Identity;
            window.kit=new(theme,Effects.Glass,Material.Hybrid,true,style:GlassStyle.Liquid);
            window.Background=window.kit.Raised;window.frame.Background=window.kit.Shell;window.frame.BorderBrush=window.kit.Rim;
            window.inNotifications=true;window.inWidgets=false;window.reviewMacMode=mac;window.prefs=new();
            window.reviewInboxFeed=changed=>new FixtureFeed(changed);
            window.frame.Child=null;window.opened=true;window.epoch++;window.PrepareOpening();window.OpenInbox();
            var feed=(FixtureFeed)window.source!;
            feed.Initial.TrySetResult(notices);
            Until(()=>window.IsVisible&&!window.inboxReading,1200);Pump(40);
            Need(window.IsVisible&&window.opened&&window.calendarUi!=null&&window.inboxBody!=null,"fixture did not open the calendar/inbox");
            return feed;
        }
        // Keep the weak reference strictly diagnostic: WPF itself may retain
        // detached nodes until queued layout/focus/animation work drains.
        // The deterministic contract is the Center's own session reference.
        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference Case(bool mac,Theme theme,bool animated){
            string tag=$"{(mac?"Mac":"Windows")}/{theme}/{(animated?"fade":"immediate")}";
            var first=Notices(100,"Old fixture notification");
            var feed=Start(mac,theme,first);
            if(window.collapsed){
                var expand=Children<Button>(window.frame).FirstOrDefault(b=>AutomationProperties.GetName(b)=="Развернуть календарь");
                expand?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(30);
                if(window.collapsed)Skip(tag+" expanded grid unavailable in current work area; collapsed lifetime still checked");
            }
            var ui=window.calendarUi!;
            var grid=ui.Days;var body=window.inboxBody!;
            var root=window.frame.Child!;
            Check(ReferenceEquals(ui.Panel.Parent,body)&&ReferenceEquals(VisualTreeHelper.GetParent(ui.Panel),body)
                &&window.inboxContent is {} content&&body.Children.Contains(content),tag+" real strong parent path into notification body");
            if(!window.collapsed)Check(grid!=null&&grid.Children.Count==42,tag+" expanded calendar has 42 day cells");
            feed.Subsequent=new(TaskCreationOptions.RunContinuationsAsynchronously);feed.Changed();
            Until(()=>feed.Calls>=2,800);
            var next=Notices(200,"Changed fixture notification");
            feed.Subsequent.TrySetResult(next);Until(()=>!window.inboxReading,800);Pump(35);
            Check(feed.Items.Select(n=>n.Id).SequenceEqual(next.Select(n=>n.Id))&&ReferenceEquals(root,window.frame.Child)&&
                ReferenceEquals(ui,window.calendarUi)&&ReferenceEquals(grid,window.calendarUi!.Days),
                tag+" same-session feed refresh preserves actual shelf and calendar");
            // A full redraw (e.g. group expand) may replace the outer body but
            // must move the same calendar subtree into the new body.
            window.DrawInbox();Pump(30);
            body=window.inboxBody!;root=window.frame.Child!;
            Check(ReferenceEquals(ui,window.calendarUi)&&ReferenceEquals(grid,window.calendarUi!.Days)&&
                ReferenceEquals(ui.Panel.Parent,body),tag+" same-session remount keeps calendar identity and correct parent");
            window.HidePanel(!animated);
            bool fading=animated&&window.kit.Motion;
            if(fading)Check(window.IsVisible&&window.fade.IsEnabled,tag+" close animation starts without re-opening");
            else if(animated)Skip(tag+" motion disabled by OS; immediate fallback checked");
            Until(()=>!window.IsVisible&&window.frame.Child==null,1000);Pump(35);
            Check(!window.opened&&!window.IsVisible&&window.frame.Child==null&&feed.Disposed&&
                window.source==null&&window.inboxBody==null&&window.inboxContent==null&&window.inboxHeaderSlot==null,
                tag+" closed host and providers released");
            Check(window.calendarUi==null,tag+" closed warm host releases calendar reference");
            if(window.calendarUi is {} retained)
                rows.Add("DIAG "+tag+" retained calendar still has old inbox parents: "+
                    (ReferenceEquals(retained.Panel.Parent,body)&&ReferenceEquals(VisualTreeHelper.GetParent(retained.Panel),body)));
            var reopened=Start(mac,theme,Notices(300,"New fixture notification"));
            Check(window.calendarUi is {} fresh&&!ReferenceEquals(fresh,ui)&&fresh.Epoch==window.epoch&&
                ReferenceEquals(fresh.Panel.Parent,window.inboxBody)&&reopened.Items.All(n=>n.Id>=300),
                tag+" reopening allocates fresh session and uses fresh feed");
            var weak=new WeakReference(window.inboxBody!);
            window.HidePanel(true);Pump(30);
            Check(window.calendarUi==null&&reopened.Disposed&&window.frame.Child==null,
                tag+" reopened session also releases calendar root on close");
            return weak;
        }
        try{
            WeakReference? last=null;
            foreach(var theme in new[]{Theme.Dark,Theme.Light})
                foreach(bool mac in new[]{false,true})
                    foreach(bool animated in new[]{false,true})
                        last=Case(mac,theme,animated);
            Pump(100);
            GC.Collect(2,GCCollectionMode.Forced,blocking:true);
            Pump(30);
            GC.Collect(2,GCCollectionMode.Forced,blocking:true);
            rows.Add("DIAG Last closed inbox body weak reference alive after private GC: "+(last?.IsAlive??false)+
                " (not a gate; WPF may retain other independent references)");
        }catch(Exception e){rows.Add("FAIL fixture exception: "+e);failed++;}
        finally{
            rows.Add($"SUMMARY PASS={passed}, FAIL={failed}, SKIP={skipped}");
            File.WriteAllLines(Path.Combine(directory,"inbox-lifetime.txt"),rows);
            Environment.ExitCode=failed==0?0:1;
            window.HidePanel(true);window.opened=false;window.Close();app.Shutdown();
        }
    }
}
