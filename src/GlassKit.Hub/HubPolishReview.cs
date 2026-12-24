using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassKit.Hub;
internal static class HubPolishReview
{
    [StructLayout(LayoutKind.Sequential)] struct Pt {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct R {public int L,T,Rt,B;public readonly int W=>Rt-L;public readonly int H=>B-T;}
    [StructLayout(LayoutKind.Sequential)] struct Tbi {
        public uint Size;public R Bar;public uint S0,S1,S2,S3,S4,S5;public R B0,B1,Min,Max,Help,Close;
    }
    [DllImport("user32",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktopW(string name,nint device,nint devMode,uint flags,uint access,nint security);
    [DllImport("user32",SetLastError=true)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32")]static extern bool CloseDesktop(nint h);
    [DllImport("user32")]static extern nint GetThreadDesktop(uint id);
    [DllImport("kernel32")]static extern uint GetCurrentThreadId();
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformationW(nint h,int index,StringBuilder name,int bytes,out int need);
    [DllImport("user32",EntryPoint="GetWindowLongPtrW")]static extern nint GetLong(nint h,int n);
    [DllImport("user32",EntryPoint="SendMessageW")]static extern nint Send(nint h,uint msg,nint wp,nint lp);
    [DllImport("user32",EntryPoint="SendMessageW")]static extern nint TitleRects(nint h,uint msg,nint wp,ref Tbi info);
    [DllImport("user32")]static extern bool GetWindowRect(nint h,out R rect);
    [DllImport("user32")]static extern bool ClientToScreen(nint h,ref Pt point);
    [DllImport("user32")]static extern nint GetSystemMenu(nint h,bool revert);
    [DllImport("user32")]static extern bool IsIconic(nint h);
    [DllImport("user32")]static extern bool IsZoomed(nint h);
    [DllImport("user32")]static extern bool IsWindow(nint h);
    [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(nint h,uint key,out int value,int bytes);
    [DllImport("user32")]static extern bool PrintWindow(nint h,nint dc,uint flags);
    [DllImport("user32")]static extern nint GetWindowDC(nint h);
    [DllImport("user32")]static extern int ReleaseDC(nint h,nint dc);
    [DllImport("gdi32")]static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")]static extern nint CreateCompatibleBitmap(nint dc,int w,int h);
    [DllImport("gdi32")]static extern nint SelectObject(nint dc,nint o);
    [DllImport("gdi32")]static extern bool DeleteObject(nint o);
    [DllImport("gdi32")]static extern bool DeleteDC(nint dc);
    static void Pump(){var f=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>f.Continue=false));Dispatcher.PushFrame(f);}
    static nint Coord(int x,int y)=>(nint)((ushort)x|((uint)(ushort)y<<16));

    static void Save(string file,BitmapSource src){var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(src));using var s=File.Create(file);png.Save(s);}
    static BitmapSource? Capture(nint h,R rect){
        if(rect.W is <2 or >4096||rect.H is <2 or >3000)return null;
        // Only the specific synthetic Hub HWND is asked to print itself. Never read a screen DC.
        nint refdc=GetWindowDC(h);if(refdc==0)return null;
        nint mem=CreateCompatibleDC(refdc),bmp=CreateCompatibleBitmap(refdc,rect.W,rect.H),old=0;
        try{
            if(mem==0||bmp==0)return null;old=SelectObject(mem,bmp);
            if(!PrintWindow(h,mem,2))return null;
            var raw=Imaging.CreateBitmapSourceFromHBitmap(bmp,0,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            var copy=new FormatConvertedBitmap(raw,PixelFormats.Bgr24,null,0);copy.Freeze();return copy;
        }finally{if(old!=0)SelectObject(mem,old);if(bmp!=0)DeleteObject(bmp);if(mem!=0)DeleteDC(mem);ReleaseDC(h,refdc);}
    }
    static bool Shaded(BitmapSource src){
        byte[] bytes=new byte[src.PixelHeight*src.PixelWidth*3];src.CopyPixels(bytes,src.PixelWidth*3,0);
        int min=255,max=0;for(int i=0;i<bytes.Length;i+=3){int v=(bytes[i]+bytes[i+1]+bytes[i+2])/3;min=Math.Min(min,v);max=Math.Max(max,v);}return max-min>36;
    }
    static double Contrast(int a,int b){
        double Lum(int rgb){double C(int shift){double s=((rgb>>shift)&255)/255d;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}return .2126*C(0)+.7152*C(8)+.0722*C(16);}
        double x=Lum(a),y=Lum(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    internal static int Run(string directory){
        var dir=Path.GetFullPath(directory);if(dir.Length<3||!char.IsAsciiLetter(dir[0])||dir[1]!=':'||dir[2]!='\\'||new DriveInfo(dir[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return 2;
        Directory.CreateDirectory(dir);var report=new List<string>();bool ok=true;
        void Check(string name,bool value){report.Add((value?"PASS ":"FAIL ")+name);ok&=value;}
        var desktopName="GlassKitHubPolish-"+Guid.NewGuid().ToString("N");nint desktop=0;
        var worker=new Thread(()=>{
            try{
                desktop=CreateDesktopW(desktopName,0,0,0,0xC7,0);
                if(desktop==0||!SetThreadDesktop(desktop))throw new IOException("Private desktop unavailable: "+Marshal.GetLastWin32Error());
                var bound=new StringBuilder(160);
                if(!GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),2,bound,bound.Capacity*2,out _)||bound.ToString()!=desktopName)throw new IOException("Desktop isolation not verified.");
                Check("bound to unique non-input desktop before creating any HWND",true);
                var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
                try{
                    Case(Theme.Light,"Pearl",dir,Check,report);Case(Theme.Dark,"Twilight",dir,Check,report);
                    var hc=new Kit(Theme.Dark,Effects.Glass,Material.Hybrid,false,highContrast:true);
                    Check("high contrast returns both caption colors to DWM defaults",Hub.CaptionColors(hc)==(-1,-1));
                }finally{app.Shutdown();}
            }catch(Exception e){Check("unexpected "+e.GetType().Name+": "+e.Message,false);}
        });
        worker.SetApartmentState(ApartmentState.STA);worker.Start();worker.Join();if(desktop!=0)CloseDesktop(desktop);
        report.Add("NOT TESTED physical pointer hover/press, keyboard focus appearance, Windows Snap flyout, inactive/active compositor transitions. Windows owns these states; no global pointer or keyboard input generated.");
        report.Add(ok?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(dir,"hub-polish.txt"),report);return ok?0:1;
    }
    static void Case(Theme theme,string name,string dir,Action<string,bool> check,List<string> report){
        void Test(string title,bool v)=>check(name+" "+title,v);
        var k=new Kit(theme,Effects.Glass,Material.Hybrid,false);
        var win=new Hub(new(Theme:theme,Effects:Effects.Glass,Motion:false),_=>{}){Width=965,Height=638,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=24,Top=30};
        win.Show();try{
            Pump();win.UpdateLayout();nint h=new WindowInteropHelper(win).Handle;
            if(h==0||!GetWindowRect(h,out var rect))throw new IOException("Fixture HWND missing.");
            var style=GetLong(h,-16).ToInt64();const long flags=0x00C00000|0x00080000|0x00040000|0x00020000|0x00010000;
            Test("system-owned WS_CAPTION + resize + menu + min/max", (style&flags)==flags&&GetSystemMenu(h,false)!=0);
            var origin=new Pt();bool hasOrigin=ClientToScreen(h,ref origin);
            Test("WPF client starts below the native caption",hasOrigin&&origin.Y-rect.T>=20);
            var palette=Hub.CaptionColors(k);
            if(!k.Contrast)Test("requested caption text/background contrast = "+Contrast(palette.Fill,palette.Text).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+":1",Contrast(palette.Fill,palette.Text)>=7);
            var applied=win.CaptionSetStatus;
            if(applied.Fill>=0&&applied.Text>=0)Test("DWM accepted requested caption and text colors",true);
            else report.Add($"UNAVAILABLE {name} Windows caption color override: {applied.Fill:X8}/{applied.Text:X8}.");
            int bc=DwmGetWindowAttribute(h,35,out var fill,4),fc=DwmGetWindowAttribute(h,36,out var color,4);
            if(bc>=0&&fc>=0)Test("DWM readback caption/text colors",fill==palette.Fill&&color==palette.Text);
            else report.Add("UNAVAILABLE "+name+" DWM caption color readback on private desktop. HRESULT "+bc.ToString("X8")+"/"+fc.ToString("X8"));
            var t=new Tbi{Size=(uint)Marshal.SizeOf<Tbi>()};TitleRects(h,0x033F,0,ref t);
            if(t.Min.W>0&&t.Max.W>0&&t.Close.W>0){
                // WM_GETTITLEBARINFOEX and WM_NCHITTEST may describe different button widths on an
                // inactive desktop, including a bare window whose only WndProc is DefWindowProc.
                // Probe actual pixel runs, without pointer motion, and require overlap with each
                // accessible system region and the canonical left-to-right order.
                Test("system accessibility rectangles in order",t.Min.L<t.Max.L&&t.Max.L<t.Close.L);
                int y=(t.Close.T+t.Close.B)/2;
                var runs=new Dictionary<int,List<int>>{[8]=new(),[9]=new(),[20]=new()};
                for(int x=Math.Max(rect.L,t.Min.L-100);x<Math.Min(rect.Rt,t.Close.Rt+64);x++){
                    int value=(int)Send(h,0x84,0,Coord(x,y));if(runs.TryGetValue(value,out var run))run.Add(x);
                }
                bool Meets(int hit,R region)=>runs[hit].Count>=3&&runs[hit].Any(x=>x>=region.L&&x<region.Rt);
                bool hitOk=Meets(8,t.Min)&&Meets(9,t.Max)&&Meets(20,t.Close)&&runs[8][^1]<runs[9][0]&&runs[9][^1]<runs[20][0];
                Test("native min/max/close hit targets L→R",hitOk);
                string Span(int ht)=>runs[ht].Count==0?"none":$"{runs[ht][0]}:{runs[ht][^1]}";
                report.Add($"INFO {name} WM_NCHITTEST at y={y}: min={Span(8)}, max={Span(9)}, close={Span(20)}.");
            }else report.Add("UNAVAILABLE "+name+" native button rectangles from WM_GETTITLEBARINFOEX on private desktop.");
            var visual=(FrameworkElement)win.Content;
            IEnumerable<DependencyObject> Tree(DependencyObject obj){yield return obj;for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)foreach(var inside in Tree(VisualTreeHelper.GetChild(obj,i)))yield return inside;}
            Test("header uses the exact frozen Window.Icon mark",win.Icon is DrawingImage {IsFrozen:true}&&Tree(visual).OfType<Image>().Any(i=>ReferenceEquals(i.Source,win.Icon)));
            var target=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
            target.Render(visual);Save(Path.Combine(dir,name+"-client.png"),target);
            var native=Capture(h,rect);
            int head=origin.Y-rect.T;
            if(native!=null&&head>16&&head<native.PixelHeight&&native.PixelWidth>200){
                var crop=new CroppedBitmap(native,new Int32Rect(0,0,native.PixelWidth,head));
                var buttons=new CroppedBitmap(crop,new Int32Rect(crop.PixelWidth-155,0,155,head));
                if(Shaded(buttons)){Save(Path.Combine(dir,name+"-caption-print.png"),crop);report.Add("INFO "+name+" native non-client PrintWindow image saved (not live DWM hover).");}
                else report.Add("UNAVAILABLE "+name+" PrintWindow did not render caption glyphs; no simulated caption image substituted.");
            }else report.Add("UNAVAILABLE "+name+" PrintWindow private caption readback.");
            // Compare the actual visible production labels to the compiled Hub DLL,
            // not a duplicated release constant or another process's file version.
            var fileVersion=FileVersionInfo.GetVersionInfo(typeof(Hub).Assembly.Location);
            string expected=$"{fileVersion.FileMajorPart}.{fileVersion.FileMinorPart}.{fileVersion.FileBuildPart}";
            Test("compiled assembly and DLL version match "+expected,typeof(Hub).Assembly.GetName().Version?.ToString(3)==expected);
            var footer=Tree(visual).OfType<TextBlock>().SingleOrDefault(x=>x.FontSize==12&&x.Text.StartsWith("GlassKit   /   ",StringComparison.Ordinal));
            Test("visible footer matches compiled version "+expected,footer!=null&&footer.Text=="GlassKit   /   "+expected&&footer.IsVisible&&footer.ActualHeight>0);
            var aboutNav=Tree(visual).OfType<Button>().SingleOrDefault(x=>System.Windows.Automation.AutomationProperties.GetName(x)=="О проекте");
            if(aboutNav==null)throw new IOException("About nav missing");
            aboutNav.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();win.UpdateLayout();
            visual=(FrameworkElement)win.Content;
            var about=Tree(visual).OfType<TextBlock>().SingleOrDefault(x=>x.Text.StartsWith("Версия ",StringComparison.Ordinal));
            var aboutFooter=Tree(visual).OfType<TextBlock>().SingleOrDefault(x=>x.FontSize==12&&x.Text.StartsWith("GlassKit   /   ",StringComparison.Ordinal));
            Test("visible About matches compiled version "+expected,about!=null&&about.Text.StartsWith("Версия "+expected+"    ·",StringComparison.Ordinal)&&about.IsVisible&&about.ActualHeight>0);
            Test("About footer remains same compiled version",aboutFooter?.Text=="GlassKit   /   "+expected&&aboutFooter.IsVisible&&aboutFooter.ActualHeight>0);
            var aboutImage=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
            aboutImage.Render(visual);Save(Path.Combine(dir,name+"-about.png"),aboutImage);
            report.Add("INFO "+name+" About render and sidebar footer produced by real Hub controls; DLL version "+expected+".");
            var caption=Coord(rect.L+Math.Min(260,rect.W/3),origin.Y-9);
            if(Send(h,0x84,0,caption)==2){
                Send(h,0xA3,2,caption);Pump();Test("actual WM_NCLBUTTONDBLCLK maximizes",IsZoomed(h));
                // Restore via system action; leave the window normal for the next pair of tests.
                Send(h,0x112,0xF120,0);Pump();
            }else report.Add("UNAVAILABLE "+name+" private caption double-click hit point.");
            Send(h,0x112,0xF030,0);Pump();Test("SC_MAXIMIZE",IsZoomed(h));
            Send(h,0x112,0xF120,0);Pump();Test("SC_RESTORE after maximize",!IsZoomed(h)&&!IsIconic(h));
            Send(h,0x112,0xF020,0);Pump();Test("SC_MINIMIZE",IsIconic(h));
            Send(h,0x112,0xF120,0);Pump();Test("SC_RESTORE after minimize",!IsIconic(h)&&!IsZoomed(h));
            Send(h,0x112,0xF060,0);Pump();Test("SC_CLOSE destroys only the test HWND",!IsWindow(h));
        }finally{if(win.IsVisible)win.Close();}
    }
}