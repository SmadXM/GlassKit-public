using GlassKit.Preview;
using System.Diagnostics;
using System.Windows.Media.Animation;

namespace GlassKit.DesignGallery;

partial class Studio
{
    internal int Page, State, Wall=2, Opacity=85;
    internal Theme Theme=Theme.Dark;
    internal Material Finish=Material.Hybrid;
    internal Effects Profile=Effects.Glass;
    internal AccentMode Accent;
    internal bool Animate=true, SimulateContrast, English;
    internal string Custom="CB734E";
    internal Kit K=null!;
    internal GlassSlider? VolumeSlider;
    internal ScaleTransform? DockScale;
    public Action Refresh=()=>{};
    readonly AudioView audio=new();
    string T(string ru,string en)=>English?en:ru;
    string[] L(string ru,string en)=>T(ru,en).Split('|');
    string[] Pages=>L("Звук|Док|Остров|Полка|Центр|Компоненты|Сравнение","Audio|Dock|Island|Drop|Hub|Components|Compare");
    string[][] States=>[
        L("Компактный|Развёрнутый|Длинные названия|Нет сессии|Нет устройств|У края","Compact|Expanded|Long names|No session|No devices|Screen edge"),
        L("Вся группа|Наведение|Закреплённые","Full group|Hover|Pinned"),
        L("Музыка|Компактный|Управление|Громкость|Подключение|Микрофон|Таймер|Скрыто","Music|Compact|Controls|Volume|Connected|Microphone|Timer|Hidden"),
        L("Файлы|Свёрнуто|Перетаскивание|Добавлено|Пусто|Ошибка|Скрыто","Files|Collapsed|Drag over|Added|Empty|Error|Hidden"),
        L("Обзор|Модули|Оформление|Сочетания клавиш|Ресурсы|Обновления|О программе","Overview|Modules|Appearance|Shortcuts|Performance|Updates|About"),
        L("Обычный|Выбрано|Отключено|Ошибка","Default|Selected|Disabled|Error"),["A · B · C · D"]];
    public Kit Style()=>new(Theme,Profile,Finish,Animate,Opacity,Accent,Custom,SimulateContrast) { ToggleLabels=English?("On","Off"):("Включено","Выключено") };
    static Viewbox Fit(UIElement u)=>new(){Child=u,StretchDirection=StretchDirection.DownOnly,
        Margin=new Thickness(20),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};

    Grid Audio(bool preview=false)
    {
        audio.English=English;
        audio.Expanded=!preview && State is 1 or 2 or 4;
        audio.Changed=expanded=>{if(Page==0 && State<2) State=expanded?1:0;};
        var result=audio.Create(K,preview?0:State switch{2=>1,3=>2,4=>3,_=>0});
        VolumeSlider=audio.Slider;
        return result;
    }

    Action<double>? timeline;
    double duration;
    Action? stop;
    void Play()
    {
        stop?.Invoke();
        if(timeline==null || !K.Motion)return;
        var clock=Stopwatch.StartNew();
        var update=timeline;
        void Tick(object? sender,EventArgs e)
        {
            double t=clock.Elapsed.TotalSeconds;
            if(!window.IsActive || t>=duration){stop?.Invoke();return;}
            update(t);
        }
        stop=()=>{CompositionTarget.Rendering-=Tick;stop=null;update(duration);};
        update(0);CompositionTarget.Rendering+=Tick;
    }
    static double Smooth(double x)
    {
        x=Math.Clamp(x,0,1);
        return x*x*(3-2*x);
    }

    public Grid Scene(bool anchored=true)
    {
        stop?.Invoke();
        timeline=null;
        K=Style();
        var stage=new Grid { ClipToBounds=true };
        if(Page==6)
        {
            var samples=new System.Windows.Controls.Primitives.UniformGrid { Columns=2 };
            var saved=Finish;
            for(int i=0;i<4;i++)
            {
                Finish=(Material)i;
                K=Style();
                var sample=new Grid { Width=452,Height=298 };
                Wallpaper.Install(sample,K,Wall);
                sample.Children.Add(Fit(Audio(true)));
                var caption=K.Label("ABCD"[i]+"    "+Materials[i],14,K.Text,600);
                caption.HorizontalAlignment=HorizontalAlignment.Center;
                samples.Children.Add(Stack(sample,new Border { Child=caption,Background=K.Raised,Height=38 }));
            }
            Finish=saved;K=Style();stage.Background=K.Raised;
            stage.Children.Add(Fit(samples));
            return stage;
        }
        Wallpaper.Install(stage,K,Wall);
        var body=Page switch {0=>Audio(),1=>Dock(),2=>Island(),3=>Drop(),4=>Hub(),_=>Components()};
        var host=Fit(body);
        if(anchored && Page is 0 or 1 or 2)
        {
            host.VerticalAlignment=Page==2?VerticalAlignment.Top:VerticalAlignment.Bottom;
            host.Margin=new Thickness(12,16,12,Page==0?56:12);
            if(Page==0)
            {
                var tile=new Border {Width=30,Height=30,Background=Fade("FFAA73","C52446"),CornerRadius=new CornerRadius(8),
                    Child=K.Icon("audio",20,Brushes.White)};
                if(State==5)
                {
                    host.HorizontalAlignment=HorizontalAlignment.Right;
                    tile.HorizontalAlignment=HorizontalAlignment.Right;tile.Margin=new Thickness(0,0,16,0);
                }
                stage.Children.Add(new Border { Background=K.Raised,Height=46,Child=tile,VerticalAlignment=VerticalAlignment.Bottom });
            }
        }
        stage.Children.Add(host);
        return stage;
    }
}
