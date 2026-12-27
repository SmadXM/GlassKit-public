using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassKit.Workspace;

/// <summary>Explicit review command. Fresh STA private desktop, no SwitchDesktop, no live input, no desktop capture.</summary>
internal static class OverviewFixture
{
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint devMode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern nint OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint h);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateWindowExW(uint ex,string cls,string text,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint arg);
    [DllImport("user32")]static extern bool DestroyWindow(nint h);
    [DllImport("user32")]static extern bool ShowWindow(nint h,int mode);
    [DllImport("user32")]static extern bool IsWindowVisible(nint h);
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,uint flags);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern int GetClassNameW(nint h,StringBuilder name,int n);

    static string DesktopName(nint desktop)
    {
        var b=new StringBuilder(160);
        if(desktop==0||!GetUserObjectInformationW(desktop,2,b,b.Capacity*2,out _)||b.Length==0)
            throw new InvalidOperationException("Cannot prove private desktop name.");
        return b.ToString();
    }

    internal static int Run(string dir)
    {
        string run=Path.GetFullPath(Path.Combine(dir,"overview-"+Guid.NewGuid().ToString("N")));
        if(run.Length>1024||run.Length<3||!char.IsAsciiLetter(run[0])||run[1]!=':'||run[2]!='\\'||
            new DriveInfo(run[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return 2;
        Directory.CreateDirectory(run);
        // Crash-resistant gate evidence. Worker and main write sequentially (Join before terminal result).
        using var writer=new StreamWriter(new FileStream(Path.Combine(run,"review.txt"),FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(false)){AutoFlush=true};
        bool ok=true;
        void Report(string line)=>writer.WriteLine(line);
        void Check(string n,bool b){Report((b?"PASS ":"FAIL ")+n);ok&=b;}
        OverviewReview.Checks(Check);
        string name="GlassOverviewPrivate-"+Guid.NewGuid().ToString("N");nint desktop=0;
        var thread=new Thread(()=>{
            try
            {
                desktop=CreateDesktopW(name,0,0,0,0xC7,0);
                if(desktop==0||!SetThreadDesktop(desktop))throw new InvalidOperationException("Cannot bind own non-input desktop.");
                // Only query the input desktop's name, never enumerate or switch to it.
                nint input=OpenInputDesktop(0,false,1);
                if(input==0)throw new InvalidOperationException("Cannot verify isolation from input desktop; no HWND created.");
                string inputName;
                try{inputName=DesktopName(input);}finally{CloseDesktop(input);}
                if(DesktopName(Windows.GetThreadDesktop(Windows.GetCurrentThreadId()))!=name||inputName==name)
                    throw new InvalidOperationException("Desktop isolation not proven; no HWND created.");
                Check("Unique named non-input desktop proven before any sample HWND or enumeration",true);
                NativeRun(run,Check,Report);
            }catch(Exception e){Check("fixture blocked or failed: "+e.GetType().Name+" · "+e.Message,false);}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(desktop!=0)CloseDesktop(desktop);
        Report(ok?"RESULT PASS_PRIVATE_FIXTURE_ONLY":"RESULT FAIL_OR_BLOCKED");
        return ok?0:1;
    }

    static void Pump(int ms=100)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
        timer.Start();
        try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
    }

    sealed class PreviewAudit(HashSet<nint> owned,bool real):IOverviewThumbnailApi
    {
        readonly OverviewNative native=new();
        readonly Dictionary<nint,nint> active=[];
        long serial=100;
        internal Func<nint> Destination=()=>0;
        internal readonly HashSet<nint> Attempted=[];
        internal readonly HashSet<nint> Updated=[];
        internal readonly Dictionary<nint,OverviewRect> LastRect=[];
        internal int Registered,Released,ReleaseFailures;
        internal HashSet<nint> ActiveSources=>active.Values.ToHashSet();
        public bool Register(nint dest,nint source,out nint value)
        {
            if(dest==0||dest!=Destination()||!owned.Contains(source)||source==dest)
                throw new InvalidOperationException("Refused thumbnail outside exact fixture HWND allowlist.");
            Attempted.Add(source);
            bool ok;
            if(real)ok=native.Register(dest,source,out value);
            else{value=(nint)(++serial);ok=true;}
            if(ok&&value!=0){active.Add(value,source);Registered++;}
            return ok&&value!=0;
        }
        public bool Size(nint handle,out int width,out int height)
        {
            if(!active.ContainsKey(handle))throw new InvalidOperationException("Unowned relation.");
            if(real)return native.Size(handle,out width,out height);
            width=800;height=500;return true;
        }
        public bool Update(nint handle,OverviewRect rect)
        {
            if(!active.TryGetValue(handle,out nint source)||!rect.Valid)throw new InvalidOperationException("Unowned or invalid preview rect.");
            bool ok=!real||native.Update(handle,rect);
            if(ok){LastRect[source]=rect;Updated.Add(source);}
            return ok;
        }
        public void Release(nint handle)
        {
            if(!active.Remove(handle))throw new InvalidOperationException("Duplicate/unowned release.");
            Released++;
            if(real&&native.ReleaseNative(handle)!=0)ReleaseFailures++;
        }
    }

    sealed class InputAudit(Windows windows,HashSet<nint> owned)
    {
        internal nint Foreground;
        internal readonly List<nint> FocusRequests=[];
        internal readonly List<nint> Navigation=[];
        internal bool Focus(Live target)
        {
            if(!owned.Contains(target.H)||windows.Read(target.H) is not {} actual||!Windows.Same(target,actual))return false;
            FocusRequests.Add(target.H);Foreground=target.H;return true;
        }
    }

    static void NativeRun(string run,Action<string,bool> check,Action<string> report)
    {
        var owned=new HashSet<nint>();using var windows=new Windows(owned);
        var screen=Windows.Screens().FirstOrDefault(x=>x.Primary)??throw new InvalidOperationException("No fixture monitor metadata.");
        var wa=screen.Work;
        nint Make(string title,int i)
        {
            var r=Geometry.Fit(new(wa.L+20+i*32,wa.T+30+i*22,wa.L+380+i*32,wa.T+245+i*22),wa);
            var h=CreateWindowExW(0,"STATIC",title,0x10CF0000u,r.L,r.T,r.W,r.H,0,0,0,0);
            if(h==0)throw new InvalidOperationException("Sample HWND unavailable.");
            owned.Add(h);
            // Real child content belongs to this synthetic HWND only; no personal window pixels.
            CreateWindowExW(0,"STATIC","LOCAL TEST CONTENT",0x50000000u,14,15,250,42,h,0,0,0);
            return h;
        }
        Application? app=null;var views=new List<OverviewWindow>();
        void Close(OverviewWindow v){if(!v.FixtureClosed)v.Close();Pump(40);}
        try
        {
            var a=Make("ТЕСТ · Редактор заметок",0);
            var b=Make("ТЕСТ · Редактор схем",1);
            var c=Make("ТЕСТ · План недели (свёрнуто)",2);
            void Describe(nint h,string sample,string phase)
            {
                if(!owned.Contains(h)||!windows.FixtureOnly)throw new InvalidOperationException("Not an owned fixture HWND.");
                var cls=new StringBuilder(160);GetClassNameW(h,cls,cls.Capacity);
                var p=Windows.StartPlacement();bool placement=Windows.GetWindowPlacement(h,ref p);
                var live=windows.ReadForFixture(h,out string reason);
                report($"FIXTURE_READ {phase} {sample} HWND={h.ToInt64()} class={cls} visible={IsWindowVisible(h)} placement_ok={placement} show={(placement?p.Show:0)} native_state={(live?.Layout.State.ToString()??"unavailable")} eligible={live!=null} reason={reason}");
            }
            Describe(a,"A","created");Describe(b,"B","created");Describe(c,"C","created");
            // Hidden launch may hide the first created overlapped HWND despite WS_VISIBLE (actual previous receipt).
            // Only own sample A may be shown, without moving/resizing/activation/z-order changes.
            if(!owned.Contains(a)||!windows.FixtureOnly)throw new InvalidOperationException("Refused nonfixture show.");
            bool shownA=IsWindowVisible(a)||SetWindowPos(a,0,0,0,0,0,0x0057); // SHOWWINDOW|NOACTIVATE|NOMOVE|NOSIZE|NOZORDER
            Pump(50);Describe(a,"A","after-explicit-show");
            check("Own synthetic A visibility ensured without activation",shownA&&IsWindowVisible(a));
            if(!owned.Contains(c)||!windows.FixtureOnly)throw new InvalidOperationException("Refused nonfixture placement.");
            // The first Win32 ShowWindow call may obey launch STARTUPINFO (SW_HIDE).
            // Consume that state on our own sample C; never on the Overview host or a user window.
            ShowWindow(c,10);Pump(50);Describe(c,"C","after-SW_SHOWDEFAULT");
            var placement=Windows.StartPlacement();
            if(!Windows.GetWindowPlacement(c,ref placement))throw new InvalidOperationException("Sample C placement unavailable.");
            placement.Flags=0;placement.Show=2; // explicit SW_SHOWMINIMIZED, own synthetic C only
            bool placed=Windows.SetWindowPlacement(c,in placement);Pump();
            check("Explicit private synthetic C minimized placement accepted by Win32",placed);
            Describe(a,"A","after-placement");Describe(b,"B","after-placement");Describe(c,"C","after-placement");
            var source=windows.List();
            bool exact=source.Select(x=>x.H).ToHashSet().SetEquals(owned)&&source.Count==3;
            bool states=windows.Read(a)?.Layout.State==1&&windows.Read(b)?.Layout.State==1&&windows.Read(c)?.Layout.State==2;
            check("Real private HWND allowlist exactly contains three synthetic windows",exact);
            check("Native normal/minimized state readback",states);
            if(!shownA||!placed||!exact||!states)throw new InvalidOperationException("Fixture HWND/state preconditions failed; no WPF host or DWM registration.");
            app=Program.App();var kit=new Kit(Theme.Dark,Effects.Balanced,Material.Hybrid,false,style:GlassStyle.Liquid);
            (OverviewWindow View,PreviewAudit Api,InputAudit Input) Open(bool real,nint previous)
            {
                var api=new PreviewAudit(owned,real);var input=new InputAudit(windows,owned);
                var view=OverviewWindow.CreateFixture(windows,kit,previous,
                    new(api,input.Focus,()=>input.Foreground,h=>input.Navigation.Add(h)));
                views.Add(view);api.Destination=()=>view.FixtureHandle;
                view.Width=1120;view.Height=680;view.Left=24;view.Top=24;
                view.Show();input.Foreground=view.FixtureHandle;Pump();
                view.UpdateLayout();view.FixtureRender();
                return(view,api,input);
            }
            // This branch attempts actual documented DWM registration/size/update/unregister.
            var real=Open(true,a);var realCards=real.View.FixtureCards();
            check("Production Overview actual private cards expose source titles and whole-card hit area",
                realCards.Length==3&&realCards.All(x=>x.Clickable&&x.Caption.StartsWith("ТЕСТ · ",StringComparison.Ordinal)&&x.Bounds.Valid)&&
                realCards.Where(x=>!x.Minimized).All(x=>x.FullyVisible));
            check("DWM uses only two eligible normal sources; minimized remains selectable placeholder",
                real.Api.Attempted.SetEquals(new[]{a,b})&&realCards.Single(x=>x.H==c) is {Minimized:true,Clickable:true,ThumbnailActive:false});
            bool actualDwm=real.Api.Updated.SetEquals(new[]{a,b})&&realCards.Where(x=>!x.Minimized).All(x=>x.ThumbnailActive);
            if(actualDwm)
                report("PASS DWM native Register/Size/Update on exact private sample HWND pair; compositor pixels NOT captured.");
            else
                report($"NT DWM real compositor unavailable/partial on non-input desktop (registered {real.Api.Registered}, updated sources {real.Api.Updated.Count}); fallback retained.");
            real.View.FixturePreviews(false);
            check("Real DWM off-toggle releases every successfully registered private relation",real.Api.ActiveSources.Count==0&&real.Api.Registered==real.Api.Released&&real.Api.ReleaseFailures==0);
            if(actualDwm)real.View.FixturePreviews(true);
            Close(real.View);
            check("Real DWM close releases all registered relations without unowned handle",real.Api.ActiveSources.Count==0&&real.Api.Registered==real.Api.Released&&real.Api.ReleaseFailures==0);
            if(!actualDwm)throw new InvalidOperationException("Actual private DWM unavailable/partial; no retry or fake substitution for this acceptance run.");

            // Deterministic known fake API: geometry/visibility/input contracts still use real WPF layout and real synthetic identities.
            var fake=Open(false,a);var visible=fake.View.FixtureCards();
            check("Known fake preview provider registers visible normal HWND pair only",
                fake.Api.ActiveSources.SetEquals(new[]{a,b})&&visible.Single(x=>x.H==c) is {Clickable:true,ThumbnailActive:false});
            check("Actual client-pixel preview rect equals letterboxed fake-source fit at this desktop DPI",
                visible.Where(x=>!x.Minimized).All(x=>fake.Api.LastRect.TryGetValue(x.H,out var r)&&
                    r==OverviewPolicy.Aspect(x.Preview,800,500)&&OverviewPolicy.Visible(r,x.Preview)));
            check("Actual private preview rectangles are within whole-card clickable bounds",visible.All(x=>OverviewPolicy.Visible(x.Preview,x.Bounds)));

            fake.View.Width=430;fake.View.Height=320;Pump();fake.View.UpdateLayout();fake.View.FixtureRender();
            var narrow=fake.View.FixtureCards();
            check("Resize/scroll only retains fully visible normal thumbnail slots",
                narrow.Any(x=>!x.FullyVisible)&&narrow.All(x=>x.ThumbnailActive==(x.FullyVisible&&!x.Minimized))&&
                fake.Api.ActiveSources.SetEquals(narrow.Where(x=>x.FullyVisible&&!x.Minimized).Select(x=>x.H)));
            fake.View.Width=1120;fake.View.Height=680;Pump();fake.View.UpdateLayout();fake.View.FixtureRender();
            fake.View.FixturePreviews(false);
            check("Known fake off-toggle clears all; re-enable restores only eligible normal slots",fake.Api.ActiveSources.Count==0);
            fake.View.FixturePreviews(true);
            check("Known fake re-enable proves exact pair",fake.Api.ActiveSources.SetEquals(new[]{a,b}));

            // Render actual production control tree, not desktop and not DWM compositor. Safe fixture labels.
            fake.View.FixturePreviews(false);
            var tree=fake.View.FixtureTree();
            var dpi=VisualTreeHelper.GetDpi(tree);
            int pw=Math.Max(1,(int)Math.Round(tree.ActualWidth*dpi.DpiScaleX));
            int ph=Math.Max(1,(int)Math.Round(tree.ActualHeight*dpi.DpiScaleY));
            var image=new RenderTargetBitmap(pw,ph,96*dpi.DpiScaleX,96*dpi.DpiScaleY,PixelFormats.Pbgra32);
            image.Render(tree);string png=Path.Combine(run,"Overview-TEST-FIXTURE-WPF.png");Save(image,png);
            check("Rendered actual WPF Overview controls from private sample HWNDs",new FileInfo(png).Length>2000);
            foreach(int scale in new[]{96,144,192})
            {
                string p=Path.Combine(run,$"Overview-TEST-FIXTURE-WPF-SIMULATED-3440x1440-{scale}DPI.png");
                var bmp=RenderAt(tree,kit,3440,1440,scale);
                Save(bmp,p);
                check($"Production WPF tree 3440x1440 simulated {scale} DPI fixture image",
                    bmp.PixelWidth==3440&&bmp.PixelHeight==1440&&new FileInfo(p).Length>2000);
                var dip=fake.View.FixtureDipLayout();
                check($"Simulated {scale} DPI actual WPF cards remain within content horizontally, preview within card, no card overlap",
                    LayoutFits(dip));
            }
            report("All PNGs: synthetic sample titles, WPF visual tree only; live DWM thumbnail pixels deliberately not captured; simulated DPI does not change Windows settings.");
            fake.View.InvalidateMeasure();fake.View.InvalidateArrange();fake.View.UpdateLayout();Pump(100);
            fake.View.FixtureRender();var cards=fake.View.FixtureCards();
            check("Cancelled gesture retains rejection through late actual routed Button.Click (controlled, no physical pointer)",
                fake.View.FixtureLateClickAfterLayoutChange(0)&&fake.Input.FocusRequests.Count==0&&!fake.View.FixtureClosed);
            int from=0,to=OverviewPolicy.Next(cards.Length,from,fake.View.FixtureColumns,1,0);
            check("Production arrow route picks expected same row synthetic HWND",
                fake.View.FixtureKey(Key.Right,from)&&fake.Input.Navigation.LastOrDefault()==cards[to].H);
            int target=Array.FindIndex(cards,x=>x.H==b);
            check("Production Enter route selected exact synthetic HWND",target>=0&&fake.View.FixtureKey(Key.Enter,target));
            Pump(180);
            check("ThreadPool completion returned to owning Dispatcher",fake.View.FixtureCompletionMarshalled);
            check("Controlled focus-provider readback closed overview; no additional target",fake.View.FixtureClosed&&fake.Input.FocusRequests.SequenceEqual(new[]{b})&&fake.Api.ActiveSources.Count==0);

            var superseded=Open(false,a);int supersededIndex=Array.FindIndex(superseded.View.FixtureCards(),x=>x.H==b);
            check("Controlled delayed selection started before third-party foreground changes",supersededIndex>=0&&superseded.View.FixtureKey(Key.Enter,supersededIndex));
            superseded.Input.Foreground=c;Pump(180);
            check("Post-delay third synthetic foreground is not dismissed or refocused",superseded.View.FixtureCompletionMarshalled&&
                !superseded.View.FixtureClosed&&superseded.Input.FocusRequests.SequenceEqual(new[]{b}));
            superseded.View.FixtureKey(Key.Escape,-1);
            check("Closing superseded selection does not restore original over a third target",superseded.View.FixtureClosed&&superseded.Input.FocusRequests.SequenceEqual(new[]{b}));
            var cancelled=Open(false,a);int cancelledIndex=Array.FindIndex(cancelled.View.FixtureCards(),x=>x.H==b);
            check("Controlled selection starts before immediate close",cancelledIndex>=0&&cancelled.View.FixtureKey(Key.Enter,cancelledIndex));
            cancelled.View.FixtureKey(Key.Escape,-1);Pump(180);
            check("Closed generation remains closed and all relations gone after delayed callback",cancelled.View.FixtureClosed&&
                cancelled.Input.FocusRequests.SequenceEqual(new[]{b})&&cancelled.Api.ActiveSources.Count==0);

            var escape=Open(false,a);
            check("Esc restores original only with verified own foreground and live identity",escape.View.FixtureKey(Key.Escape,-1)&&
                escape.View.FixtureClosed&&escape.Input.FocusRequests.SequenceEqual(new[]{a})&&escape.Api.ActiveSources.Count==0);
            var third=Open(false,a);third.Input.Foreground=b;
            check("Esc never steals focus from another synthetic HWND",third.View.FixtureKey(Key.Escape,-1)&&
                third.View.FixtureClosed&&third.Input.FocusRequests.Count==0);
            var stale=Open(false,a);int staleIndex=Array.FindIndex(stale.View.FixtureCards(),x=>x.H==a);
            if(!owned.Remove(a)||!DestroyWindow(a))throw new InvalidOperationException("Cannot destroy own sample source.");
            check("Enter route for a closed HWND is consumed safely",staleIndex>=0&&stale.View.FixtureKey(Key.Enter,staleIndex));
            Pump(100);
            check("No fake focus provider invoked on a stale target",!stale.View.FixtureClosed&&stale.Input.FocusRequests.Count==0);
            check("Esc refuses closed original HWND, no alternative target",stale.View.FixtureKey(Key.Escape,-1)&&
                stale.View.FixtureClosed&&stale.Input.FocusRequests.Count==0);

            // Real Windows focus APIs only target the explicitly owned private minimized sample.
            // Non-input desktops cannot establish a real user foreground result.
            if(windows.Read(c) is {} minimized)
            {
                bool accepted=windows.Focus(minimized);Pump(180);
                bool restored=windows.Read(c) is {} after&&after.Layout.State!=2;
                report($"NT physical foreground transfer (private desktop never switched); native focus return={accepted}, private minimized restore observed={restored}.");
            }
            report("NT physical mixed-DPI/multi-monitor task switching, global hotkey, input-desktop DWM composited pixels, indistinguishable same-process HWND reuse; no system input injected.");
        }
        finally
        {
            try{
                foreach(var view in views)try{Close(view);}catch(Exception e){check("private review view cleanup: "+e.GetType().Name,false);}
            }finally{
                try{app?.Shutdown();}
                finally{foreach(nint h in owned.ToArray()){owned.Remove(h);DestroyWindow(h);}}
            }
        }
    }

    static bool LayoutFits(OverviewFixtureDipLayout layout)
    {
        if(layout.Width<=0||layout.Width>OverviewPolicy.MaxContentDip+1||layout.Columns is <1 or >5||layout.Cards.Length!=3)return false;
        foreach(var c in layout.Cards)
        {
            var b=c.Bounds;var p=c.Preview;
            if(b.Width<=0||b.Height<=0||p.Width<=0||p.Height<=0||b.Left< -1||b.Right>layout.Width+1)return false;
            b.Inflate(1,1);if(!b.Contains(p))return false;
        }
        for(int i=0;i<layout.Cards.Length;i++)for(int j=i+1;j<layout.Cards.Length;j++)
        {
            var intersection=System.Windows.Rect.Intersect(layout.Cards[i].Bounds,layout.Cards[j].Bounds);
            if(!intersection.IsEmpty&&intersection.Width>1&&intersection.Height>1)return false;
        }
        return true;
    }
    static RenderTargetBitmap RenderAt(FrameworkElement tree,Kit kit,int pixelsW,int pixelsH,int dpi)
    {
        double scale=dpi/96d,width=pixelsW/scale,height=pixelsH/scale;
        double contentWidth=Math.Min(OverviewPolicy.MaxContentDip,width);
        tree.Measure(new System.Windows.Size(contentWidth,height));
        tree.Arrange(new System.Windows.Rect(0,0,contentWidth,height));tree.UpdateLayout();
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())
        {
            dc.DrawRectangle(kit.Raised,null,new System.Windows.Rect(0,0,width,height));
            dc.DrawRectangle(new VisualBrush(tree){Stretch=Stretch.Uniform},null,
                new System.Windows.Rect((width-contentWidth)/2,0,contentWidth,height));
        }
        var bmp=new RenderTargetBitmap(pixelsW,pixelsH,dpi,dpi,PixelFormats.Pbgra32);bmp.Render(visual);return bmp;
    }
    static void Save(BitmapSource bitmap,string file)
    {
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write);encoder.Save(output);
    }
}
