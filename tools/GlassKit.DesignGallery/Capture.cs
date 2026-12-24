namespace GlassKit.DesignGallery;

partial class Studio
{
    static void Save(FrameworkElement element,double scale,string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth*scale),
            (int)Math.Ceiling(element.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Root,path+".png"));
        encoder.Save(file);
    }

    async Task Export()
    {
        Animate=false;
        string folder="021/scenes/";
        async Task<Grid> Draw(int page,int state,string name,int width,int height,double scale=1.5)
        {
            Page=page;State=state;
            var stage=Scene(false);
            stage.Width=width;stage.Height=height;
            window.Content=new Viewbox {Child=stage,StretchDirection=StretchDirection.DownOnly};
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
            Save(stage,scale,folder+name);
            return stage;
        }
        await Draw(6,0,"Materials",960,720,1.25);
        await Draw(0,0,"Audio",520,352,2);
        await Draw(0,1,"AudioExpanded",520,420,2);
        await Draw(0,2,"Long",520,420);
        await Draw(1,0,"Dock",660,254,2);
        await Draw(1,1,"DockHover",660,254);
        await Draw(1,2,"Pinned",660,254);
        await Draw(2,2,"Island",530,270,2);
        await Draw(2,0,"Music",530,270);
        await Draw(3,0,"Drop",520,390,2);
        await Draw(3,1,"Collapsed",520,280);
        await Draw(3,2,"Drag",520,322);
        await Draw(3,3,"Added",520,420);
        await Draw(4,0,"Hub",948,640,1.25);
        await Draw(4,1,"Modules",948,640,1.25);
        await Draw(4,2,"Appearance",948,640,1.25);
        Theme=Theme.Light;Wall=0;
        await Draw(0,1,"Light",520,420);
        Wall=4;Theme=Theme.Dark;
        await Draw(0,1,"Plain",520,420);
        Wall=3;
        await Draw(0,1,"Photo",520,420);
        Wall=1;English=true;Theme=Theme.Light;
        await Draw(4,0,"HubEN",948,640,1.25);
        await Draw(4,2,"AppearanceEN",948,640,1.25);
        await Draw(0,1,"AudioEN",520,420);
        English=false;Theme=Theme.Dark;Wall=2;
        if(!args.Contains("--frames"))return;
        foreach(int page in new[]{1,2})
        {
            string key=page==1?"Dock":"Island";
            var stage=await Draw(page,0,key+"Motion",720,360,1);
            string dir=Path.GetFullPath("artifacts/021/"+key);
            Directory.CreateDirectory(dir);
            for(int i=0;i<Math.Round(duration*30);i++)
            {
                timeline!(i/30d);
                stage.UpdateLayout();
                Save(stage,1.5,Path.Combine(dir,i.ToString("D4")));
            }
        }
    }
}
