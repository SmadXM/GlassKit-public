using GlassKit.Core;
using GlassKit.Design;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using static GlassKit.Design.Kit;
namespace GlassKit.Audio;

sealed class Settings : IDisposable
{
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int attribute,in int value,int size);
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(nint hwnd,in Margins margins);
    [StructLayout(LayoutKind.Sequential)]struct Margins{public int Left,Right,Top,Bottom;}
    Thread? thread;
    Application? app;
    Window? window;
    bool shutdown;
    Func<bool>? dirty;
    readonly ManualResetEventSlim ready = new();
    public void Show(Preferences initial, Action<Preferences> apply)
    {
        if (thread == null)
        {
            thread = new Thread(() =>
            {
                try
                {
                    app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/GlassKit.Design;component/Controls.xaml", UriKind.Relative) });
                    ready.Set(); app.Run();
                }
                finally { ready.Set(); }
            })
            { IsBackground = true, Name = "Glass Audio · WPF" };
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait();
        }
        app!.Dispatcher.InvokeAsync(() =>
        {
            if(window is { IsVisible:false } && dirty?.Invoke()==true){
                dirty=null;
                window.Close();
            }
            if (window == null)
            {
                window = new Window { UseLayoutRounding=true, Title = "Glass Audio · Настройки", Width = 590, Height = Math.Min(890, SystemParameters.WorkArea.Height - 28), MinWidth = 480, MinHeight = 400, WindowStartupLocation = WindowStartupLocation.CenterScreen };
                window.Closing+=(_,e)=>{if(!shutdown&&dirty!=null){e.Cancel=true;window!.Hide();}};
                window.Closed += (_, _) => window = null;
                Fill(window, initial, apply);
                window.Show();
            }
            if(!window.IsVisible)window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        });
    }
    void Fill(Window w, Preferences p, Action<Preferences> apply)
    {
        var shared=SharedLook.Load();
        var kit = new Kit(shared.Audio?shared.Theme:p.Theme, shared.Audio?shared.Effects:p.Effects,
            Material.Hybrid, shared.Audio?shared.Motion:p.Motion, style:shared.Material) { ToggleLabels = ("Вкл", "Выкл") };
        w.Background = kit.Raised;
        w.FontFamily = kit.Font;
        w.SourceInitialized+=(_,_)=>{
            var handle=new WindowInteropHelper(w).Handle;
            int dark=kit.Dark?1:0,backdrop=kit.BackdropType(GlassWindowRole.Main);
            DwmSetWindowAttribute(handle,20,dark,4);
            var margins=new Margins{Left=-1};
            if(!kit.Solid&&DwmSetWindowAttribute(handle,38,backdrop,4)>=0&&DwmExtendFrameIntoClientArea(handle,margins)>=0){
                HwndSource.FromHwnd(handle)!.CompositionTarget.BackgroundColor=Colors.Transparent;
                w.Background=kit.Shell;
            }
        };
        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        void Section(string name, params UIElement[] children)
        {
            var glyph=name switch{"Общие"=>"home","Управление"=>"settings","Внешний вид"=>"paint","Совместимость"=>"modules",_=>"info"};
            content.Children.Add(Gap(17));
            var icon=kit.Icon(glyph,16,kit.Secondary);
            content.Children.Add(Row((20,icon),(6,Gap(1)),(0,kit.Label(name,16,kit.Text,600))));
            content.Children.Add(Gap(6));
            var card=new Border{Child=Stack(children),Background=kit.ContentPlate,CornerRadius=new(12),
                BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0),Padding=new(14)};
            content.Children.Add(card);
        }
        Grid Field(string label, FrameworkElement input, int width = 182) => Row((0, kit.Label(label)), (width, input));
        bool start = Preferences.AutoStart;
        var mark=new Border{Width=40,Height=40,CornerRadius=new(11),Background=kit.Inset,Child=kit.Icon("audio",23,kit.Accent)};
        var header=Row((40,mark),(12,Gap(0)),(0,Stack(kit.Label("Glass Audio",24,kit.Text,600),kit.Label("Настройки микшера",13,kit.Secondary))));
        content.Children.Add(header);
        Section("Общие", Field("Запускать при входе в Windows", kit.GlassToggle("Автозапуск", start, x => start = x), 44));
        var modifier=Field("Клавиша для отдельной панели",kit.GlassDropdown(["Shift + ПКМ","Ctrl + ПКМ","Alt + ПКМ"],p.Modifier-16,i=>p=p with{Modifier=i+16}));
        UIElement Switch(string label,bool value,Action<bool> apply) =>
            Field(label,kit.GlassToggle(label,value,apply),44);
        int[] delays=[300,350,400,450,500,550,600,700,800,900];
        Section("Панель задач",
            Switch("Над миниатюрой · эксперимент",p.Hover,x=>p=p with{Hover=x}),Gap(8),
            Field("Задержка наведения",kit.GlassDropdown(delays.Select(x=>x+" мс").ToArray(),Math.Max(0,Array.IndexOf(delays,p.Delay)),i=>p=p with{Delay=delays[i]})),Gap(8),
            Switch("Над меню ПКМ · эксперимент",p.UseContext,x=>p=p with{Context=x}),Gap(8),
            Switch("Отдельная панель",p.UseSeparate,x=>p=p with{Separate=x}),Gap(8),
            modifier,Gap(8),Switch("Громкость колёсиком",p.Wheel,x=>p=p with{Wheel=x}),Gap(8),
            Switch("Показывать уровень при прокрутке",p.Feedback,x=>p=p with{Feedback=x}),Gap(8),
            Field("Шаг колеса",kit.GlassDropdown(Enumerable.Range(1,20).Select(x=>x+" %").ToArray(),p.Step-1,i=>p=p with{Step=i+1})));
        Section("Внешний вид", Field("Тема", kit.GlassDropdown(["Системная", "Светлая", "Тёмная"], (int)p.Theme, i => p = p with { Theme = (Theme)i })), Gap(8),
            Field("Профиль эффектов", kit.GlassDropdown(["Balanced", "Eco", "Glass"], (int)p.Effects, i => p = p with { Effects = (Effects)i })), Gap(8),
            Field("Анимации", kit.GlassToggle("Анимации", p.Motion, x => p = p with { Motion = x }), 44), Gap(8),
            Field("Материал из Glass Hub", kit.Label(shared.Material.ToString(),13,kit.Secondary)));
        var excluded = new TextBox { Text = string.Join(", ", p.Excluded), Background = kit.Inset, Foreground = kit.Text, CaretBrush = kit.Text, BorderThickness=new Thickness(0), BorderBrush = kit.Edge, Padding = new Thickness(9), TextWrapping = TextWrapping.Wrap,FontSize=14 };
        var saved=p;var original=excluded.Text;var originalStart=start;
        dirty=()=>saved!=p||excluded.Text!=original||start!=originalStart||Preferences.AutoStart!=originalStart||
            (!shared.Audio && p.Theme==Theme.System && kit.Dark==Kit.Preference("AppsUseLightTheme"));
        AutomationProperties.SetName(excluded, "Исключённые приложения");
        Section("Совместимость", kit.Label("Исключить из микшера и жестов · имена .exe через запятую", 13, kit.Secondary), Gap(8), new Border{Child=excluded,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=kit.Edge,Padding=new Thickness(3)});
        Section("О приложении", kit.Label($"Glass Audio   {typeof(Settings).Assembly.GetName().Version!.ToString(3)}     ·     Windows 11 x64", 14),
            Gap(6), kit.Label("Для смены выхода может понадобиться перезапуск приложения.", 12, kit.Secondary));
        void Save()
        {
            var entries = excluded.Text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (entries.Any(x => !x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            {
                MessageBox.Show(w, "Укажите имена файлов, например player.exe.", "Glass Audio"); return;
            }
            try
            {
                p = p with { Excluded = entries };
                bool previous = Preferences.AutoStart;
                if (previous != start) Preferences.Register(start);
                try { p.Save(); } catch { if (previous != start) Preferences.Register(previous); throw; }
                apply(p); w.Close();
            }
            catch (Exception) { MessageBox.Show(w, "Не удалось сохранить параметры. Проверьте доступ к файлу и автозапуску.", "Glass Audio"); }
        }
        var footer=new Border{BorderBrush=kit.Edge,BorderThickness=new(0,1,0,0),Padding=new(0,9,0,0),
            Child=Row((0,Gap(1)),(106,kit.Button("Отмена",w.Close,"Ghost")),(126,kit.Button("Сохранить",Save,"Primary")))};
        footer.Margin=new Thickness(24,5,24,14);
        DockPanel.SetDock(footer,Dock.Bottom);
        w.Content = new DockPanel { Children = { footer, kit.ScrollChrome(new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }) } };
    }
    public void Dispose()
    {
        if (app != null) app.Dispatcher.InvokeAsync(() => {shutdown=true;dirty=null;app.Shutdown();});
        thread?.Join(); ready.Dispose();
    }
}
