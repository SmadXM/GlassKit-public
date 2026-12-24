using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassKit.DesignGallery;

partial class Studio
{
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern int SHDefExtractIconW(string file,int index,uint flags,out nint large,nint small,uint size);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(nint icon);
    static readonly Dictionary<string,BitmapSource> icons=new();

    static BitmapSource? AppIcon(string path)
    {
        if(icons.TryGetValue(path,out var saved))return saved;
        if(!File.Exists(path) || SHDefExtractIconW(path,0,0,out var icon,0,64)!=0 || icon==0)return null;
        try
        {
            var source=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();icons[path]=source;return source;
        }
        finally{DestroyIcon(icon);}
    }

    Grid Dock()
    {
        var pf=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var x86=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        (string name,string path)[] apps=[
            (T("Проводник","Explorer"),win+"/explorer.exe"),("Firefox",pf+"/Mozilla Firefox/firefox.exe"),
            ("MusicBee",x86+"/MusicBee/MusicBee.exe"),("Word",pf+"/Microsoft Office/root/Office16/WINWORD.EXE"),
            ("Chrome",pf+"/Google/Chrome/Application/chrome.exe"),("WinSCP",x86+"/WinSCP/WinSCP.exe"),
            ("WinMerge",pf+"/WinMerge/WinMergeU.exe"),("Edge",x86+"/Microsoft/Edge/Application/msedge.exe")];
        var names=L("Два окна|Активно|Запущено|Закреплено|Закреплено|Группа|Группа|Группа",
            "Two windows|Active|Running|Pinned|Pinned|Group|Group|Group");
        var line=new StackPanel { Orientation=Orientation.Horizontal,Height=52 };
        var group=new StackPanel { Orientation=Orientation.Horizontal,ClipToBounds=true };
        var scales=new List<ScaleTransform>();
        int pinned=0;
        for(int i=0;i<apps.Length;i++)
        {
            var image=AppIcon(apps[i].path);
            if(image==null)continue;
            var scale=new ScaleTransform();
            scales.Add(scale);
            if(i==2)DockScale=scale;
            var img=new Image { Source=image,Width=38,Height=38,RenderTransform=scale,RenderTransformOrigin=new Point(.5,.82) };
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            var marks=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Height=4};
            if(i<3)for(int j=0;j<(i==0?2:1);j++)marks.Children.Add(new Border { Width=i==1?13:4,
                Height=4,Background=i==1?K.Accent:K.Secondary,CornerRadius=new CornerRadius(2),Margin=new Thickness(1,0,1,0) });
            var label=apps[i].name+" · "+names[i];
            var slot=K.Button(label,null,"Icon",52,Stack(Gap(5),img,Gap(4),marks));
            slot.Width=54;slot.ToolTip=K.Tip(label);
            void Zoom(double s){K.Tween(scale,ScaleTransform.ScaleXProperty,s,190);K.Tween(scale,ScaleTransform.ScaleYProperty,s,190);}
            slot.MouseEnter+=(_,_)=>Zoom(1.18);slot.MouseLeave+=(_,_)=>Zoom(1);
            if(i<5){line.Children.Add(slot);pinned++;}else group.Children.Add(slot);
        }
        var separator=new Border {Width=1,Height=30,Margin=new Thickness(7,0,7,0),Background=K.Edge};
        var pack=Row((15,separator),(-1,group));
        pack.ClipToBounds=true;
        line.Children.Add(pack);
        double extension=group.Children.Count==0?0:group.Children.Count*54+15;
        var surface=K.GlassSurface(line,54*pinned+24+extension,26,10);
        void Size(double v)
        {
            pack.Width=extension*v;
            pack.Opacity=v;
            for(int i=0;i<group.Children.Count;i++)
                group.Children[i].Opacity=Smooth((pack.Width-15-54*i-48)/6);
            surface.Width=54*pinned+24+extension*v;
        }
        Size(State==2?0:1);
        if(State==1 && scales.Count>1)scales[1].ScaleX=scales[1].ScaleY=1.18;
        duration=4.8;
        timeline=t=>{
            Size(Smooth((t-.45)/.45)-Smooth((t-3.85)/.38)+Smooth((t-4.35)/.42));
            for(int i=0;i<scales.Count;i++){
                double focus=Math.Max(0,1-Math.Abs((t-1.1)*2.8-i)/1.28);
                scales[i].ScaleX=scales[i].ScaleY=1+.18*Smooth(focus)*Smooth((t-.9)/.22);
            }
        };
        return surface;
    }
}
