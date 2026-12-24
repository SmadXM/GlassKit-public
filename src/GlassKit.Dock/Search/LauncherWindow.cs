using GlassKit.Design;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using static GlassKit.Design.Kit;
using Button=System.Windows.Controls.Button;
using Key=System.Windows.Input.Key;

namespace GlassKit.Dock.Search;

sealed partial class LauncherWindow:Window
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int key,in int value,int size);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,int flags);
    readonly Coordinator coordinator=new();
    readonly LauncherIconQueue iconLoads;
    readonly DispatcherTimer fade=new(){Interval=TimeSpan.FromMilliseconds(125)};
    readonly Action<string> glass;
    readonly bool standalone;
    Action<Grid,Hit>? reviewIconHost;
    const double CompactHeight=62,ResultRowHeight=48,ResultTop=6,ResultFooterHeight=34;
    readonly Border frame=new(){BorderThickness=new(1),CornerRadius=new(16),ClipToBounds=true};
    readonly StackPanel root=Stack(),results=Stack();
    readonly TextBox query=new(){BorderThickness=new(0),Background=Brushes.Transparent,VerticalContentAlignment=VerticalAlignment.Center,
        FontSize=22,Padding=new(0),MaxLength=512,FocusVisualStyle=null,IsUndoEnabled=false};
    readonly TextBlock placeholder=new(){FontSize=22,IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    Button clear=null!;
    Kit kit=null!;
    LauncherOptions prefs=new();
    Hit[] hits=[];
    int selected,action,capacity=7;
    bool opened,confirming;
    nint handle,previous;
    string note="";
    double goal;
    internal LauncherWindow(Action<string> invoke,bool independent=false,Func<Hit,ImageSource?>? extractor=null){
        glass=invoke;standalone=independent;iconLoads=new(extractor??ExtractIcon);
        Title="Glass Launcher";ShowInTaskbar=false;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
        Topmost=true;UseLayoutRounding=true;Width=664;Height=CompactHeight;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new(0),GlassFrameThickness=new(-1),UseAeroCaptionButtons=false});
        Content=frame;frame.Child=root;
        query.TextChanged+=(_,_)=>{
            if(!opened)return;
            UpdateQueryChrome();
            iconLoads.BeginFrame(); // Old result hosts are obsolete as soon as the query changes.
            selected=action=0;hits=[];results.IsHitTestVisible=false;
            _=coordinator.Find(query.Text,Display);
        };
        PreviewKeyDown+=Keys;
        Deactivated+=(_,_)=>{if(!confirming)Dismiss(false);};
        Closing+=(_,e)=>{if(opened){e.Cancel=true;Dismiss(true);}};
        Closed+=(_,_)=>{fade.Stop();iconLoads.Dispose();coordinator.Dispose();};
        fade.Tick+=(_,_)=>{fade.Stop();if(!opened)Finish();};
    }
    void Finish(){
        Hide();query.Clear();hits=[];results.Children.Clear();
        if(standalone)Application.Current.Shutdown();
    }
    public void Dismiss(bool restore=false,bool immediate=false){
        if(!opened)return;
        opened=false;iconLoads.EndSession();coordinator.Cancel();
        if(restore&&previous!=0&&GetForegroundWindow()==handle)SetForegroundWindow(previous);
        if(kit.Motion&&!immediate&&!standalone){
            BeginAnimation(OpacityProperty,Curve(Opacity,0,125,true));
            var transform=new ScaleTransform();
            root.RenderTransform=transform;
            transform.BeginAnimation(ScaleTransform.ScaleXProperty,Curve(1,.98,125,true));
            transform.BeginAnimation(ScaleTransform.ScaleYProperty,Curve(1,.98,125,true));
            fade.Start();
        }else Finish();
    }
    internal void Toggle(nint foreground){
        if(opened){Dismiss(true);return;}
        fade.Stop();previous=foreground;
        prefs=LauncherOptions.Load(SharedLook.Root);
        var look=SharedLook.Load();kit=new(look.Theme,look.Effects,Material.Hybrid,look.Motion,style:look.Material);
        handle=new WindowInteropHelper(this).EnsureHandle();
        BuildSearchSurface();
        GetCursorPos(out var cursor);
        var screens=Monitors();
        var point=GetWindowRect(foreground,out var bounds)&&!IsIconic(foreground)?
            new Point(bounds.L+bounds.Width/2,bounds.T+bounds.Height/2):cursor;
        var screen=screens.FirstOrDefault(x=>x.Full.Contains(point))??screens.First();
        var area=screen.Area;double scale=screen.Scale;
        Width=Math.Min(prefs.Width,area.Width/scale-24);
        BeginAnimation(HeightProperty,null);Height=goal=CompactHeight;
        BeginAnimation(OpacityProperty,null);Opacity=1;
        int y=area.T+(int)(area.Height*.265);
        capacity=Math.Clamp((int)(((area.B-y)/scale-CompactHeight-1-ResultTop-ResultFooterHeight-12)/ResultRowHeight),1,7);
        SetWindowPos(handle,0,area.L+(area.Width-(int)(Width*scale))/2,y,0,0,0x15);
        opened=true;Show();Activate();SetForegroundWindow(handle);query.Focus();Keyboard.Focus(query);
        root.RenderTransformOrigin=new(.5,.2);
        var zoom=new ScaleTransform();root.RenderTransform=zoom;
        if(kit.Motion){
            BeginAnimation(OpacityProperty,Curve(0,1,155));
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty,Curve(.97,1,155));
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty,Curve(.97,1,155));
        }
        coordinator.Start(prefs);
    }
    void UpdateQueryChrome(){
        clear.Visibility=query.Text.Length>0?Visibility.Visible:Visibility.Hidden;
        placeholder.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Hidden;
    }
    void BuildSearchSurface(){
        int dark=kit.Dark?1:0,corners=2,back=kit.BackdropType(GlassWindowRole.Transient);
        if(handle!=0){DwmSetWindowAttribute(handle,20,dark,4);DwmSetWindowAttribute(handle,33,corners,4);}
        bool glassy=handle!=0?DwmSetWindowAttribute(handle,38,back,4)==0&&!kit.Solid:!kit.Solid;
        Background=glassy?Brushes.Transparent:kit.Raised;
        if(handle!=0)HwndSource.FromHwnd(handle)!.CompositionTarget.BackgroundColor=Colors.Transparent;
        // The native acrylic is already a dark/light tinted backdrop. A
        // lighter single film lets it read as glass without stacking a chip
        // or a second bright outline. Respect solid, high contrast and the
        // user's denser material profiles. DWM's real rounded shadow remains.
        // The native HWND owns its actual rounded corners and single border.
        // A second rounded WPF film would expose the underlying acrylic in
        // mismatched corner radii, producing visible double arcs.
        bool nativeGlass=handle!=0&&glassy&&!kit.Contrast;
        frame.CornerRadius=new(handle==0?16:0);
        frame.BorderThickness=new(nativeGlass?0:1);
        if(handle!=0){
            // DWMWA_BORDER_COLOR is COLORREF, not ARGB. This neutral muted rim
            // is the only visible perimeter while the native glass is active.
            int border=nativeGlass?(kit.Dark?0x00504a4d:0x00d0cbce):unchecked((int)0xffffffff);
            DwmSetWindowAttribute(handle,34,border,4);
        }
        if(glassy&&kit.Style==GlassStyle.Liquid&&kit.Profile==Effects.Glass&&kit.Shell is SolidColorBrush film){
            var color=film.Color;color.A=(byte)Math.Min(color.A,kit.Dark?148:140);
            var soft=new SolidColorBrush(color);soft.Freeze();frame.Background=soft;
        }else frame.Background=glassy?kit.Shell:kit.Raised;
        frame.BorderBrush=kit.Contrast?kit.Text:kit.Rim;
        root.Children.Clear();results.Children.Clear();query.Clear();hits=[];selected=action=0;note="";
        if(query.Parent is Grid old)old.Children.Clear();
        query.Foreground=query.CaretBrush=kit.Text;query.FontFamily=kit.Font;query.SelectionBrush=kit.Accent;
        placeholder.Text="Поиск";placeholder.Foreground=kit.Secondary;
        placeholder.FontFamily=kit.Font;placeholder.Visibility=Visibility.Visible;
        AutomationProperties.SetName(query,"Поиск приложений, файлов и команд");
        AutomationProperties.SetHelpText(query,"Введите запрос. Стрелки вверх и вниз выбирают результат, Tab меняет действие, Enter выполняет, Esc закрывает.");
        var field=new Grid{VerticalAlignment=VerticalAlignment.Center};field.Children.Add(placeholder);field.Children.Add(query);
        clear=kit.Button("Очистить запрос",()=>{query.Clear();query.Focus();},"Icon",30,kit.Icon("close",16,kit.Secondary));
        clear.Width=32;clear.Visibility=Visibility.Hidden;clear.Focusable=false;clear.ToolTip=kit.Tip("Очистить запрос");
        var identity=kit.Icon("search",25,kit.Secondary);
        var header=Row((34,identity),(12,Gap(1)),(0,field),(38,clear));
        header.Height=CompactHeight-frame.BorderThickness.Top-frame.BorderThickness.Bottom;header.Margin=new(17,0,11,0);
        root.Children.Add(header);root.Children.Add(results);
    }
    TextBlock Symbol(string code,double size,Brush ink){
        var t=kit.Label(code,size,ink);t.FontFamily=new("Segoe Fluent Icons, Segoe MDL2 Assets");t.TextAlignment=TextAlignment.Center;return t;
    }
    static ImageSource? ExtractIcon(Hit hit){
        var icon=Extract(new Tile(new(hit.Target,hit.Title,hit.Target),hit.Window is {} w?[w]:[],false));
        if(icon==0)return null;
        try{
            var src=Imaging.CreateBitmapSourceFromHIcon(icon,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();return src;
        }finally{DestroyIcon(icon);}
    }
    void LoadIcon(Grid host,Hit hit){
        if(hit.Source is not ("apps" or "files" or "windows"))return;
        reviewIconHost?.Invoke(host,hit);
        iconLoads.Request(hit,image=>{
            host.Children.Clear();host.Children.Add(new Image{Source=image,Width=32,Height=32});
        });
    }
    void Display(Hit[] next,string status){
        if(!opened)return;
        string? id=hits.ElementAtOrDefault(selected)?.Id;
        int keep=Array.FindIndex(next,x=>x.Id==id);
        if(keep<0)action=0;
        selected=Math.Max(0,keep);hits=next;note=status;results.IsHitTestVisible=true;
        Draw();
    }
    const string PreviewAction="Быстрый просмотр";
    static bool CanPreview(Hit h)=>h.Source=="files"&&!h.IsDirectory&&LookLink.IsLocalCandidate(h.Target);
    static string[] Actions(Hit h)=>CanPreview(h)?[h.Verb,PreviewAction,"Расположение","Копировать путь"]:h.PathValue!=null?[h.Verb,"Расположение","Копировать путь"]:
        h.Source=="math"?[h.Verb]:[h.Verb,"Копировать"];
    void Draw(){
        iconLoads.BeginFrame();
        results.Children.Clear();
        int start=selected/capacity*capacity,end=Math.Min(start+capacity,hits.Length);
        bool empty=query.Text.Trim().Length==0;
        if(!empty){
            results.Children.Add(new Border{Height=1,Background=kit.Edge,Margin=new(18,0,18,0)});
            results.Children.Add(new Border{Height=ResultTop});
            for(int i=start;i<end;i++){
                int index=i;
                var hit=hits[i];bool active=i==selected;
                var icon=new Grid{Width=36,Height=36};
                icon.Children.Add(hit is {Source:"glass",Target:"clipboard"}?kit.Icon("clipboard",26):Symbol(hit.Glyph,21,kit.Accent));
                LoadIcon(icon,hit);
                var hint=kit.Label(hit.Hint,12,kit.Secondary);
                if(hit.PathValue!=null)hint.ToolTip=kit.Tip(hit.Target);
                var verb=active?Actions(hit)[action]:"";
                var content=Row((46,icon),(8,Gap(1)),(0,Stack(kit.Label(hit.Title,15,null,550),Gap(1),hint)),
                    (12,Gap(1)),(-1,kit.Label(verb,12,kit.Accent,550)),(32,Symbol(active?"\uE751":"",13,kit.Accent)));
                var b=kit.Button(hit.Title,()=>{if(index!=selected)action=0;selected=index;Execute();},"Icon",ResultRowHeight,content);
                b.Focusable=false;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Margin=new(12,0,12,0);
                if(active){b.Background=kit.Selection;b.BorderBrush=kit.Contrast?kit.Edge:Brushes.Transparent;}
                if(CanPreview(hit)){
                    var peek=kit.Button(PreviewAction,()=>PreviewFile(hit),"Ghost",40,kit.Icon("look",16,kit.Accent));
                    peek.Focusable=false;peek.ToolTip=kit.Tip("Быстрый просмотр без запуска файла");peek.Margin=new(0,0,12,0);
                    b.Margin=new(12,0,1,0);results.Children.Add(Row((0,b),(50,peek)));
                }else results.Children.Add(b);
            }
            string keys=Width<480?"↑↓  Выбор   "+(hits.Length>0&&Actions(hits[selected]).Length>1?"Tab   ":"")+"↵   Esc":
                "↑ ↓  Выбор    "+(hits.Length>0&&Actions(hits[selected]).Length>1?"Tab  Действия    ":"")+"↵  Выполнить    Esc  Закрыть";
            string prompt=hits.Length==0?(note==""?"Ничего не найдено":note):note!=""&&!note.StartsWith("Поиск",StringComparison.Ordinal)?note:keys;
            var footer=Row((0,kit.Label(prompt,12,kit.Secondary)),(-1,kit.Label(hits.Length==0?"":$"{selected+1}  /  {hits.Length}",12,kit.Muted)));
            footer.Margin=new(22,0,22,0);footer.Height=ResultFooterHeight;results.Children.Add(footer);
        }
        iconLoads.Pump();
        double target=empty?CompactHeight:CompactHeight+1+ResultTop+ResultRowHeight*(end-start)+ResultFooterHeight;
        if(target!=goal){
            double old=Height;Height=goal=target;
            BeginAnimation(HeightProperty,kit.Motion?Curve(old,target,145):null);
            if(kit.Motion)results.BeginAnimation(OpacityProperty,Curve(.55,1,125));
        }
    }
    void Keys(object sender,KeyEventArgs e){
        if(e.Key==Key.Escape){e.Handled=true;Dismiss(true);return;}
        if(hits.Length==0)return;
        if(e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.Control&&query.SelectionLength==0){
            e.Handled=true;Copy(hits[selected].Value);return;
        }
        if(e.Key==Key.Tab){
            e.Handled=true;int count=Actions(hits[selected]).Length;
            action=(action+(Keyboard.Modifiers==ModifierKeys.Shift?count-1:1))%count;Draw();return;
        }
        if(Keyboard.Modifiers!=ModifierKeys.None)return;
        if(e.Key==Key.Enter){e.Handled=true;if(!e.IsRepeat)Execute();return;}
        if(e.Key is Key.Down or Key.Up){
            e.Handled=true;selected=(selected+(e.Key==Key.Down?1:-1)+hits.Length)%hits.Length;action=0;Draw();
        }
    }
}
