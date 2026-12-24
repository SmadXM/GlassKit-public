using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassKit.Drop;

// Opt-in, bounded live compositor regression check. All files/profile and the
// visible witness are synthetic. No real Drop mutex, no cursor moves, no user
// shelf/profile reads, and no screenshots outside our own witness window.
internal static class CompositionReview
{
    [StructLayout(LayoutKind.Sequential)] struct NativeRect{public int L,T,R,B;public readonly int W=>R-L;public readonly int H=>B-T;}
    [StructLayout(LayoutKind.Sequential)] struct Point32{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo{
        public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;
        public int Xppm,Yppm;public uint ColorsUsed,Important;
    }
    [DllImport("user32")] static extern bool GetWindowRect(nint h,out NativeRect rect);
    [DllImport("user32")] static extern nint WindowFromPoint(Point32 p);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h,nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleBitmap(nint dc,int width,int height);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc,nint value);
    [DllImport("gdi32")] static extern bool DeleteObject(nint value);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern bool BitBlt(nint destination,int x,int y,int width,int height,nint source,int sx,int sy,uint op);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc,nint bitmap,uint start,uint lines,[Out] byte[] bits,ref BitmapInfo info,uint usage);
    [DllImport("dwmapi")] static extern int DwmFlush();
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h,int attr,out int value,int size);

    static IEnumerable<Button> Buttons(DependencyObject node){
        if(node is Button b)yield return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)foreach(var child in Buttons(VisualTreeHelper.GetChild(node,i)))yield return child;
    }
    static Button FindButton(FrameworkElement view,string name)=>Buttons(view).Single(b=>AutomationProperties.GetName(b)==name);
    static Point ButtonCenter(FrameworkElement view,Button b)=>b.TranslatePoint(new Point(b.ActualWidth/2,b.ActualHeight/2),view);
    static bool Hits(FrameworkElement view,Button b){
        DependencyObject? target=view.InputHitTest(ButtonCenter(view,b)) as DependencyObject;
        while(target!=null&&target!=b)target=VisualTreeHelper.GetParent(target);
        return target==b;
    }
    static void Pump(int ms){
        var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);
    }
    static bool OwnArea(NativeRect r,nint shelf,nint witness){
        const int stride=1;
        for(int y=r.T;y<r.B;y+=stride)for(int x=r.L;x<r.R;x+=stride){
            var h=WindowFromPoint(new(){X=x,Y=y});if(h!=shelf&&h!=witness)return false;
        }
        return true;
    }
    static byte[] Capture(string path,nint shelf,nint witness,out int width,out int height){
        if(!GetWindowRect(shelf,out var r)||!GetWindowRect(witness,out var cover))throw new InvalidOperationException("No owned native bounds");
        r.L+=5;r.T+=5;r.R-=5;r.B-=5;
        if(r.W<40||r.H<40||r.L<cover.L||r.T<cover.T||r.R>cover.R||r.B>cover.B||!OwnArea(r,shelf,witness))
            throw new InvalidOperationException("Own synthetic witness does not cover test capture; no screen capture");
        width=r.W;height=r.H;
        var pixels=new byte[width*height*4];nint screen=GetDC(0),dc=0,bitmap=0,old=0;
        if(screen==0)throw new InvalidOperationException("Display DC unavailable");
        try{
            dc=CreateCompatibleDC(screen);bitmap=CreateCompatibleBitmap(screen,width,height);
            if(dc==0||bitmap==0)throw new InvalidOperationException("Own bounds capture allocation failed");
            old=SelectObject(dc,bitmap);
            if(old==0||!BitBlt(dc,0,0,width,height,screen,r.L,r.T,0x40CC0020))
                throw new InvalidOperationException("BitBlt of owned witness area failed");
            SelectObject(dc,old);old=0;
            var info=new BitmapInfo{Size=40,Width=width,Height=-height,Planes=1,BitCount=32};
            if(GetDIBits(screen,bitmap,0,(uint)height,pixels,ref info,0)!=height||!OwnArea(r,shelf,witness))
                throw new InvalidOperationException("Owned area changed during capture; discarded");
        }finally{
            if(old!=0)SelectObject(dc,old);if(bitmap!=0)DeleteObject(bitmap);if(dc!=0)DeleteDC(dc);ReleaseDC(0,screen);
        }
        for(int i=3;i<pixels.Length;i+=4)pixels[i]=255;
        var source=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(source));
        using var output=File.Create(path);encoder.Save(output);
        return pixels;
    }
    internal static int Run(string output){
        var dir=Path.GetFullPath(output);Directory.CreateDirectory(dir);
        var log=new List<string>();bool all=true;
        void Check(string name,bool valid){log.Add((valid?"PASS ":"FAIL ")+name);all&=valid;}
        // Deliberately use the real non-demo ShelfWindow path; separate profiles and
        // witness placements are supplied only in this explicit review entry point.
        try{
            if(EdgeMonitor.Fullscreen())throw new InvalidOperationException("True fullscreen active; no visible probe");
            var settled=new Dictionary<(Theme Theme,bool Motion),(int Ink,double BackgroundLuminance,int Width,int Height)>();
            static double Linear(double s){s/=255;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
            static double Lum(uint c)=>.2126*Linear((c>>16)&255)+.7152*Linear((c>>8)&255)+.0722*Linear(c&255);
            foreach(var (theme,motion) in new[]{(Theme.Dark,true),(Theme.Light,true),(Theme.Dark,false),(Theme.Light,false)}){
                string label=$"{theme}-{(motion?"Motion":"Static")}";
                var folder=Path.Combine(dir,"synthetic-"+Guid.NewGuid().ToString("N"));
                var profileDir=Path.Combine(folder,"profile");Directory.CreateDirectory(profileDir);
                string a=Path.Combine(folder,"Test-one.txt"),b=Path.Combine(folder,"Test-two.txt");
                File.WriteAllText(a,"synthetic one");File.WriteAllText(b,"synthetic two");
                if(!new EdgePreference(Path.Combine(profileDir,"edge-v1.flag")).Save(true))throw new IOException("Synthetic opt-in failed");
                var prefs=new SharedLook(Theme:theme,Motion:motion);
                var kit=new Kit(theme,prefs.Effects,Material.Hybrid,motion,style:prefs.Material);
                var prior=GetForegroundWindow();
                var witness=new Window{Title="Glass Drop · synthetic compositor witness",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                    Background=new SolidColorBrush(Color.FromRgb(105,125,145)),ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                    WindowStartupLocation=WindowStartupLocation.Manual,Width=360,Height=330};
                ShelfWindow? shelf=null;
                try{
                    var backdrop=new WindowInteropHelper(witness).EnsureHandle();
                    double scale=EdgeMonitor.Scale(backdrop);var area=EdgeMonitor.Primary().Work;
                    if(area.Width<440*scale||area.Height<420*scale)throw new InvalidOperationException("Insufficient bounded witness area");
                    var work=new Rect(area.Right-430*scale,area.Top+70*scale,360*scale,330*scale);
                    witness.Left=work.Left/scale;witness.Top=work.Top/scale;witness.Show();EdgeMonitor.Position(backdrop,work);
                    shelf=new ShelfWindow(new ShelfProfile(Path.Combine(profileDir,"shelf-v1.json")),null,prefs,work);
                    var files=new DataObject();files.SetData(DataFormats.FileDrop,new[]{a,b},false);
                    Check(label+" synthetic links populate actual list",shelf.Receive(files,DragDropEffects.Copy)==DragDropEffects.Copy&&shelf.Model.Items.Count==2);
                    shelf.Start();Pump(100);
                    Check(label+" native compact starts collapsed",!shelf.IsVisible&&shelf.Edge.Enabled&&!shelf.Edge.Expanded);
                    shelf.LineView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseEnterEvent});
                    Pump(430);
                    shelf.Edge.HoldKeyboard(); // no physical focus; keep the timed hover open for capture
                    Pump(330);DwmFlush();Pump(80);
                    var h=new WindowInteropHelper(shelf).Handle;var visual=(FrameworkElement)shelf.Content;
                    double translate=visual.RenderTransform is TranslateTransform shift?shift.X:0;
                    DwmGetWindowAttribute(h,38,out int back,4);
                    log.Add($"TRACE {label} actual effective motion={kit.Motion}, solid={kit.Solid}, native backdrop={back}, hwndOpacity={shelf.Opacity:F3}, contentOpacity={visual.Opacity:F3}, translation={translate:F3}, visible={shelf.IsVisible}");
                    Check(label+" real timer shows native compact HWND, without focus transfer",h!=0&&shelf.IsVisible&&shelf.Edge.Expanded&&!shelf.Edge.Full&&prior==GetForegroundWindow());
                    Check(label+" fully opaque and neutral offset after finite animation",Math.Abs(shelf.Opacity-1)<.01&&Math.Abs(visual.Opacity-1)<.01&&Math.Abs(translate)<.01);
                    if(motion)Check(label+" animations enabled on control machine",kit.Motion);
                    byte[] pixels=Capture(Path.Combine(dir,$"Live-{label}.png"),h,backdrop,out int width,out int height);
                    int ink=0,opaqueCount=0;int rowStart=(int)(33*scale);
                    var colors=new Dictionary<uint,int>();
                    for(int y=rowStart;y<height-5;y++)for(int x=(int)(8*scale);x<width-5;x++){
                        int i=(y*width+x)*4,max=Math.Max(pixels[i],Math.Max(pixels[i+1],pixels[i+2])),min=Math.Min(pixels[i],Math.Min(pixels[i+1],pixels[i+2]));
                        if(kit.Dark?min>215:max<95)ink++;
                        uint color=((uint)pixels[i+2]<<16)|((uint)pixels[i+1]<<8)|pixels[i];
                        colors[color]=colors.GetValueOrDefault(color)+1;opaqueCount++;
                    }
                    var dominant=colors.OrderByDescending(c=>c.Value).First();
                    var text=((SolidColorBrush)kit.Text).Color;
                    double bg= Lum(dominant.Key),fg=Lum(((uint)text.R<<16)|((uint)text.G<<8)|text.B);
                    double contrast=(Math.Max(bg,fg)+.05)/(Math.Min(bg,fg)+.05);
                    bool role=kit.Dark?bg is >.003 and <.22:bg>.25;
                    log.Add($"TRACE {label} real desktop client pixels {width}×{height}, contrasting row-ink={ink}, dominant=#{dominant.Key:X6} ({dominant.Value}/{opaqueCount}), contrast={contrast:F2}:1");
                    Check(label+" real composed pixels include legible row ink and theme background",ink>16&&dominant.Value>opaqueCount/5&&role&&contrast>=4.5);
                    settled[(theme,motion)]=(ink,bg,width,height);
                    // Native compact hit test / confirmation uses only the
                    // fixture's own WPF window and synthetic path list.
                    shelf.Model.Pin([a]);shelf.Refresh();Pump(80);
                    var reset=FindButton(visual,"Очистить полку");Point resetCenter=ButtonCenter(visual,reset);
                    Check(label+" native compact reset target is visible and hit-testable",Math.Abs(visual.ActualWidth-246)<1&&reset.IsEnabled&&Hits(visual,reset));
                    reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(80);
                    var cancel=FindButton(visual,"Отменить очистку");var confirm=FindButton(visual,"Подтвердить очистку всех ссылок");
                    Check(label+" confirmation stays on compact shelf without shifting the original target",(ButtonCenter(visual,cancel)-resetCenter).Length<1&&Hits(visual,cancel)&&Hits(visual,confirm)&&shelf.Model.Items.Count==2&&shelf.Model.Items[0].Pinned);
                    DwmFlush();Pump(80);Capture(Path.Combine(dir,$"Live-{label}-ClearConfirm.png"),h,backdrop,out _,out _);
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(40);
                    Check(label+" cancel retains both fixture entries including pin",shelf.Model.Items.Count==2&&shelf.Model.Items[0].Pinned);
                    FindButton(visual,"Очистить полку").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    FindButton(visual,"Подтвердить очистку всех ссылок").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(80);
                    Check(label+" confirmed clear leaves visible empty compact, disables reset and keeps edge preference",shelf.Model.Items.Count==0&&shelf.IsVisible&&shelf.Edge.Enabled&&shelf.Edge.Expanded&&!FindButton(visual,"Очистить полку").IsEnabled&&FindButton(visual,"Открыть полную полку").IsEnabled);
                    Check(label+" source files remain intact",File.ReadAllText(a)=="synthetic one"&&File.ReadAllText(b)=="synthetic two");
                }finally{shelf?.Close();witness.Close();}
            }
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                var animated=settled[(theme,true)];var still=settled[(theme,false)];
                Check($"{theme} animated and reduced-motion settled frames have the same size, background and row ink",
                    animated.Width==still.Width&&animated.Height==still.Height&&
                    Math.Abs(animated.BackgroundLuminance-still.BackgroundLuminance)<.025&&
                    Math.Abs(animated.Ink-still.Ink)<=Math.Max(8,still.Ink/20));
            }
        }catch(Exception e){log.Add("ERROR "+e.GetType().Name+": "+e.Message);all=false;}
        finally{
            log.Add("LIMIT: real visible WPF/DWM window under actual Windows compositor; synthetic witness and links only, routed hover not physical cursor movement; no real user shelf or files read.");
            log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(dir,"CompositionChecks.txt"),log);
        }
        return all?0:6;
    }
}
