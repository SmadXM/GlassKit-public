using GlassKit.Core;
using GlassKit.Design;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassKit.Workspace;

/// <summary>Visual-only fixture. Neither Window, Windows, OverviewWindow, OverviewNative nor a real HWND is constructed.</summary>
internal static class OverviewVisualReview
{
    sealed record Sample(int Id,string App,string Caption,bool Minimized=false);
    static readonly Sample[] Samples=
    [
        new(1001,"Code.exe","ТЕСТ · Редактор кода"),
        new(1002,"Explorer.exe","ТЕСТ · Файлы проекта"),
        new(1003,"Browser.exe","ТЕСТ · Документация"),
        new(1004,"Notes.exe","ТЕСТ · План на неделю"),
        new(1005,"Blender.exe","ТЕСТ · Сцена"),
        new(1006,"Terminal.exe","ТЕСТ · Терминал"),
        new(1007,"Chat.exe","ТЕСТ · Команда проекта"),
        new(1008,"Music.exe","ТЕСТ · Плеер",true)
    ];
    // These are invented identifiers, not HWNDs. The fake deliberately refuses every preview.
    sealed class UnavailablePreview:IOverviewThumbnailApi
    {
        internal readonly HashSet<int> Attempts=[];
        public bool Register(nint dest,nint source,out nint value)
        {
            value=0;
            if(dest!=1||source<1001||source>1008)throw new InvalidOperationException("Not a synthetic fixture identity.");
            Attempts.Add((int)source);return false;
        }
        public bool Size(nint handle,out int width,out int height)=>throw new InvalidOperationException("No fake relation exists.");
        public bool Update(nint handle,OverviewRect rect)=>throw new InvalidOperationException("No fake relation exists.");
        public void Release(nint handle)=>throw new InvalidOperationException("No fake relation exists.");
    }

    internal static int Run(string directory)
    {
        string run=Path.GetFullPath(Path.Combine(directory,"overview-visual-"+Guid.NewGuid().ToString("N")));
        if(run.Length>1024||run.Length<3||!char.IsAsciiLetter(run[0])||run[1]!=':'||run[2]!='\\'||
            new DriveInfo(run[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable))return 2;
        Directory.CreateDirectory(run);var report=new List<string>();bool ok=true;
        void Check(string name,bool value){report.Add((value?"PASS ":"FAIL ")+name);ok&=value;}
        var app=Program.App(); // resources and offscreen visual tree only; no Window.Show, dispatcher loop, capture or input.
        try
        {
            Check("Eight fixed known, unique synthetic identities only",Samples.Length==8&&Samples.Select(x=>x.Id).Distinct().Count()==8);
            foreach(var theme in new[]{Theme.Light,Theme.Dark})
            {
                var kit=new Kit(theme,Effects.Balanced,Material.Hybrid,false,style:GlassStyle.Liquid);
                var frame=OverviewPresentation.Build(kit,()=>{},()=>{});
                frame.Previews.IsChecked=false;
                frame.Count.Text=$"ТЕСТОВЫЕ ДАННЫЕ · Окон: {Samples.Length}";
                frame.Status.Text="ФИКСТУР · предпросмотр DWM не выполнялся · показаны только тестовые карточки";
                var fake=new UnavailablePreview();var faces=new List<OverviewPresentation.CardFace>();
                foreach(var sample in Samples)
                {
                    using var lease=new OverviewThumbnail(fake);
                    bool preview=lease.Present(1,(nint)sample.Id,new(0,0,300,150),!sample.Minimized);
                    Check($"{theme}: synthetic preview unavailable for {sample.Id}",!preview&&!lease.Active);
                    var face=OverviewPresentation.Card(kit,sample.App,sample.Caption,sample.Minimized);
                    faces.Add(face);frame.Grid.Children.Add(face.Button);
                }
                Check($"{theme}: known fake attempted normal samples only",fake.Attempts.SetEquals(Samples.Where(x=>!x.Minimized).Select(x=>x.Id)));
                var sheet=OverviewPolicy.Center(new(0,0,3440,1440),1);
                var size=new System.Windows.Size(sheet.W,sheet.H);
                OverviewPresentation.ApplyMetrics(frame.Grid,faces,OverviewPolicy.Metrics(OverviewPolicy.MaxContentDip-60,faces.Count));
                frame.Root.Measure(size);frame.Root.Arrange(new System.Windows.Rect(size));frame.Root.UpdateLayout();
                // Resolve actual viewport after scrollbar/layout, using the same balanced metrics as production.
                for(int pass=0;pass<2;pass++){
                    OverviewPresentation.ApplyMetrics(frame.Grid,faces,OverviewPolicy.Metrics(frame.Scroll.ViewportWidth>0?frame.Scroll.ViewportWidth:OverviewPolicy.MaxContentDip-100,faces.Count));
                    frame.Root.Measure(size);frame.Root.Arrange(new System.Windows.Rect(size));frame.Root.UpdateLayout();
                }
                Check($"{theme}: production layout has 8 actual card trees, capped central width and valid columns",
                    frame.Grid.Children.Count==8&&frame.Grid.Columns==4&&
                    frame.Root.ActualWidth is >0 and <=OverviewPolicy.MaxContentDip&&
                    faces.All(x=>x.Button.ActualWidth>0&&x.Button.ActualHeight>0&&x.Preview.ActualWidth>0&&x.Preview.ActualHeight>0&&!x.Preview.IsHitTestVisible));
                Check($"{theme}: actual card bounds do not overlap and fit within root",Fits(frame.Root,faces));
                var top=faces[0].Button.TranslatePoint(new System.Windows.Point(0,0),frame.Grid).Y;
                var next=faces[4].Button.TranslatePoint(new System.Windows.Point(0,0),frame.Grid).Y;
                Check($"{theme}: actual cards packed at top with 12 DIP between two balanced rows",top is >=0 and <=7&&Math.Abs(next-top-faces[0].Button.ActualHeight-12)<=1);
                var wide=Draw(frame.Root,kit,sheet,3440,1440,true);
                var crop=Draw(frame.Root,kit,new(0,0,sheet.W,sheet.H),sheet.W,sheet.H,false);
                string name=theme.ToString();
                string wideFile=Path.Combine(run,$"Overview-VISUAL-FIXTURE-{name}-3440x1440.png");
                string cropFile=Path.Combine(run,$"Overview-VISUAL-FIXTURE-{name}-UI-{sheet.W}x{sheet.H}.png");
                Save(wide,wideFile);Save(crop,cropFile);
                Check($"{theme}: actual shared WPF tree rendered to wide and readable crop",wide.PixelWidth==3440&&wide.PixelHeight==1440&&
                    crop.PixelWidth==sheet.W&&crop.PixelHeight==sheet.H&&new FileInfo(wideFile).Length>2000&&new FileInfo(cropFile).Length>2000);
            }
            report.Add("VISUAL ONLY: all titles and identities synthetic, fake preview always unavailable. No native desktop enumeration, DWM registration, HWND focus, screenshot of desktop or application launch. Actual DWM thumbnails, keyboard/mouse actions, real DPI and physical monitor acceptance remain NT.");
        }
        catch(Exception e){Check("unexpected visual fixture failure: "+e.GetType().Name+" · "+e.Message,false);}
        finally{app.Shutdown();}
        report.Add(ok?"RESULT PASS_VISUAL_ONLY":"RESULT FAIL_VISUAL_ONLY");
        File.WriteAllLines(Path.Combine(run,"review.txt"),report);return ok?0:1;
    }

    static bool Fits(FrameworkElement root,List<OverviewPresentation.CardFace> cards)
    {
        var rectangles=cards.Select(x=>new System.Windows.Rect(x.Button.TranslatePoint(new System.Windows.Point(0,0),root),
            new System.Windows.Size(x.Button.ActualWidth,x.Button.ActualHeight))).ToArray();
        if(rectangles.Any(r=>r.Width<=0||r.Height<=0||r.Left<-1||r.Right>root.ActualWidth+1))return false;
        for(int i=0;i<rectangles.Length;i++)for(int j=i+1;j<rectangles.Length;j++)
        {
            var overlap=System.Windows.Rect.Intersect(rectangles[i],rectangles[j]);
            if(!overlap.IsEmpty&&overlap.Width>1&&overlap.Height>1)return false;
        }
        return true;
    }

    static RenderTargetBitmap Draw(FrameworkElement root,Kit kit,OverviewRect sheet,int width,int height,bool wide)
    {
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())
        {
            dc.DrawRectangle(kit.Inset,null,new System.Windows.Rect(0,0,width,height));
            var rect=new System.Windows.Rect(sheet.L,sheet.T,sheet.W,sheet.H);
            dc.DrawRoundedRectangle(kit.Raised,new Pen(kit.Edge,1),rect,12,12);
            var w=root.ActualWidth;var h=root.ActualHeight;
            dc.DrawRectangle(new VisualBrush(root){Stretch=Stretch.Fill},null,
                new System.Windows.Rect(sheet.L+(sheet.W-w)/2,sheet.T+(sheet.H-h)/2,w,h));
            if(wide)
            {
                var label=new FormattedText("GLASS OVERVIEW · ВИЗУАЛЬНЫЙ ФИКСТУР • DWM НЕ ВЫПОЛНЯЛСЯ",
                    CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface(kit.Font,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),21,kit.Text,1);
                dc.DrawText(label,new System.Windows.Point(42,36));
            }
        }
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);image.Render(drawing);return image;
    }
    static void Save(BitmapSource bitmap,string file)
    {
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write);encoder.Save(output);
    }
}
