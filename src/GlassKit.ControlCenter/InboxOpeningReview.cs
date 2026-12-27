using System.Diagnostics;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using Task=System.Threading.Tasks.Task;

namespace GlassKit.ControlCenter;

sealed partial class Center{
    sealed class FixtureFeed(Action changed):INotificationFeed{
        internal readonly TaskCompletionSource<Notice[]> Initial=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<Notice[]>? Subsequent;
        internal void Changed()=>changed();
        internal int Calls;
        internal bool Disposed;
        public bool Live=>true;
        public string Message{get;private set;}="";
        public bool CanRequest{get;private set;}
        internal void Deny(){Message="Разрешите чтение уведомлений Windows";CanRequest=true;Initial.TrySetResult([]);}
        public Notice[] Items{get;private set;}=[];
        public async Task Read(bool request){var read=++Calls==1?Initial:Subsequent??Initial;var next=await read.Task;if(!Disposed)Items=next;}
        public Task<bool> Remove(Notice[] selected)=>Task.FromResult(false);
        public void Dispose()=>Disposed=true;
    }
    static void ReviewInboxOpenOnly(string directory){
        Directory.CreateDirectory(directory);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Center{Width=426,ShowActivated=false,ShowInTaskbar=false,Topmost=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.reviewMode=true;
        // Match the WPF entry point: production toggles are dispatched after
        // Application.Run/Startup, with dispatcher synchronization active.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        var rows=new List<string>();
        app.DispatcherUnhandledException+=(_,e)=>{File.AppendAllText(Path.Combine(directory,"inbox-dispatcher-error.txt"),e.Exception.ToString());Environment.ExitCode=1;};
        void Require(bool good,string name){rows.Add((good?"PASS ":"FAIL ")+name);if(!good)throw new InvalidOperationException(name);}
        void Pump(int ms){var nested=new DispatcherFrame();var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(_,_)=>{timer.Stop();nested.Continue=false;};timer.Start();Dispatcher.PushFrame(nested);window.UpdateLayout();}
        void Until(Func<bool> ready,int maxMs){var clock=Stopwatch.StartNew();while(!ready()&&clock.ElapsedMilliseconds<maxMs)Pump(12);}
        Notice demo=new(102,DateTimeOffset.UnixEpoch,"fixture","GlassKit","Synthetic first snapshot","No private notification data",null);
        FixtureFeed Start(bool mac=false,bool motion=true){
            window.HidePanel(true);window.kit=new(Theme.Dark,Effects.Glass,Material.Hybrid,motion,style:GlassStyle.Liquid);
            window.Background=window.kit.Raised;window.frame.Background=window.kit.Shell;window.frame.BorderBrush=window.kit.Rim;
            window.inNotifications=true;window.inWidgets=false;window.reviewMacMode=mac;window.prefs=new();
            window.reviewInboxFeed=changed=>new FixtureFeed(changed);
            window.frame.Child=null;window.opened=true;window.epoch++;window.PrepareOpening();window.OpenInbox();
            return (FixtureFeed)window.source!;
        }
        try{
            var clock=Stopwatch.StartNew();var feed=Start();
            Require(!window.IsVisible&&window.frame.Child==null&&feed.Calls==1,"first actual notification window waits for snapshot, not rendered loading");
            bool initialAtShow=true;int itemsAtShow=-1;double shownAt=0;
            DependencyObject? rootAtShow=null;
            void ObserveShow(object _,DependencyPropertyChangedEventArgs __){if(!window.IsVisible)return;initialAtShow=window.inboxInitialRead;itemsAtShow=feed.Items.Length;rootAtShow=window.frame.Child;shownAt=clock.Elapsed.TotalMilliseconds;}
            window.IsVisibleChanged+=ObserveShow;
            Pump(45);feed.Initial.TrySetResult([demo]);Until(()=>window.IsVisible,1500);Pump(50);
            window.IsVisibleChanged-=ObserveShow;
            rows.Add($"Visible={window.IsVisible}; initialAtShow={initialAtShow}; itemsAtShow={itemsAtShow}; height={window.Height}; first Show={shownAt:F2}ms");
            Require(window.IsVisible&&!initialAtShow&&itemsAtShow==1&&ReferenceEquals(rootAtShow,window.frame.Child)&&Children<TextBlock>(window.frame).Any(x=>x.Text==demo.Title),"first visible tree contains fixture provider's actual snapshot");
            rows.Add($"Fast fixture provider 45ms; first actual WPF visibility {shownAt:F2}ms; snapshot text confirmed by {clock.Elapsed.TotalMilliseconds:F2}ms (cold fixture, includes layout; no DWM measurement)");
            var settled=window.frame.Child;var calendar=window.calendarUi;Pump(200);
            Require(ReferenceEquals(settled,window.frame.Child)&&ReferenceEquals(calendar,window.calendarUi),"fast snapshot leaves first frame stable");
            window.Record("InboxSettled",directory,demo.Title);
            feed.Subsequent=new(TaskCreationOptions.RunContinuationsAsynchronously);feed.Changed();Until(()=>feed.Calls==2,1000);
            var next=demo with{Id=103,Key="fixture-two",Title="Synthetic second snapshot"};feed.Subsequent.TrySetResult([demo,next]);Until(()=>!window.inboxReading,1200);Pump(50);
            Require(Children<TextBlock>(window.frame).Any(x=>x.Text==next.Title)&&ReferenceEquals(settled,window.frame.Child)&&ReferenceEquals(calendar,window.calendarUi),"settled live delivery updates the existing notification root and calendar");
            feed=Start();feed.Subsequent=new(TaskCreationOptions.RunContinuationsAsynchronously);
            feed.Changed();Pump(20);feed.Initial.TrySetResult([]);
            Until(()=>feed.Calls==2,150);Require(feed.Calls==2&&!window.IsVisible,"initial concurrent event coalesced before first frame");
            feed.Subsequent.TrySetResult([demo]);Until(()=>window.IsVisible,1500);Pump(50);
            Require(Children<TextBlock>(window.frame).Any(x=>x.Text==demo.Title)&&!window.inboxReserved,"coalesced opening displays latest ready snapshot without fallback");
            feed=Start();clock.Restart();Until(()=>window.IsVisible,1500);
            Require(window.IsVisible&&clock.ElapsedMilliseconds<1000&&!feed.Initial.Task.IsCompleted,"deadline presents bounded fallback even if provider has not responded");
            rows.Add($"Slow fixture, unresolved read: fallback first visible observed at {clock.Elapsed.TotalMilliseconds:F2}ms (240ms dispatcher deadline)");
            Pump(200);var delayedRoot=window.frame.Child;var delayedCalendar=window.calendarUi;var measured=window.Height;
            feed.Initial.TrySetResult([demo]);Until(()=>!window.inboxReading,1200);Pump(180);
            Require(Children<TextBlock>(window.frame).Any(x=>x.Text==demo.Title),"late notification is not lost");
            Require(ReferenceEquals(delayedRoot,window.frame.Child)&&ReferenceEquals(delayedCalendar,window.calendarUi)&&Math.Abs(measured-window.Height)<1,"late response cannot remount root/calendar or resize fallback");
            window.Record("InboxLateStable",directory,demo.Title);
            feed=Start();window.HidePanel(true);feed.Initial.TrySetResult([demo]);Pump(250);
            Require(feed.Disposed&&!window.IsVisible&&window.source==null,"dismiss pending first read cannot reopen panel");
            var stale=Start();feed=Start();stale.Initial.TrySetResult([demo]);Pump(40);
            Require(stale.Disposed&&!window.IsVisible&&window.inboxReading&&ReferenceEquals(feed,window.source),"stale response cannot open new session");
            feed.Initial.TrySetResult([]);Until(()=>window.IsVisible,1500);Pump(40);
            Require(Children<TextBlock>(window.frame).Any(x=>x.Text=="Нет уведомлений")&&!window.inboxReserved,"ready empty snapshot stays compact");
            feed=Start();feed.Deny();Until(()=>window.IsVisible,1500);Pump(40);
            Require(Children<Button>(window.frame).Any(b=>AutomationProperties.GetName(b)=="Разрешить доступ"),"permission UI remains available in first snapshot");
            feed=Start(true);Pump(30);feed.Initial.TrySetResult([demo]);Until(()=>window.IsVisible,1500);Pump(180);
            var macRoot=window.frame.Child;Require(window.IsVisible&&Children<TextBlock>(window.frame).Any(x=>x.Text==demo.Title)&&Children<TextBlock>(window.frame).Any(x=>x.Text=="Виджеты"),"mac combined shelf first real tree includes both sections");
            window.DrawWidgets(false);window.UpdateLayout();Require(ReferenceEquals(macRoot,window.frame.Child),"mac widget data update preserves root and calendar");
            window.Record("InboxMacSettled",directory,demo.Title,"Виджеты");
            feed=Start(true);Until(()=>window.IsVisible,1500);Pump(180);
            macRoot=window.frame.Child;var macCalendar=window.calendarUi;var macHeight=window.Height;
            feed.Initial.TrySetResult([demo]);Until(()=>!window.inboxReading,1200);Pump(80);
            Require(ReferenceEquals(macRoot,window.frame.Child)&&ReferenceEquals(macCalendar,window.calendarUi)&&Math.Abs(macHeight-window.Height)<1&&
                Children<TextBlock>(window.frame).Any(x=>x.Text==demo.Title),"mac deadline then notification preserves combined shelf geometry");
            feed=Start(false);feed.Initial.TrySetResult([demo]);Until(()=>window.IsVisible,1500);Pump(200);
            var ui=window.calendarUi!;var grid=ui.Days!;var root=window.frame.Child;var month=window.month;double h=window.Height;
            bool Wheel(int delta){var e=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=UIElement.PreviewMouseWheelEvent};ui.Panel.RaiseEvent(e);window.UpdateLayout();return e.Handled;}
            bool motion=window.kit.Motion;
            Require(Wheel(-120)&&window.month>month,"actual routed wheel advances month");
            if(motion){
                Pump(45);
                double y=(grid.RenderTransform as TranslateTransform)?.Y??0;
                Require(Math.Abs(y)>1&&Math.Abs(y)<80,"mid-animation month grid has visible directional travel");
                rows.Add($"Forward month move at ~45ms: {y:F2} DIP");
                Require(y>0,"forward motion enters from below");
                var reverseClock=Stopwatch.StartNew(); Wheel(120);rows.Add($"Reverse wheel elapsed {reverseClock.Elapsed.TotalMilliseconds:F2}ms; immediate {((TranslateTransform)grid.RenderTransform).Y:F2}; animated {((TranslateTransform)grid.RenderTransform).HasAnimatedProperties}");Pump(45);rows.Add($"Reverse pump elapsed {reverseClock.Elapsed.TotalMilliseconds:F2}ms");double previousY=(grid.RenderTransform as TranslateTransform)?.Y??0;
                rows.Add($"Reverse sample: {previousY:F2} DIP; actual month {window.month:yyyy-MM}; expected {month:yyyy-MM}");
                Require(window.month==month,"rapid reverse detent returns month");
                if(reverseClock.Elapsed.TotalMilliseconds>=200&&Math.Abs(previousY)<.1)
                    rows.Add("SKIP reverse mid-frame direction: dispatcher sample arrived after animation duration; direction not measured");
                else Require(previousY<-.5,"rapid reverse detent enters from above");
                window.Record("CalendarMonthMid",directory,"Уведомления");
                rows.Add($"Reverse month move at ~45ms: {previousY:F2} DIP");
                Pump(220);Require(Math.Abs((grid.RenderTransform as TranslateTransform)?.Y??0)<.1&&Math.Abs(grid.Opacity-1)<.01,"month transition settles with no residual offset or opacity");
            }else rows.Add("SKIP animated path: Windows reduce motion active");
            Require(ReferenceEquals(root,window.frame.Child)&&Math.Abs(window.Height-h)<1,"month transition leaves root/geometry stable");
            feed=Start(false,false);feed.Initial.TrySetResult([demo]);Until(()=>window.IsVisible,1500);Pump(120);
            ui=window.calendarUi!;grid=ui.Days!;Require(Wheel(120)&&!grid.HasAnimatedProperties&&(grid.RenderTransform as TranslateTransform)?.HasAnimatedProperties!=true,"Reduce Motion: no calendar transforms");
        }catch(Exception e){rows.Add(e.ToString());Environment.ExitCode=1;}
        finally{
            File.WriteAllLines(Path.Combine(directory,"inbox-opening.txt"),rows);
            window.HidePanel(true);window.opened=false;window.Close();app.Shutdown();
        }
    }
}
