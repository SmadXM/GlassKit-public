using GlassKit.Core;
using FileAttributes=System.IO.FileAttributes;
using System.Windows.Automation;
using System.Windows.Controls;
using GlassKit.Design;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Storage;

namespace GlassKit.Look;
internal static class Review
{
    // Fixtures are generated in a new directory. No search of existing files, monitor capture,
    // shell launch, global registration, runtime player or clipboard access.
    public static async Task<int> Run(string dir)
    {
        string run=Path.GetFullPath(Path.Combine(dir,"look-"+Guid.NewGuid().ToString("N")));
        using var root=LocalFile.NewReviewRoot(run);
        var report=new List<string>();bool ok=true;
        void Check(string desc,bool value){report.Add((value?"PASS ":"FAIL ")+desc);ok&=value;}
        string At(string name)=>Path.Combine(run,name);
        try{
            string cs=At("пример файла.cs"),utf16=At("текст.txt"),big=At("long.txt");
            await File.WriteAllTextAsync(cs,"// Привет, Glass Look");
            await File.WriteAllTextAsync(utf16,"Строка UTF-16",Encoding.Unicode);
            await File.WriteAllTextAsync(big,new string('X',Preview.TextLimit-1)+"яй");
            var r=await Preview.Load(cs);Check("UTF-8 Cyrillic code and spaces",r.Kind=="text"&&r.Text=="// Привет, Glass Look");
            Check("UTF-16 with BOM",(await Preview.Load(utf16)).Text=="Строка UTF-16");
            r=await Preview.Load(big);Check("bounded text, split UTF-8 codepoint",r.Kind=="text"&&r.Text!.Length==Preview.TextLimit-1&&r.Note.Contains("64"));
            string binary=At("bad.txt");await File.WriteAllBytesAsync(binary,[0x41,0,0x42]);Check("binary disguised as text",(await Preview.Load(binary)).Kind=="fallback");
            byte[] pattern=new byte[480*270*4];
            for(int y=0;y<270;y++)for(int x=0;x<480;x++){
                int i=(y*480+x)*4;bool sun=(x-358)*(x-358)+(y-82)*(y-82)<37*37;
                double z=y/270d;bool hill1=y>160+33*Math.Sin(x*.011+.4),hill2=y>210+26*Math.Sin(x*.014-1);
                (pattern[i+2],pattern[i+1],pattern[i])=hill2?((byte)30,(byte)70,(byte)76):hill1?((byte)52,(byte)105,(byte)111):
                    sun?((byte)252,(byte)208,(byte)142):((byte)(49+z*154),(byte)(88+z*67),(byte)(132+z*35));
                pattern[i+3]=255;
            }
            var bmp=BitmapSource.Create(480,270,96,96,PixelFormats.Bgra32,null,pattern,480*4);bmp.Freeze();
            string png=At("Горы 01.png"),jpeg=At("Горы 02.jpg");
            SaveBitmap(png,bmp,new PngBitmapEncoder());SaveBitmap(jpeg,bmp,new JpegBitmapEncoder());
            var image=await Preview.Load(png);Check("PNG raster",image.Kind=="image"&&image.Image is {PixelWidth:480,PixelHeight:270});
            Check("JPEG raster",(await Preview.Load(jpeg)).Image is {PixelWidth:480,PixelHeight:270});
            string pdf=At("two pages.pdf");await File.WriteAllBytesAsync(pdf,PdfFixture());
            var p1=await Preview.Load(pdf);var p2=await Preview.Load(pdf,1);
            Check("PDF first of two",p1.Kind=="pdf"&&p1.Pages==2&&p1.Page==0&&p1.Image!=null);
            Check("PDF second distinct raster",p2.Kind=="pdf"&&p2.Pages==2&&p2.Page==1&&p1.Image!=null&&p2.Image!=null&&FirstPixel(p1.Image)!=FirstPixel(p2.Image));
            Check("PDF last-page clamp",(await Preview.Load(pdf,90)).Page==1);
            var window=new LookWindow(pdf,null,null,new SharedLook(Theme.Dark,Effects.Eco,false));
            await window.StartPage(0);
            IEnumerable<DependencyObject> Tree(DependencyObject o){
                yield return o;foreach(var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
                    foreach(var nested in Tree(child))yield return nested;
            }
            Button Btn(string label)=>Tree(window).OfType<Button>().Single(b=>AutomationProperties.GetName(b)==label);
            var next=Btn("Следующая страница");var prev=Btn("Предыдущая страница");
            bool firstDisabled=!prev.IsEnabled&&next.IsEnabled;
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await window.CurrentLoad;
            bool second=!next.IsEnabled&&prev.IsEnabled&&Tree(window).OfType<TextBlock>().Any(x=>x.Text=="Страница 2 из 2");
            prev.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await window.CurrentLoad;
            Check("production WPF PDF buttons turn page and disable at bounds (offscreen)",firstDisabled&&second&&!prev.IsEnabled&&next.IsEnabled);
            bool closed=false;window.Closed+=(_,_)=>closed=true;
            var inflight=window.StartPage(1);Btn("Закрыть").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await inflight;Check("production Close button during outstanding preview (offscreen)",closed);
            string badPdf=At("broken.pdf");await File.WriteAllTextAsync(badPdf,"%PDF-1.6\ntruncated");
            Check("corrupt PDF fallback",(await Preview.Load(badPdf)).Kind=="fallback");
            try{
                var mp4=At("solid video.mp4");
                var folder=await StorageFolder.GetFolderFromPathAsync(run);var file=await folder.CreateFileAsync(Path.GetFileName(mp4),CreationCollisionOption.FailIfExists);
                var comp=new MediaComposition();comp.Clips.Add(MediaClip.CreateFromColor(Windows.UI.Color.FromArgb(255,40,120,190),TimeSpan.FromSeconds(1.2)));
                var profile=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Qvga);profile.Video.Width=160;profile.Video.Height=96;
                var encoded=await comp.RenderToFileAsync(file,MediaTrimmingPreference.Fast,profile);comp.Clips.Clear();
                if(encoded!=Windows.Media.Transcoding.TranscodeFailureReason.None)throw new IOException(encoded.ToString());
                var vid=await Preview.Load(mp4);
                Check("MP4 native poster, no playback ("+vid.Kind+": "+vid.Note+")",vid.Kind=="video"&&vid.Image is {PixelWidth:>0,PixelHeight:>0});
            }catch(Exception e){Check("MP4 fixture/codec unavailable: "+e.GetType().Name,false);}
            string badMp4=At("unrecognized.mp4");await File.WriteAllBytesAsync(badMp4,new byte[20]);
            Check("invalid MP4 fallback",(await Preview.Load(badMp4)).Kind=="fallback");
            string exe=At("unused.exe");await File.WriteAllTextAsync(exe,"Not executable; synthetic fixture.");
            string off=At("offline.txt");await File.WriteAllTextAsync(off,"fixture");File.SetAttributes(off,FileAttributes.Offline);
            try{Check("offline attribute rejected before reading",(await Preview.Load(off)).Kind=="fallback");}finally{File.SetAttributes(off,FileAttributes.Normal);}
            var real=Directory.CreateDirectory(At("real"));await File.WriteAllTextAsync(Path.Combine(real.FullName,"child.txt"),"fixture");
            string alias=At("fixture-link");
            try{var link=Directory.CreateSymbolicLink(alias,real.FullName);
                try{Check("parent directory symlink rejected",(await Preview.Load(Path.Combine(alias,"child.txt"))).Kind=="fallback");}
                finally{link.Delete();}
            }catch(UnauthorizedAccessException){report.Add("SKIP creation of test directory symlink not permitted");}
            catch(IOException e) when((e.HResult&65535)==1314){report.Add("SKIP creation of test directory symlink not permitted");}
            Check("unknown/executable is never opened",(await Preview.Load(exe)).Kind=="fallback");
            Check("missing supported file",(await Preview.Load(At("missing.txt"))).Kind=="fallback");
            Check("relative, UNC, ADS and device names fail before I/O",
                new[]{@"test.png",@"\\example.invalid\test\a.txt",@"\\?\C:\a.txt",@"C:\a.txt:other",@"C:\NUL.txt",@"C:\..\a.txt"}.All(p=>{
                    try{LocalFile.Normal(p);return false;}catch(NotSupportedException){return true;}}));
            using(var lockTest=new FileStream(png,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Check("image handle released",lockTest.Length>0);
            using(var lockPdf=new FileStream(pdf,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Check("PDF handle released",lockPdf.Length>0);
            var view=new LookView(new Kit(Theme.Dark,Effects.Glass,Material.Hybrid,false),Path.GetFileName(png),()=>{},_=>{});
            view.Display(image);view.Measure(new Size(820,560));view.Arrange(new Rect(0,0,820,560));view.UpdateLayout();
            var shot=new RenderTargetBitmap(820,560,96,96,PixelFormats.Pbgra32);shot.Render(view);
            SaveBitmap(At("GlassLook.png"),shot,new PngBitmapEncoder());
            Check("offscreen WPF visual 820x560 (not DWM)",new FileInfo(At("GlassLook.png")).Length>1000);
        }catch(Exception e){Check("unexpected "+e.GetType().Name+" "+e.Message,false);}
        report.Add(ok?"RESULT PASS":"RESULT FAIL");
        await File.WriteAllLinesAsync(At("review.txt"),report);return ok?0:1;
    }
    static int FirstPixel(BitmapSource b){
        var rgba=new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0);
        byte[] bytes=new byte[4];rgba.CopyPixels(new Int32Rect(rgba.PixelWidth/2,rgba.PixelHeight/2,1,1),bytes,4,0);return BitConverter.ToInt32(bytes);
    }
    static void SaveBitmap(string path,BitmapSource src,BitmapEncoder enc){enc.Frames.Add(BitmapFrame.Create(src));using var fs=new FileStream(path,FileMode.CreateNew,FileAccess.Write);enc.Save(fs);}
    static byte[] PdfFixture(){
        var bodies=new List<string>{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Count 2 /Kids [3 0 R 4 0 R] >>"};
        foreach(int i in new[]{5,6})bodies.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 180 120] /Resources << >> /Contents {i} 0 R >>");
        foreach(string c in new[]{"0.1 0.6 0.8","0.8 0.3 0.2"}){
            string body=c+" rg 0 0 180 120 re f\n";bodies.Add($"<< /Length {body.Length} >>\nstream\n{body}endstream");
        }
        var doc=new StringBuilder("%PDF-1.4\n");var offsets=new List<int>{0};
        for(int i=0;i<bodies.Count;i++){offsets.Add(doc.Length);doc.Append($"{i+1} 0 obj\n{bodies[i]}\nendobj\n");}
        int start=doc.Length;doc.Append($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");foreach(int offset in offsets.Skip(1))doc.Append($"{offset:D10} 00000 n \n");
        doc.Append($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");return Encoding.ASCII.GetBytes(doc.ToString());
    }
}