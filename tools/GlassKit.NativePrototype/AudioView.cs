using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;

namespace GlassKit.Preview;

// Shared source for two development executables. No access to audio devices.
internal sealed class AudioView
{
    internal int Volume=65, Output=1, Input=1;
    internal bool Expanded, Muted, English;
    internal GlassSlider Slider=null!;
    internal Action<bool>? Changed { get; set; }
    internal Action? Expand;
    string T(string ru,string en)=>English?en:ru;

    public Grid Create(Kit k,int state=0)
    {
        bool missing=state==3;
        var name=state==1 ? T("Resonance Studio — Многоканальный аудиоредактор","Resonance Studio — Multichannel audio workstation")
            : state==2 ? T("Нет аудиосессии","No audio session") : "Resonance";
        var title=k.Label(name,16,k.Text,600);
        title.ToolTip=k.Tip(name);
        var mark=new Border { Width=34, Height=34, CornerRadius=new CornerRadius(10),
            Background=Fade("FFAA73","C52446",68), Child=k.Icon("audio",23,Brushes.White) };
        var sub=k.Label("",12,k.Secondary);
        var mute=k.GlassIconButton("mute",T("Отключить звук","Mute"));
        var more=k.GlassIconButton("down",T("Развернуть","Expand"));
        var arrow=new RotateTransform(Expanded?180:0);
        more.Content=k.Icon("down",17);
        ((FrameworkElement)more.Content).RenderTransformOrigin=new Point(.5,.5);
        ((FrameworkElement)more.Content).RenderTransform=arrow;
        var head=Row((34,mark),(12,Gap(0)),(0,Stack(title,sub)),(34,mute),(32,more));
        var num=k.Label(Volume+"%",16,k.Text,600);
        num.TextAlignment=TextAlignment.Right;
        Slider=k.Slider(T("Громкость","Volume"),Volume,v=>{Volume=(int)v;num.Text=Volume+"%";});
        var sound=new Border();
        void Paint()
        {
            sub.Text=state==2?T("Запустите воспроизведение","Start playback"):missing?T("Нет устройств","No devices"):
                Muted?T("Звук выключен","Muted"):T("Воспроизводится","Playing");
            string label=Muted?T("Включить звук","Unmute"):T("Отключить звук","Mute");
            mute.ToolTip=k.Tip(label);
            AutomationProperties.SetName(mute,label);
            mute.Content=k.Icon(Muted?"sound":"mute",18,Muted?k.Accent:k.Text);
            sound.Child=k.Icon(Muted?"mute":"sound",20);
            Slider.IsEnabled=!Muted && state!=2 && !missing;
            mute.IsEnabled=state!=2 && !missing;
        }
        Paint();
        mute.Click+=(_,_)=>{Muted=!Muted;Paint();};
        var level=Row((22,sound),(8,Gap(0)),(0,Slider),(52,num));
        string system=T("Системное устройство","System default");
        string[] outputs=[system,state==1?T("Наушники USB — Аудиоинтерфейс высокого разрешения 7.1","USB headphones — High Definition Audio Interface 7.1"):
            T("Наушники USB","USB headphones"),T("Колонки","Speakers"),T("Монитор HDMI","HDMI monitor"),"Bluetooth"];
        string[] inputs=[system,T("Микрофон USB","USB microphone"),T("Микрофон гарнитуры","Headset microphone")];
        if(missing) outputs=inputs=[T("Нет устройств","No devices")];
        var output=new Border();
        var input=new Border();
        void Devices()
        {
            output.Child=k.GlassDropdown(outputs,missing?0:Output,i=>Output=i,"head");
            input.Child=k.GlassDropdown(inputs,missing?0:Input,i=>Input=i,"mic");
            output.IsEnabled=input.IsEnabled=!missing;
        }
        Devices();
        var options=k.GlassIconButton("settings",T("Дополнительные действия","More actions"),size:16);
        options.IsEnabled=!missing;
        options.Click+=(_,_)=>k.GlassContextMenu(options,[T("Системные устройства","Use system defaults")],-1,
            _=>{Output=Input=0;Devices();},226).IsOpen=true;
        var label=k.Label(T("Микрофон","Microphone"),12,k.Secondary);
        var extra=Stack(Gap(4),Row((0,label),(32,options)),input);
        var clip=new Border { ClipToBounds=true, Height=Expanded?76:0,Opacity=Expanded?1:0,Child=extra,IsEnabled=Expanded };
        extra.VerticalAlignment=VerticalAlignment.Top;
        void Hint()
        {
            string hint=Expanded?T("Свернуть","Collapse"):T("Развернуть","Expand");
            more.ToolTip=k.Tip(hint);AutomationProperties.SetName(more,hint);
        }
        Hint();
        Expand=()=>{
            Expanded=!Expanded;
            clip.IsEnabled=Expanded;
            void Animate(DependencyProperty property,double target)
            {
                double old=(double)clip.GetValue(property);
                clip.BeginAnimation(property,null);
                clip.SetValue(property,target);
                if(k.Motion)clip.BeginAnimation(property,Curve(old,target,210));
            }
            Animate(FrameworkElement.HeightProperty,Expanded?76:0);
            Animate(UIElement.OpacityProperty,Expanded?1:0);
            k.Tween(arrow,RotateTransform.AngleProperty,Expanded?180:0,200);
            Hint();Changed?.Invoke(Expanded);
        };
        more.Click+=(_,_)=>Expand();
        return k.GlassSurface(Stack(head,Gap(12),level,Gap(8),k.Label(T("Воспроизведение","Playback"),12,k.Secondary),
            Gap(4),output,clip),332);
    }
}

internal static class Frame
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(nint hwnd,ref Margins margins);
    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left,Right,Top,Bottom; }

    internal static void Detach(Window window)
    {
        int none=1;
        DwmSetWindowAttribute(new WindowInteropHelper(window).Handle,38,ref none,4);
    }

    internal static void Attach(Window window,Kit k)
    {
        var handle=new WindowInteropHelper(window).Handle;
        int Attr(int id,int value)=>DwmSetWindowAttribute(handle,id,ref value,4);
        k.NativeWindow=true;
        Attr(20,k.Dark?1:0);
        Attr(33,2);
        Attr(34,-2);
        var margins=new Margins { Left=-1,Right=-1,Top=-1,Bottom=-1 };
        k.NativeBackdrop=!k.Solid && DwmExtendFrameIntoClientArea(handle,ref margins)==0 && Attr(38,3)==0;
        if(!k.NativeBackdrop)Attr(38,1);
        window.Background=k.NativeBackdrop?Brushes.Transparent:k.Raised;
        HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor=k.NativeBackdrop?Colors.Transparent:
            ((SolidColorBrush)k.Raised).Color;
    }
}
