using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace GlassKit.Look;

internal sealed class LookView : Border
{
    readonly Kit kit;
    readonly Border viewer;
    readonly TextBlock note, filename;
    readonly Button back,forward;
    public FrameworkElement DragHandle {get;}
    public LookView(Kit k,string name,Action close,Action<int> turn)
    {
        kit=k;BorderThickness=new(k.Contrast?1:0);CornerRadius=new(12);BorderBrush=k.Edge;Background=k.Raised;Padding=new(20,16,20,14);
        var main=new Grid();main.RowDefinitions.Add(new(){Height=GridLength.Auto});
        main.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});main.RowDefinitions.Add(new(){Height=GridLength.Auto});Child=main;
        filename=k.Label(name,23,k.Text,600);filename.ToolTip=k.Tip(name);
        var title=Kit.Stack(k.Label("Glass Look",12,k.Secondary,550),Kit.Gap(3),filename);
        DragHandle=title;
        var end=k.Button("Закрыть",close,"Ghost",34,k.Label("Закрыть",13,k.Text,550));
        var header=Kit.Row((0,title),(16,Kit.Gap(1)),(-1,end));header.Margin=new(0,0,0,14);main.Children.Add(header);
        viewer=new Border{Background=k.ContentPlate,BorderBrush=k.Edge,CornerRadius=new(10),BorderThickness=new(k.Contrast?1:0),
            Padding=new(10),ClipToBounds=true};Grid.SetRow(viewer,1);main.Children.Add(viewer);
        note=k.Label("",12,k.Secondary,480);back=k.Button("Предыдущая страница",()=>turn(-1),"Secondary",32,k.Label("‹ Назад",12));
        forward=k.Button("Следующая страница",()=>turn(1),"Secondary",32,k.Label("Вперёд ›",12));
        var nav=new StackPanel{Orientation=Orientation.Horizontal};nav.Children.Add(back);forward.Margin=new(6,0,0,0);nav.Children.Add(forward);
        var footer=Kit.Row((0,note),(8,Kit.Gap(1)),(-1,nav));footer.Margin=new(0,12,0,0);Grid.SetRow(footer,2);main.Children.Add(footer);
        Display(new Result("loading","Читаем локальный файл…"));
    }
    public void Display(Result r)
    {
        bool paging=r.Kind=="pdf"&&r.Pages>1;back.Visibility=forward.Visibility=paging?Visibility.Visible:Visibility.Collapsed;
        back.IsEnabled=paging&&r.Page>0;forward.IsEnabled=paging&&r.Page+1<r.Pages;
        note.Text=r.Kind=="fallback"?"Файл не изменён и не запущен":r.Note;
        if(r.Image is {} bitmap){
            viewer.Child=new Image{Source=bitmap,Stretch=Stretch.Uniform,SnapsToDevicePixels=true};
        }else if(r.Kind=="text"){
            viewer.Child=new TextBox{Text=r.Text??"",FontFamily=new("Cascadia Mono, Consolas"),FontSize=14,
                Foreground=kit.Text,Background=Brushes.Transparent,BorderThickness=new(0),IsReadOnly=true,
                IsReadOnlyCaretVisible=false,IsUndoEnabled=false,TextWrapping=TextWrapping.NoWrap,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        }else{
            var label=kit.Label(r.Kind=="loading"?"Открываем просмотр":"Нет предпросмотра",22,kit.Text,600);
            var reason=kit.Label(r.Note,14,kit.Secondary);reason.TextWrapping=TextWrapping.Wrap;reason.TextTrimming=TextTrimming.None;
            var panel=Kit.Stack(label,Kit.Gap(8),reason);panel.HorizontalAlignment=HorizontalAlignment.Center;panel.VerticalAlignment=VerticalAlignment.Center;
            viewer.Child=panel;
        }
    }
}
internal sealed class LookWindow : Window
{
    readonly string file;readonly int? anchorX,anchorY;readonly Kit kit;readonly LookView view;
    CancellationTokenSource? active;int index,pages;long generation;
    [StructLayout(LayoutKind.Sequential)] struct Pt {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {public int Size;public Rect Full,Work;public int Flags;}
    [DllImport("user32")] static extern nint MonitorFromPoint(Pt p,int f);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint hwnd,int f);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("shcore")] static extern int GetDpiForMonitor(nint monitor,int kind,out uint x,out uint y);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,uint flags);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int key,in int value,int size);
    internal Task CurrentLoad {get; private set;}=Task.CompletedTask;
    internal Task StartPage(int n)=>CurrentLoad=ShowPage(n);
    public LookWindow(string file,int? x,int? y,SharedLook? appearance=null){
        this.file=file;anchorX=x;anchorY=y;string name;try{name=Path.GetFileName(file);}catch(ArgumentException){name="Файл";}
        if(string.IsNullOrEmpty(name))name="Файл";
        var look=appearance??SharedLook.Load();kit=new(look.Theme,look.Effects,Material.Hybrid,look.Motion,style:look.Material);
        Title=name+" · Glass Look";ShowInTaskbar=true;Width=820;Height=560;WindowStyle=WindowStyle.None;
        WindowStartupLocation=WindowStartupLocation.Manual;UseLayoutRounding=true;FontFamily=kit.Font;Background=kit.Raised;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new(6),GlassFrameThickness=new(-1),UseAeroCaptionButtons=false});
        Content=view=new LookView(kit,name,Close,Turn);
        view.DragHandle.MouseLeftButtonDown+=(_,e)=>{if(e.ButtonState==MouseButtonState.Pressed)DragMove();};
        SourceInitialized+=(_,_)=>{
            nint hwnd=new WindowInteropHelper(this).Handle;
            int dark=kit.Dark?1:0,corners=2,backdrop=kit.BackdropType(GlassWindowRole.Transient);
            DwmSetWindowAttribute(hwnd,20,dark,4);DwmSetWindowAttribute(hwnd,33,corners,4);
            if(!kit.Solid&&DwmSetWindowAttribute(hwnd,38,backdrop,4)==0){
                HwndSource.FromHwnd(hwnd)!.CompositionTarget.BackgroundColor=Colors.Transparent;Background=Brushes.Transparent;view.Background=kit.Shell;
            }
            nint monitor=anchorX.HasValue&&anchorY.HasValue?MonitorFromPoint(new Pt{X=anchorX.Value,Y=anchorY.Value},2):MonitorFromWindow(GetForegroundWindow(),2);
            var mi=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
            if(GetMonitorInfoW(monitor,ref mi)){
                double scale=GetDpiForMonitor(monitor,0,out uint dpi,out _)==0&&dpi>0?dpi/96d:1;
                var a=mi.Work;int aw=a.R-a.L,ah=a.B-a.T;
                int w=Math.Max(1,Math.Min(aw-16,(int)(820*scale))),h=Math.Max(1,Math.Min(ah-16,(int)(560*scale)));
                Width=w/scale;Height=h/scale;SetWindowPos(hwnd,0,a.L+(aw-w)/2,a.T+(ah-h)/2,w,h,0x14);
            }
        };
        Loaded+=async (_,_)=>await StartPage(0);
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){e.Handled=true;Close();}
            else if(pages>1&&Keyboard.Modifiers==ModifierKeys.None&&e.Key is Key.Left or Key.Right){e.Handled=true;Turn(e.Key==Key.Left?-1:1);}
        };
        Closed+=(_,_)=>{generation++;active?.Cancel();};
    }
    void Turn(int delta){int next=Math.Clamp(index+delta,0,Math.Max(0,pages-1));if(next!=index)_=StartPage(next);}
    async Task ShowPage(int n){
        index=n;active?.Cancel();using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        active=cts;long id=++generation;
        try{var r=await Preview.Load(file,n,cts.Token);if(id!=generation)return;index=r.Page;pages=r.Pages;view.Display(r);}
        catch(OperationCanceledException){if(id==generation){pages=0;view.Display(new("fallback","Файл не подготовлен за отведённое время."));}}
        finally{if(id==generation)active=null;}
    }
}