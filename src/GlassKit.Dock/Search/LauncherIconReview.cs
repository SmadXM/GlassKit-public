using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Interop;
using Key=System.Windows.Input.Key;
using GlassKit.Design;

namespace GlassKit.Dock.Search;

sealed partial class LauncherWindow{
    // Actual Launcher result draw path, but no provider, Shell COM, local paths,
    // settings, clipboard, app launches, foreground change or physical input.
    internal static int ReviewIcons(string directory){
        Directory.CreateDirectory(directory);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var lines=new List<string>();
        int failures=0;void Check(bool ok,string name){lines.Add((ok?"PASS ":"FAIL ")+name);if(!ok)failures++;}
        void Pump(int ms){var frame=new DispatcherFrame();var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};
            timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        bool Until(Func<bool> ready,int maxMs){var clock=Stopwatch.StartNew();while(!ready()&&clock.ElapsedMilliseconds<maxMs)Pump(12);return ready();}
        try{
            CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
            foreach(int count in new[]{100,600}){
                using var gate=new ManualResetEventSlim(false);
                var counts=new ConcurrentDictionary<string,int>(StringComparer.OrdinalIgnoreCase);
                int active=0,peak=0,started=0,done=0;
                ImageSource ExtractFixture(Hit hit){
                    int running=Interlocked.Increment(ref active);
                    int old;do{old=Volatile.Read(ref peak);}while(running>old&&Interlocked.CompareExchange(ref peak,running,old)!=old);
                    int ticket=Interlocked.Increment(ref started);
                    counts.AddOrUpdate(hit.Id,1,(_,v)=>v+1);
                    try{
                        if(ticket<=2&&!gate.Wait(TimeSpan.FromSeconds(4)))throw new TimeoutException("release");
                        Thread.Sleep(8);var brush=new SolidColorBrush(Color.FromRgb((byte)(hit.Title.Length*11),138,192));brush.Freeze();
                        var graphic=new DrawingImage(new GeometryDrawing(brush,null,new RectangleGeometry(new System.Windows.Rect(0,0,32,32))));
                        graphic.Freeze();return graphic;
                    }finally{Interlocked.Decrement(ref active);Interlocked.Increment(ref done);}
                }
                var w=new LauncherWindow(_=>throw new InvalidOperationException("No launch in fixture"),false,ExtractFixture){
                    ShowActivated=false,ShowInTaskbar=false,Topmost=false};
                w.kit=new(Theme.Dark,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);
                w.root.Children.Add(w.results);w.prefs=new LauncherOptions{History=false};w.capacity=7;
                var hosts=new List<(Grid Host,Hit Hit)>();w.reviewIconHost=(h,x)=>hosts.Add((h,x));
                var rank=new Ranking();var hits=Enumerable.Range(0,count).Select(i=>new Hit(
                    i%3==0?"apps":"files",$"Fixture Alpha {i:000}","fixture",$@"Q:\Fixture\Item{i:000}.exe","","fixture|alpha")).ToArray();
                var terms=new[]{"fixture","fixture a","fixture al","fixture alp","fixture alph","fixture alpha","fixt","alpha"};
                void Render(string term){
                    w.opened=false;w.query.Text=term;w.opened=true;
                    w.Display(rank.Sort(hits,term,12,CancellationToken.None),"");
                }
                bool Resolved(Grid h)=>h.Children.OfType<Image>().Any();
                var wall=Stopwatch.StartNew();long uiBefore=GC.GetAllocatedBytesForCurrentThread(),allBefore=GC.GetTotalAllocatedBytes(true);
                Render("fixture");Check(Until(()=>Volatile.Read(ref started)>=2,1500),$"{count}: two native slots occupied");
                for(int i=0;i<32;i++)Render(terms[i%terms.Length]);
                int previousHosts=hosts.Count;Render("fixture");var latest=hosts.Skip(previousHosts).Select(x=>x.Host).ToArray();
                gate.Set();wall.Restart();
                Check(Until(()=>latest.All(Resolved),6500),$"{count}: final visible icons resolve");
                double finalMs=wall.Elapsed.TotalMilliseconds;Pump(80);
                int lateWrites=hosts.Take(previousHosts).Count(x=>Resolved(x.Host));
                int repeated=counts.Sum(x=>Math.Max(0,x.Value-1));long ui=GC.GetAllocatedBytesForCurrentThread()-uiBefore;
                lines.Add($"{count} entries: requested {hosts.Count}, started {started}, done {done}, duplicateExtractions {repeated}, detachedWrites {lateWrites}, peakWorkers {peak}, latestLatencyMs {finalMs:F2}, UiAllocatedBytes {ui}, TotalManagedAllocatedBytes {GC.GetTotalAllocatedBytes(true)-allBefore}");
                Check(latest.Length==7&&peak<=2,$"{count}: seven visible icons, two-worker limit");
                Check(repeated==0,$"{count}: no duplicate extraction for same visible key");
                Check(lateWrites==0,$"{count}: no mutation of detached host");
                var selectedHit=w.hits[1];w.selected=1;w.action=1;
                w.Display(w.hits.Reverse().ToArray(),"");
                Check(w.hits[w.selected].Id==selectedHit.Id&&w.action==1,$"{count}: selection/action follows exact identity across renewed result ordering");
                // Hidden HWND only: route the handler without physical input or focus.
                if(Keyboard.Modifiers==ModifierKeys.None){
                    nint hidden=new WindowInteropHelper(w).EnsureHandle();
                    var src=HwndSource.FromHwnd(hidden)!;
                    int prior=w.selected;
                    var down=new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Down){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                    w.Keys(w,down);Check(down.Handled&&w.selected==(prior+1)%w.hits.Length&&w.action==0,$"{count}: Down changes selection and resets action");
                    var up=new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Up){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                    w.Keys(w,up);Check(up.Handled&&w.selected==prior,$"{count}: Up restores prior selection");
                    var tab=new KeyEventArgs(Keyboard.PrimaryDevice,src,0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                    w.Keys(w,tab);Check(tab.Handled&&w.action==1,$"{count}: Tab cycles available action without launching");
                }else lines.Add("SKIP key handler: real modifier currently held");
                Pump(100);w.opened=false;w.Close();
            }
            // Direct scheduler policy: no HWND resolution even for fake windows.
            var stamp=new ConcurrentQueue<Hit>();
            var gray=new DrawingImage(new GeometryDrawing(Brushes.Gray,null,new RectangleGeometry(new System.Windows.Rect(0,0,32,32))));gray.Freeze();
            using(var q=new LauncherIconQueue(hit=>{stamp.Enqueue(hit);return gray;})){
                var a=new Hit("windows","First","", @"Q:\Fixture\shared.exe","",Window:new(12,101,"First",@"Q:\Fixture\shared.exe",10));
                var b=a with{Title="Second",Window=new(13,101,"Second",a.Target,10)};
                int published=0;
                foreach(var item in new[]{a,b,a})q.Request(item,_=>published++);
                q.Pump();Check(Until(()=>published==3,1000)&&stamp.Count==2,"two different HWNDs with one path stay distinct; repeated same HWND shares extraction");
                q.BeginFrame();q.Request(a,_=>published++);q.Pump();
                Check(published==4&&stamp.Count==2,"ready cached icon delivered synchronously");
                q.EndSession();q.Request(a,_=>published++);q.Pump();
                Check(Until(()=>published==5,1000)&&stamp.Count==3,"window icon is not reused across search sessions");
            }
            using(var hold=new ManualResetEventSlim(false)){
                int started=0,publishedOld=0,publishedNew=0;
                using var q=new LauncherIconQueue(hit=>{Interlocked.Increment(ref started);hold.Wait(3000);return gray;});
                var abandoned=Enumerable.Range(0,7).Select(i=>new Hit("apps",$"Old {i}","",$@"Q:\Old\App{i}.exe","")).ToArray();
                var current=Enumerable.Range(0,7).Select(i=>new Hit("apps",$"New {i}","",$@"Q:\New\App{i}.exe","")).ToArray();
                foreach(var a in abandoned)q.Request(a,_=>publishedOld++);q.Pump();
                Check(Until(()=>started==2,1000),"disjoint query starts two old native calls");
                q.BeginFrame();foreach(var b in current)q.Request(b,_=>publishedNew++);q.Pump();hold.Set();
                Check(Until(()=>publishedNew==7,1200)&&started==9&&publishedOld==0,"disjoint query discards five unstarted old calls; only in-flight native calls finish");
            }
            using(var hold=new ManualResetEventSlim(false)){
                int started=0,stale=0,ready=0;
                using var q=new LauncherIconQueue(h=>{int i=Interlocked.Increment(ref started);if(i==1)hold.Wait(3000);return gray;});
                var hit=new Hit("windows","Exact","",@"Q:\Fixture\shared.exe","",Window:new(15,102,"Exact",@"Q:\Fixture\shared.exe",11));
                q.Request(hit,_=>stale++);q.Pump();Check(Until(()=>started==1,1000),"close test has a pending native window icon");
                q.EndSession();q.Request(hit,_=>ready++);q.Pump();
                Check(Until(()=>ready==1,1200)&&started==2,"same identity reopened starts fresh window extraction");
                hold.Set();Pump(100);Check(stale==0,"late previous session icon cannot mutate closed frame");
            }
            using(var q=new LauncherIconQueue(h=>{stamp.Enqueue(h);return gray;})){
                int ready=0;var first=new Hit("apps","Cache first","",@"Q:\Fixture\cache-first.exe","");
                var before=stamp.Count;q.Request(first,_=>ready++);q.Pump();Check(Until(()=>ready==1,1000),"cache fixture first entry ready");
                q.BeginFrame();q.Request(first with{Target=first.Target.ToUpperInvariant()},_=>ready++);q.Pump();
                Check(ready==2&&stamp.Count==before+1,"case-insensitive local identity preserves previous cache semantics");
                for(int start=0;start<80;start+=7){
                    q.BeginFrame();int prior=ready,number=Math.Min(7,80-start);
                    for(int i=start;i<start+number;i++)q.Request(new("apps",$"Cache {i}","",$@"Q:\Fixture\cache-{i}.exe",""),_=>ready++);
                    q.Pump();if(!Until(()=>ready==prior+number,1500))throw new TimeoutException("cache fixture");
                }
                q.BeginFrame();int again=stamp.Count;q.Request(first,_=>ready++);q.Pump();
                Check(Until(()=>stamp.Count>again,1000),"81st icon evicts oldest; bounded cache");
            }
        }catch(Exception e){lines.Add(e.ToString());failures++;}
        finally{File.WriteAllLines(Path.Combine(directory,"launcher-icons.txt"),lines);app.Shutdown();}
        return failures==0?0:1;
    }
}
