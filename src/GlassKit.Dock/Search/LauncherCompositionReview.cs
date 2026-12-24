using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlassKit.Design;

namespace GlassKit.Dock.Search;

sealed partial class LauncherWindow
{
    internal static int ReviewSearchComposition(string output)=>LauncherCompositionProbe.Run(output);

    // Explicit, nonactivating synthetic HWND witness. Never invoke Toggle,
    // Coordinator.Start/Find, real search, user profile, or global input.
    static class LauncherCompositionProbe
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
        r.L-=12;r.T-=12;r.R+=12;r.B+=12;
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
        var app=new System.Windows.Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var log=new List<string>();bool all=true;
        void Check(string name,bool valid){log.Add((valid?"PASS ":"FAIL ")+name);all&=valid;}
        static double Linear(double c){c/=255;return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);}
        static double Lum(byte r,byte g,byte b)=>.2126*Linear(r)+.7152*Linear(g)+.0722*Linear(b);
        try{
            var screen=Monitors().First();var area=screen.Area;double scale=screen.Scale;
            if(area.Width<800*scale||area.Height<470*scale)throw new InvalidOperationException("Insufficient owned witness space");
            // Right interior, not the taskbar, no interaction with unrelated windows.
            int wx=area.R-(int)Math.Round(780*scale),wy=area.T+(int)Math.Round(64*scale),ww=(int)Math.Round(760*scale),wh=(int)Math.Round(400*scale);
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                string label=theme==Theme.Dark?"Twilight":"Pearl";
                var prior=GetForegroundWindow();
                var witness=new Window{Title="Glass Launcher synthetic visual witness",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                    Background=new LinearGradientBrush(Color.FromRgb(161,170,194),Color.FromRgb(217,180,158),28),ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                    WindowStartupLocation=WindowStartupLocation.Manual,Width=760,Height=400,Left=wx/scale,Top=wy/scale};
                LauncherWindow? w=null;
                try{
                    nint bg=new WindowInteropHelper(witness).EnsureHandle();witness.Show();
                    if(!SetWindowPos(bg,0,wx,wy,ww,wh,0x14))throw new IOException("Witness position failed");
                    w=new LauncherWindow(_=>throw new InvalidOperationException("No launch in fixture"),false,_=>null){ShowActivated=false,ShowInTaskbar=false,Topmost=true};
                    w.kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);w.prefs=new LauncherOptions{History=false};
                    w.handle=new WindowInteropHelper(w).EnsureHandle();w.BuildSearchSurface();w.Width=664;w.Height=w.goal=CompactHeight;
                    w.opened=true;w.Display([],"");
                    int x=wx+(int)Math.Round(48*scale),y=wy+(int)Math.Round(32*scale);
                    if(!SetWindowPos(w.handle,0,x,y,(int)Math.Round(664*scale),(int)Math.Round(CompactHeight*scale),0x14))throw new IOException("Launcher position failed");
                    w.Show();SetWindowPos(w.handle,0,x,y,(int)Math.Round(664*scale),(int)Math.Round(CompactHeight*scale),0x14);
                    Pump(160);DwmFlush();Pump(100);
                    Check(label+" actual visible Launcher native HWND is 664 × 62 DIP without focus transfer",w.IsVisible&&Math.Abs(w.frame.ActualWidth-664)<2&&Math.Abs(w.frame.ActualHeight-CompactHeight)<2&&prior==GetForegroundWindow());
                    Check(label+" exactly one native perimeter, no mismatched inner WPF corner",w.frame.CornerRadius.TopLeft==0&&(!w.kit.Solid?w.frame.BorderThickness==new Thickness(0):true));
                    DwmGetWindowAttribute(w.handle,38,out int backdrop,4);
                    var alpha=(w.frame.Background as SolidColorBrush)?.Color.A;
                    log.Add($"TRACE {label} native DWM backdrop={backdrop}, solid={w.kit.Solid}, filmAlpha={alpha}, DPI={scale*96:F0}");
                    byte[] pixels=Capture(Path.Combine(dir,$"Live-Launcher-{label}-Empty.png"),w.handle,bg,out int width,out int height);
                    // Read a neutral empty portion of the actual composed search bar.
                    int index=((height/2)*width+width/2)*4;
                    var fg=((SolidColorBrush)w.kit.Secondary).Color;
                    double bgl=Lum(pixels[index+2],pixels[index+1],pixels[index]);double fgl=Lum(fg.R,fg.G,fg.B);
                    double contrast=(Math.Max(bgl,fgl)+.05)/(Math.Min(bgl,fgl)+.05);
                    log.Add($"TRACE {label} native empty bar center RGB=#{pixels[index+2]:X2}{pixels[index+1]:X2}{pixels[index]:X2}, placeholder contrast={contrast:F2}:1");
                    Check(label+" native composed search field has readable placeholder contrast",contrast>=4.5);
                    w.opened=false;w.query.Text="настройки";w.UpdateQueryChrome();w.opened=true;
                    Hit[] hits=[new("settings","Настройки экрана","Системные параметры","display","\uE713"),new("glass","Glass Control Center","Быстрые настройки","control","\uE713"),new("math","2 + 2 = 4","Калькулятор","4","\uE8EF")];
                    w.Display(hits,"");Pump(180);DwmFlush();Pump(80);
                    Check(label+" real expanded native shell retains width and exact synthetic result order",w.IsVisible&&Math.Abs(w.frame.ActualWidth-664)<2&&Math.Abs(w.frame.ActualHeight-w.goal)<2&&w.hits.SequenceEqual(hits)&&prior==GetForegroundWindow());
                    Capture(Path.Combine(dir,$"Live-Launcher-{label}-Results.png"),w.handle,bg,out _,out _);
                    w.opened=false;w.query.Clear();w.UpdateQueryChrome();w.opened=true;w.Display([],"");Pump(100);DwmFlush();
                    Check(label+" native clear returns to 62-DIP single line without focus change",w.IsVisible&&Math.Abs(w.frame.ActualHeight-CompactHeight)<2&&prior==GetForegroundWindow());
                }finally{if(w!=null){w.opened=false;w.Close();}witness.Close();}
            }
        }catch(Exception e){log.Add("ERROR "+e);all=false;}
        log.Add("LIMIT: actual WPF/DWM native window, deliberately synthetic provider-free data and owned witness crop; no real user input, installed instance, or search provider.");
        log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(dir,"LauncherCompositionChecks.txt"),log);return all?0:6;
    }
    }
}
