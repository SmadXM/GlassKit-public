using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassKit.Workspace;
internal static class Review
{
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint devMode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint h);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateWindowExW(uint ex,string cls,string text,uint style,int x,int y,int w,int h,nint parent,nint menu,nint instance,nint arg);
    [DllImport("user32")]static extern bool DestroyWindow(nint h);
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,uint flags);
    [DllImport("user32")]static extern bool ShowWindow(nint h,int mode);
    internal static int Run(string dir)
    {
        string run=Path.GetFullPath(Path.Combine(dir,"workspace-"+Guid.NewGuid().ToString("N")));
        if(run.Length>1024||run.Length<3||!char.IsAsciiLetter(run[0])||run[1]!=':'||run[2]!='\\'||new DriveInfo(run[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return 2;
        Directory.CreateDirectory(run);var report=new List<string>();bool ok=true;
        void Check(string n,bool b){report.Add((b?"PASS ":"FAIL ")+n);ok&=b;}
        string key="test-"+Guid.NewGuid().ToString("N");using(var first=new SingleInstance(key))using(var second=new SingleInstance(key))
            Check("repeat --show gate notifies one owner instead of a second window/undo stack",first.First&&!second.First&&first.TakePendingForReview());
        var work=new Box(-1700,30,-100,1000);
        Check("oversize/negative rectangle fits work area",Geometry.Fit(new(-3000,-1500,3000,3000),work)==work);
        var sample=new Layout("secondary",new(1000,0,2000,800),new(1100,80,1500,400),1,false);
        var dst=Geometry.Target(sample,[new("primary",new(0,0,500,450),new(0,50,500,450),true)]);
        Check("missing monitor maps proportions to primary work area incl top taskbar",dst.Normal==new Box(50,90,250,250));
        var overflow=Geometry.Target(sample with{Normal=new(-1000,-1000,7500,5000)},[new("secondary",work,work,true)]);
        Check("matching monitor with changed geometry clamps size",overflow.Normal==work);
        string desktop="GlassKitWorkspaceReview-"+Guid.NewGuid().ToString("N");nint hd=0;
        var thread=new Thread(()=>{
            try{
                hd=CreateDesktopW(desktop,0,0,0,0xC7,0);
                if(hd==0||!SetThreadDesktop(hd))throw new IOException("Cannot bind isolated desktop: "+Marshal.GetLastWin32Error());
                var name=new StringBuilder(160);
                if(!GetUserObjectInformationW(Windows.GetThreadDesktop(Windows.GetCurrentThreadId()),2,name,name.Capacity*2,out _)||name.ToString()!=desktop)throw new IOException("Isolation not verified.");
                Check("named non-input desktop confirmed before any enumeration or window creation",true);
                NativeRun(run,Check,report);
            }catch(Exception e){Check("unexpected "+e.GetType().Name+": "+e.Message,false);}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(hd!=0)CloseDesktop(hd);
        report.Add(ok?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(run,"review.txt"),report);return ok?0:1;
    }
    static void NativeRun(string run,Action<string,bool> check,List<string> report)
    {
        var owned=new HashSet<nint>();using var windows=new Windows(owned);var session=new Session(windows);
        var screen=Windows.Screens().First(x=>x.Primary);var wa=screen.Work;
        nint Make(string title,int i,bool full=false){
            var r=full?screen.Full:Geometry.Fit(new(wa.L+20+i*32,wa.T+30+i*22,wa.L+300+i*32,wa.T+195+i*22),wa);
            var h=CreateWindowExW(0,"STATIC",title,full?0x90000000u:0x10CF0000u,r.L,r.T,r.W,r.H,0,0,0,0);
            if(h==0)throw new IOException("fixture CreateWindow: "+Marshal.GetLastWin32Error());owned.Add(h);return h;
        }
        void Drop(nint h){if(owned.Remove(h))DestroyWindow(h);}
        Live Live(nint h)=>windows.Read(h)??throw new InvalidOperationException("fixture not eligible");
        void Move(nint h,int i){ShowWindow(h,9);var r=Geometry.Fit(new(wa.L+110+i*34,wa.T+130+i*19,wa.L+460+i*34,wa.T+345+i*19),wa);if(!SetWindowPos(h,0,r.L,r.T,r.W,r.H,0x14))throw new IOException("fixture move");}
        var prefix="Тест · ";
        try{
            nint a=Make(prefix+"Редактор заметок",0), b=Make(prefix+"Редактор схем",1), c=Make(prefix+"План недели",2), d=Make(prefix+"Личное окно",3),fullscreen=Make(prefix+"Игра",0,true);
            var outsider=Live(d);ShowWindow(b,3);ShowWindow(c,6);
            var first=Live(a);var second=Live(b);var third=Live(c);
            check("native window enumeration, four eligible HWNDs one application; fullscreen skipped",windows.List().Count==4&&windows.List().GroupBy(w=>w.Key).Count()==1&&windows.Read(fullscreen)==null);
            check("real normal, maximized, minimized states captured",first.Layout.State==1&&second.Layout.State==3&&third.Layout.State==2);
            windows.Focus(third);
            var frame=new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            check("focus action restores a minimized synthetic window (physical foreground not claimed)",Live(c).Layout.State!=2);
            ShowWindow(c,6);third=Live(c);
            var profile=session.Capture("Проект",new[]{first,second,third}).Save;
            check("separate transient IDs even for same process/class",profile.Windows.Length==3&&profile.Windows.Select(w=>w.Token).Distinct().Count()==3&&Live(d).Token==0);
            string file=Path.Combine(run,"profiles.json");var store=new Store(file);store.Update(x=>x.Add(profile));
            string raw=File.ReadAllText(file);var saved=store.Read().Single();
            check("saved set round-trips without titles, command lines or executable paths",saved.Name==profile.Name&&saved.Windows.SequenceEqual(profile.Windows)&&!raw.Contains("Caption")&&!raw.Contains("Title")&&!raw.Contains("Command")&&!raw.Contains("Key")&&!raw.Contains("Pid")&&!raw.Contains("Thread")&&!raw.Contains("Class")&&!raw.Contains("\\\\VS\\\\")&&!System.Text.RegularExpressions.Regex.Unescape(raw).Contains(prefix));
            Move(a,0);Move(b,1);Move(c,2);var movedB=Live(b).Layout;var movedC=Live(c).Layout;
            var result=session.Restore(saved);check("explicit restore submits exactly three selected changes",result is {Requested:3,Skipped:0});
            check("native normal bounds restored",Geometry.Matches(Live(a).Layout,first.Layout));
            check("native maximized/minimized restored",Geometry.Matches(Live(b).Layout,second.Layout)&&Geometry.Matches(Live(c).Layout,third.Layout));
            check("unselected HWND position and state untouched",Geometry.Matches(outsider.Layout,Live(d).Layout));
            Move(a,4);var manual=Live(a).Layout;var undo=session.Undo();
            check("single undo restores only untouched selected windows",undo is {Requested:2,Skipped:1}&&Geometry.Matches(movedB,Live(b).Layout)&&Geometry.Matches(movedC,Live(c).Layout)&&Geometry.Matches(manual,Live(a).Layout)&&!session.CanUndo);
            Drop(a);nint newA=Make(prefix+"Редактор заметок",0);var newPos=Live(newA).Layout;
            var absent=session.Restore(saved);check("closed/recreated identical-title same-app window is never substituted",absent.Skipped==1&&Live(newA).Token==0&&Geometry.Matches(Live(newA).Layout,newPos));
            check("stale focus request does not activate a replacement",!windows.Focus(first));
            var app=Program.App();var pane=new WorkspacePane(new Kit(Theme.Dark,Effects.Balanced,Material.Hybrid,false,style:GlassStyle.Graphite),windows,store);
            pane.Refresh();pane.Measure(new Size(960,650));pane.Arrange(new Rect(0,0,960,650));pane.UpdateLayout();
            var img=new RenderTargetBitmap(960,650,96,96,PixelFormats.Pbgra32);img.Render(pane);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(img));
            string png=Path.Combine(run,"GlassWorkspace.png");using(var output=new FileStream(png,FileMode.CreateNew,FileAccess.Write))encoder.Save(output);
            check("production WPF view rendered 960x650 from synthetic HWNDs",new FileInfo(png).Length>2000);app.Shutdown();
            report.Add("NOT TESTED real foreground transfer (private desktop was never switched to); physical multi-monitor or full-screen games");
        }finally{foreach(var h in owned.ToArray())Drop(h);}
    }
}