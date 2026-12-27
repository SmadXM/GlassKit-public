using GlassKit.Design;
using System.Windows;
using System.Windows.Controls;
using static GlassKit.Design.Kit;
using System.Windows.Interop;

namespace GlassKit.Dock;

sealed partial class Settings : IDisposable
{
    Application? app;
    Window? window;
    TextBlock? connection;
    volatile string? issue;
    string Status(bool connected){
        var health=connected?"Glass Audio подключён":"Glass Audio не подключён · запустите совместимую версию";
        return issue is {} text?health+" · "+text:health;
    }
    int isConnected;
    public void Delivery(AudioDelivery result){
        if(result==AudioDelivery.Superseded)return;
        var text=result switch{
            AudioDelivery.Rejected=>"Команда отклонена",AudioDelivery.Busy=>"Очередь заполнена, повторите действие",
            AudioDelivery.Unconfirmed=>"Результат не подтверждён",AudioDelivery.Disconnected=>"Команда не отправлена",_=>null};
        if(issue==text)return;
        issue=text;
        app?.Dispatcher.BeginInvoke(()=>{if(connection!=null)connection.Text=Status(Volatile.Read(ref isConnected)!=0);});
    }
    public void Connection(bool connected){
        Volatile.Write(ref isConnected,connected?1:0);
        app?.Dispatcher.BeginInvoke(()=>{if(connection!=null)connection.Text=Status(Volatile.Read(ref isConnected)!=0);});
    }
    const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint h,int attr,in int value,int size);
    [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(nint hwnd,in Margins margins);
    [StructLayout(LayoutKind.Sequential)] struct Margins{public int Left,Right,Top,Bottom;}
    void EnsureApplication(){
        if(app==null){
            using var ready=new ManualResetEventSlim();
            var thread=new Thread(()=>{
                app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
                ready.Set();app.Run();
            }){IsBackground=true,Name="Dock · настройки"};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Wait();
        }
    }
    public void Show(Options original,bool connected,Func<Options,Options,Task<bool>> apply,Action quit){
        EnsureApplication();
        app!.Dispatcher.BeginInvoke(()=>{
            if(window?.IsVisible==true){window.Activate();return;}
            var w=window??=new Window{Title="Glass Dock · Настройки",Width=584,Height=Math.Min(820,SystemParameters.WorkArea.Height-30),
                MinWidth=480,MinHeight=400,WindowStartupLocation=WindowStartupLocation.CenterScreen,UseLayoutRounding=true};
            if(!w.IsLoaded)w.Closing+=(_,e)=>{if(app!=null){e.Cancel=true;w.Hide();}};
            var opts=original;
            var shared=SharedLook.Load();
            var kit=new Kit(shared.Dock?shared.Theme:opts.Theme,shared.Dock?shared.Effects:opts.Effects,
                Material.Hybrid,shared.Dock?shared.Motion:opts.Motion>0,style:shared.Material){ToggleLabels=("Вкл","Выкл")};
            w.Background=kit.Raised;w.FontFamily=kit.Font;
            var pane=new StackPanel{Margin=new Thickness(24,18,24,16)};
            pane.Children.Add(kit.Label("Glass Dock",24,kit.Text,600));
            void Section(string title,params UIElement[] rows){
                pane.Children.Add(Gap(16));pane.Children.Add(kit.Label(title,16,kit.Text,600));pane.Children.Add(Gap(7));
                var group=new StackPanel();
                foreach(var row in rows){if(group.Children.Count>0)group.Children.Add(Gap(8));group.Children.Add(row);}
                pane.Children.Add(new Border{Child=group,Background=kit.ContentPlate,CornerRadius=new(12),Padding=new(14),
                    BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0)});
            }
            Grid Field(string label,UIElement input,int width=202)=>Row((0,kit.Label(label)),(width,input));
            Grid Toggle(string label,bool value,Action<bool> changed)=>Field(label,kit.GlassToggle(label,value,changed),44);
            Grid Choice(string label,int[] values,int value,Action<int> changed,string units=" DIP"){
                var choices=values.Append(value).Distinct().Order().ToArray();
                return Field(label,kit.GlassDropdown(choices.Select(x=>x+units).ToArray(),
                    Array.IndexOf(choices,value),i=>changed(choices[i])));
            }
            var cmd="\""+Environment.ProcessPath+"\"";
            bool start=StartupRegistration.Owned("Dock",cmd);
            bool initial=start;
            Section("Общие",Toggle("Запускать при входе",start,x=>start=x));
            Section("Внешний вид",
                Field("Тема",kit.GlassDropdown(["Системная","Светлая","Тёмная"],(int)opts.Theme,i=>opts=opts with{Theme=(Theme)i})),
                Field("Эффекты",kit.GlassDropdown(["Balanced","Eco","Glass"],(int)opts.Effects,i=>opts=opts with{Effects=(Effects)i})),
                Choice("Высота",[48,50,52,54,56,58,60],opts.Size,x=>opts=opts with{Size=x}),
                Choice("Размер значков",[26,28,30,32,34,36],opts.Icon,x=>opts=opts with{Icon=x}),
                Toggle("Увеличение значков",opts.Bar.Magnify,x=>opts=opts with{Bar=opts.Bar with{Magnify=x}}),
                Field("Интенсивность",kit.GlassDropdown(["Low","Medium","High"],opts.Bar.Intensity,x=>opts=opts with{Bar=opts.Bar with{Intensity=x}})),
                Toggle("Микроанимации",opts.Motion!=0,x=>opts=opts with{Motion=x?100:0}));
            Section("Поведение",
                Toggle("Показывать предпросмотр при наведении",opts.Preview,x=>opts=opts with{Preview=x}),
                Choice("Задержка появления",[150,250,350,450,600,800],opts.Delay,x=>opts=opts with{Delay=x}," мс"));
            var pins=opts.Pins.ToList();
            var list=new StackPanel();
            void ListPins()=>BuildPinRows(kit,pins,list);
            ListPins();
            var excluded=new TextBox{Text=string.Join(", ",opts.Excluded),Background=kit.Inset,Foreground=kit.Text,
                BorderBrush=kit.Edge,Padding=new Thickness(8),FontSize=14};
            Section("Приложения",list,kit.Button("Добавить приложение или ярлык",()=>{
                var picker=new OpenFileDialog{Filter="Приложение или ярлык|*.exe;*.lnk",DereferenceLinks=false,Multiselect=true};
                if(picker.ShowDialog(w)!=true)return;
                foreach(var file in picker.FileNames){
                    try{
                        var pin=FromFile(file);
                        if(pin==null)throw new IOException();
                        if(!pins.Any(p=>p.Key.Equals(pin.Key,StringComparison.OrdinalIgnoreCase)))pins.Add(pin);
                    }catch(Exception){MessageBox.Show(w,"Не удалось определить исполняемый файл ярлыка.");}
                }
                ListPins();
            }),kit.Label("Скрыть незакреплённые · имена .exe через запятую",12,kit.Secondary),excluded);
            var widgetOriginal=WidgetOptions.Load(SharedLook.Root);
            string originalPoint=widgetOriginal.Point??opts.WeatherPoint;
            var location=new TextBox{Text=originalPoint,MaxLength=32,Background=kit.Inset,Foreground=kit.Text,
                BorderBrush=kit.Edge,Padding=new Thickness(8),FontSize=14};
            Section("Погода · Open-Meteo",
                Field("Широта, долгота",location),
                kit.Label("Пример 52.52, 13.41  ·  Очистите поле для отключения.",12,kit.Secondary),
                kit.Label("Координаты передаются Open-Meteo раз в 30 минут.",12,kit.Secondary),
                kit.Label("Бесплатный API для некоммерческого использования",12,kit.Secondary),kit.WeatherCredits());
            Section("Интеграции",connection=kit.Label(Status(connected),14,kit.Accent),
                Toggle("Интеграция Glass Audio с Dock",opts.Audio,x=>opts=opts with{Audio=x}),
                Toggle("Громкость колёсиком над значком",opts.Wheel,x=>opts=opts with{Wheel=x}),
                Toggle("Индикатор аудиоактивности",opts.Indicators,x=>opts=opts with{Indicators=x}));
            bool saving=false;
            var actions=Row((130,kit.Button("Выйти из Dock",()=>{w.Hide();quit();})), (0,Gap(0)),(100,kit.Button("Отмена",w.Hide)),
                (10,Gap(0)),(132,kit.Button("Применить",async ()=>{
                    if(saving)return;
                    saving=true;
                    try{
                    string point=location.Text.Trim();
                    if(point.Length>0&&Forecast.Url(point)==null){
                        MessageBox.Show(w,"Укажите широту от −90 до 90 и долготу от −180 до 180 через запятую. Дробная часть отделяется точкой.");return;
                    }
                    if(start!=initial&&!StartupRegistration.CanChange("Dock",cmd)){
                        MessageBox.Show(w,"Для автозапуска уже выбран другой экземпляр. Отключите его в настройках модуля.");return;
                    }
                    if(point!=originalPoint)opts=opts with{WeatherPoint=point};
                    if(!await apply(original,opts with{Pins=pins.ToArray(),Excluded=excluded.Text.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)})){
                        MessageBox.Show(w,"Не удалось сохранить параметры: профиль изменился или недоступен. Откройте настройки заново.");return;
                    }
                    if(point!=originalPoint){
                        try{
                            (widgetOriginal with{Point=point,City=""}).Save(SharedLook.Root,widgetOriginal);
                            CenterLink.Signal(CenterLink.WidgetChange);
                        }catch(Exception){MessageBox.Show(w,"Параметры Dock сохранены, координаты изменились в другом окне или недоступны.");return;}
                    }
                    if(start!=initial){
                        try{
                            StartupRegistration.Change("Dock",cmd,start);
                        }catch(Exception e){MessageBox.Show(w,"Параметры Dock сохранены. Автозапуск: "+e.Message);return;}
                    }
                    w.Hide();
                    }finally{saving=false;}
                },"Primary")));
            actions.Margin=new Thickness(24,10,24,15);DockPanel.SetDock(actions,System.Windows.Controls.Dock.Bottom);
            w.Content=new DockPanel{Children={actions,kit.ScrollChrome(new ScrollViewer{Content=pane,VerticalScrollBarVisibility=ScrollBarVisibility.Auto})}};
            w.Show();w.Activate();
            var handle=new WindowInteropHelper(w).Handle;
            int dark=kit.Dark?1:0,back=kit.BackdropType(GlassWindowRole.Main);
            DwmSetWindowAttribute(handle,20,dark,4);
            var margins=new Margins{Left=kit.Solid?0:-1};
            if(DwmSetWindowAttribute(handle,38,back,4)>=0&&DwmExtendFrameIntoClientArea(handle,margins)>=0&&!kit.Solid){
                HwndSource.FromHwnd(handle)!.CompositionTarget.BackgroundColor=System.Windows.Media.Colors.Transparent;
                w.Background=kit.Shell;
            }
        });
    }
    public void Dispose(){var current=app;app=null;current?.Dispatcher.BeginInvoke(()=>current.Shutdown());}
}
