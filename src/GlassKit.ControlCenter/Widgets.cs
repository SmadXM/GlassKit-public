using System.Windows.Threading;
using System.Diagnostics;
using Task=System.Threading.Tasks.Task;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    sealed record Indicator(string Title,string Symbol,Func<Reading,string> Value,Func<Reading,string> Hint,
        Func<Reading,double?> Sample,bool Bar=false);
    readonly Dictionary<string,Indicator> indicators=new();
    readonly Dictionary<string,History> histories=new();
    readonly List<Action<Reading>> bindings=[];
    WidgetOptions layout=new();
    Reading latest=new();
    string detail="",widgetError="";
    bool editing;
    CancellationTokenSource? monitoring;
    EventWaitHandle? readySignal;
    RegisteredWaitHandle? readyWatch;
    Forecast? weather;
    bool weatherLoading;
    int forecastRequest;
    ContentControl? weatherSlot;
    bool weatherSlotCompact,weatherSlotDetail;
    UIElement MountedWeather(bool compact=false,bool details=false){
        weatherSlotCompact=compact;weatherSlotDetail=details;
        return weatherSlot=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=WeatherContent(compact,details)};
    }
    UIElement WeatherContent(bool compact,bool details){
        if(!details)return WeatherTile(compact);
        var section=Stack();ForecastDetails(section);return section;
    }
    bool UpdateWeatherSlot(){
        if(weatherSlot==null||!Children<ContentControl>(frame).Contains(weatherSlot))return false;
        ReplaceSlot(weatherSlot,WeatherContent(weatherSlotCompact,weatherSlotDetail));
        if(scroll.Content is StackPanel existing&&(!MacShelf||detail!=""))Fit(existing,false);
        return true;
    }
    static string Percent(double? value)=>value is double n?$"{n:0}%":"—";
    static string MemoryText(double? bytes)=>bytes is double n?$"{n/1073741824:0.0} ГиБ":"—";
    static string Speed(double? bytes)=>bytes is not double n?"—":n>=1000000?$"{n/1000000:0.0} МБ/с":$"{n/1000:0.0} КБ/с";
    static double? Ratio(double? used,double? total)=>total>0?100*used/total:null;
    Volume? Drive(Reading r)=>r.Drives.FirstOrDefault(x=>x.Name==layout.Drive)??r.Drives.FirstOrDefault();
    void ConfigureIndicators(){
        indicators["cpu"]=new("Процессор","\uE950",r=>Percent(r.Cpu),r=>r.Frequency>0?$"{r.Frequency/1000:0.00} ГГц":"CPU",r=>r.Cpu);
        indicators["gpu"]=new("Видеокарта","\uE7F4",r=>Percent(r.Gpu),r=>r.Video?.Name??"Нет данных",r=>r.Gpu);
        indicators["ram"]=new("Память","\uE964",r=>MemoryText(r.Used),r=>$"{Percent(Ratio(r.Used,r.Total))}  ·  из {MemoryText(r.Total)}",r=>Ratio(r.Used,r.Total),true);
        indicators["vram"]=new("Видеопамять","\uE968",r=>MemoryText(r.VideoUsed),r=>$"{Percent(Ratio(r.VideoUsed,r.Video?.Capacity))}  ·  из {MemoryText(r.Video?.Capacity)}",r=>Ratio(r.VideoUsed,r.Video?.Capacity));
        indicators["net"]=new("Сеть","\uE839",r=>"↓ "+Speed(r.Down),r=>r.Port?.Name??"Нет подключения",r=>r.Down+r.Up);
        indicators["disk"]=new("Свободно","\uEDA2",r=>MemoryText(Drive(r)?.Free),r=>$"{Drive(r)?.Name}  из {MemoryText(Drive(r)?.Total)}",r=>Ratio(Drive(r)?.Total-Drive(r)?.Free,Drive(r)?.Total),true);
        indicators["battery"]=new("Батарея","\uE83F",r=>r.Battery,r=>r.Power,r=>int.TryParse(r.Battery.TrimEnd('%'),out int n)?n:null,true);
    }
    void StartWidgets(){PrepareWidgetsSession();DrawWidgets();StartSampling();}
    void PrepareWidgetsSession(){
        layout=WidgetOptions.Load(SharedLook.Root);
        editing=false;detail=widgetError="";latest=new();
        ConfigureIndicators();
        int session=epoch;
        readySignal=new(false,EventResetMode.AutoReset,CenterLink.ForecastReady);
        readyWatch=ThreadPool.RegisterWaitForSingleObject(readySignal,(_,_)=>Dispatcher.BeginInvoke(()=>{
            if(session!=epoch)return;
            LoadForecast();
        }),null,-1,false);
        LoadForecast();
    }
    static Forecast? ReadForecast(WidgetOptions config,string root){
        var point=config.Point;
        if(point==null)try{
            using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root,"modules","dock","settings.json")));
            point=json.RootElement.GetProperty("WeatherPoint").GetString();
        }catch(Exception){}
        return Forecast.Url(point) is string url?Forecast.Cached(root,url):null;
    }
    static bool SameForecast(Forecast? a,Forecast? b)=>a==null?b==null:b!=null&&
        a.Query==b.Query&&a.Updated==b.Updated&&a.Temperature==b.Temperature&&a.Feels==b.Feels&&a.Code==b.Code&&
        a.Humidity==b.Humidity&&a.Wind==b.Wind&&a.Rain==b.Rain&&a.Sunrise==b.Sunrise&&a.Sunset==b.Sunset&&
        a.Hours.SequenceEqual(b.Hours)&&a.Days.SequenceEqual(b.Days);
    async void LoadForecast(){
        int token=epoch,pass=++forecastRequest;var config=layout;
        if(!config.Has("weather")){weather=null;weatherLoading=false;return;}
        var root=SharedLook.Root;bool first=weather==null;
        weatherLoading=first;
        Forecast? next=null;
        try{next=await Task.Run(()=>ReadForecast(config,root));}catch(Exception){}
        if(token!=epoch||pass!=forecastRequest||!opened)return;
        bool changed=!SameForecast(weather,next)||weatherLoading;
        weather=next;weatherLoading=false;
        if(changed&&!editing&&detail is "" or "weather"&&!UpdateWeatherSlot())DrawWidgets(false);
    }
    void StopWidgets(){
        StopSampling();readyWatch?.Unregister(null);readyWatch=null;readySignal?.Dispose();readySignal=null;
        bindings.Clear();weatherSlot=null;histories.Clear();weather=null;weatherLoading=false;forecastRequest++;latest=new();
    }
    void StopSampling(){
        monitoring?.Cancel();monitoring?.Dispose();monitoring=null;
    }
    void StartSampling(){
        StopSampling();
        if(editing||!layout.Enabled)return;
        var config=layout;
        if(!indicators.Keys.Any(k=>config.Has(k)&&(k!="battery"||Telemetry.HasBattery)))return;
        var session=monitoring=new CancellationTokenSource();
        var token=session.Token;
        _=Task.Run(async ()=>{
            using var sampler=new Telemetry(config);
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
            try{
                do{
                    if(token.IsCancellationRequested)return;
                    var sample=sampler.Read();
                    await Dispatcher.InvokeAsync(()=>{
                        if(session!=monitoring)return;
                        bool first=latest.Devices.Length!=sample.Devices.Length||latest.Ports.Length!=sample.Ports.Length||latest.Drives.Length!=sample.Drives.Length||latest.Cores.Length!=sample.Cores.Length;
                        latest=sample;
                        foreach(var (key,indicator) in indicators)if(config.Has(key))Series(key).Add(indicator.Sample(sample));
                        if(first&&detail!="")DrawWidgets(false);
                        else foreach(var update in bindings)update(sample);
                    });
                }while(await timer.WaitForNextTickAsync(token));
            }catch(OperationCanceledException){}
        });
    }
    History Series(string key)=>histories.TryGetValue(key,out var h)?h:histories[key]=new();
    void Bind(Action<Reading> action){bindings.Add(action);action(latest);}
    void VisitWidget(string key){
        if(key!=""&&detail=="")RememberControl();
        detail=key;DrawWidgets();FocusControl(key==""?parentControl:"Назад");
        if(key=="")parentControl=null;
    }
    Button WidgetButton(string name,UIElement child,Action click){
        var b=kit.Button(name,click,"Icon",double.NaN,child);
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        b.VerticalContentAlignment=VerticalAlignment.Stretch;
        b.Padding=new Thickness(0);
        return b;
    }
    FrameworkElement Meter(string key,bool wide){
        var item=indicators[key];
        bool network=key=="net", capacity=item.Bar||key=="vram";
        Brush ink=key is "gpu" or "vram"?kit.Success:PanelLink;
        var title=kit.Label(item.Title,13,kit.Text,500);
        var value=kit.Label("—",network?(wide?24:20):MacMode?25:28,kit.Text,600);
        var hint=kit.Label("",13,kit.Text);
        var up=kit.Label("",network?(wide?24:18):12,kit.Text,600);
        if(network&&wide&&detail!=key){
            value.FontSize=16;up.FontSize=16;
            // Keep the entire transfer pair visible; detailed adapter and history
            // remain on the device page (also available via keyboard).
            var strip=Row((22,Glyph(item.Symbol,15,ink)),(8,Gap(1)),(0,title),(-1,value),(12,Gap(1)),(-1,up));
            UIElement summary=MacMode?new Border{Padding=new(10,8,10,8),CornerRadius=new(16),
                Background=PanelPlate,BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0),Child=strip}:strip;
            var compactButton=WidgetButton(item.Title,summary,()=>VisitWidget(key));compactButton.MinHeight=40;
            Bind(r=>{
                value.Text=item.Value(r);up.Text="↑ "+Speed(r.Up);
                System.Windows.Automation.AutomationProperties.SetHelpText(compactButton,$"{value.Text}, {up.Text}, {item.Hint(r)}");
            });
            return compactButton;
        }
        var header=Row((20,Glyph(item.Symbol,15,ink)),(8,Gap(1)),(0,title));
        var graph=new Sparkline(Series(key),ink,kit.Track,network,capacity){Height=capacity?8:MacMode?24:32,IsHitTestVisible=false};
        var pair=network&&wide?Row((0,value),(8,Gap(1)),(0,up)):null;
        var numbers=(UIElement?)pair??(network?Stack(value,up):value);
        var body=Stack(header,Gap(MacMode?4:8),numbers,Gap(3),hint,Gap(MacMode?5:8),graph);
        var card=new Border{Child=body,Padding=MacMode?new(10,8,10,8):new(4,8,4,8),BorderBrush=kit.Edge,
            Background=MacMode?PanelPlate:kit.Contrast?kit.Raised:Brushes.Transparent};
        card.CornerRadius=new(MacMode?18:16);card.BorderThickness=new Thickness(kit.Contrast?1:0);
        var tile=detail==key?(FrameworkElement)card:WidgetButton(item.Title,card,()=>VisitWidget(key));
        Bind(r=>{
            value.Text=item.Value(r);hint.Text=item.Hint(r);
            if(network)up.Text="↑ "+Speed(r.Up);
            string description=network?$"{value.Text}, {up.Text}, {hint.Text}":$"{value.Text}, {hint.Text}";
            System.Windows.Automation.AutomationProperties.SetHelpText(tile,description);
            graph.Refresh();
        });
        return tile;
    }
    void DrawWidgets(bool transition=true){
        if(!opened)return;
        if(MacShelf){
            if(editing||detail!="")DrawMacWidgetPage(transition);
            else if(!firstFramePending&&(transition||!UpdateMacWidgets()))DrawInbox();
            return;
        }
        if(!inWidgets)return;Fit(BuildWidgetBody(),transition&&!firstFramePending);
    }
    StackPanel BuildWidgetBody(){
        ApplyPanelVisual();
        bindings.Clear();weatherSlot=null;
        var panel=Stack();
        var heading=detail=="weather"?"Прогноз":detail!=""?indicators[detail].Title:editing?"Настройка виджетов":DateTime.Today.ToString("dddd, dd MMMM");
        var home=detail==""&&!editing;
        UIElement headline=home
            ?Stack(kit.Label("Виджеты",MacMode?19:22,kit.Text,600),kit.Label(heading,13,kit.Secondary))
            :kit.Label(heading,18,kit.Text,600);
        panel.Children.Add(Row((detail==""&&!MacShelf? -1:40,detail==""&&!MacShelf?Gap(0):IconButton("Назад","\uE72B",()=>{if(!BackMacShelf())VisitWidget("");})),
            (0,headline),(-1,editing?kit.Button("Готово",()=>{editing=false;DrawWidgets();if(!reviewMode)StartSampling();},"Primary",32):
            IconButton("Настроить виджеты","\uE713",()=>{editing=true;detail="";StopSampling();DrawWidgets();}))));
        if(widgetError!="")panel.Children.Add(kit.Label(widgetError,12,kit.Error));
        if(editing)EditWidgets(panel);
        else if(!layout.Enabled)panel.Children.Add(Entry("\uE713","Включить виджеты в Hub",WidgetSettings));
        else if(detail=="weather")panel.Children.Add(MountedWeather(details:true));
        else if(detail!="")MeterDetails(panel,detail);
        else{
            AppendWidgetTiles(panel);
        }
        return panel;
    }
    void AppendWidgetTiles(StackPanel panel){
        int initialChildren=panel.Children.Count;
            string? first=null;bool systemHeading=false;
            void SystemHeading(){
                if(systemHeading)return;
                panel.Children.Add(Gap(6));panel.Children.Add(new Border{Height=1,Background=kit.Edge});panel.Children.Add(Gap(6));
                panel.Children.Add(kit.Label("Система",MacMode?15:17,kit.Text,600));systemHeading=true;
            }
            void Add(UIElement view){panel.Children.Add(Gap(8));panel.Children.Add(view);}
            // Keep the configured order, including disabled hardware. A final unpaired
            // tile gets the row instead of leaving a hole before the next full-width tile.
            UIElement Small(string key,bool rowWide)=>key=="weather"?MountedWeather(true):Meter(key,rowWide);
            void Flush(){if(first is string only){Add(Small(only,true));first=null;}}
            foreach(var key in layout.Order.Where(layout.Has)){
                if(key=="battery"&&!Telemetry.HasBattery)continue;
                if(MacMode&&Width<360){
                    Flush();if(key!="weather")SystemHeading();else systemHeading=false;Add(Small(key,true));
                }else if(layout.Wide.Contains(key)){
                    Flush();if(key!="weather")SystemHeading();else systemHeading=false;Add(key=="weather"?MountedWeather():Meter(key,true));
                }else if(first is null){if(key!="weather")SystemHeading();first=key;}
                else{Add(Row((0,Small(first,false)),(8,Gap(1)),(0,Small(key,false))));first=null;}
            }
            Flush();
            if(panel.Children.Count==initialChildren)Add(kit.Label("Добавьте виджеты в настройках",14,kit.Secondary));

    }
    void WidgetSettings(){
        if(CenterLink.Signal(CenterLink.WidgetSettings)||CenterLink.Launch("Hub","--widgets"))HidePanel(true);
        else{widgetError="Откройте настройки в GlassKit Hub";DrawWidgets();}
    }
    void SaveWidgets(WidgetOptions next){
        try{
            layout=next.Save(SharedLook.Root,layout);widgetError="";
            CenterLink.Signal(CenterLink.WidgetChange);LoadForecast();
            if(!editing){latest=new();histories.Clear();StartSampling();}
        }catch(Exception){widgetError="Не удалось сохранить настройки";}
        DrawWidgets();
    }
    void MeterDetails(StackPanel panel,string key){
        panel.Children.Add(Gap(10));panel.Children.Add(Meter(key,true));panel.Children.Add(Gap(12));
        void Line(string name,Func<Reading,string> read){
            var v=kit.Label("",14,null,550);v.TextWrapping=TextWrapping.Wrap;
            Bind(r=>v.Text=read(r));
            panel.Children.Add(Row((162,kit.Label(name,13,kit.Secondary)),(0,v)));panel.Children.Add(Gap(9));
        }
        switch(key){
            case "cpu":
                Line("Модель",r=>r.Processor);Line("Логических ядер",r=>r.Cores.Length.ToString());
                var cores=new System.Windows.Controls.Primitives.UniformGrid{Columns=4};
                for(int i=0;i<latest.Cores.Length;i++){
                    int j=i;var label=kit.Label("",12);label.Height=26;
                    Bind(r=>label.Text=j<r.Cores.Length?$"{j+1}   {Percent(r.Cores[j].Load)}":"—");
                    cores.Children.Add(label);
                }
                panel.Children.Add(cores);break;
            case "gpu":case "vram":
                Line("Загрузка GPU",r=>Percent(r.Gpu));Line("Выделено",r=>MemoryText(r.VideoUsed));
                Line("Всего выделенной",r=>MemoryText(r.Video?.Capacity));
                foreach(var d in latest.Devices)panel.Children.Add(Entry("\uE7F4",d.Name,()=>SaveWidgets(layout with{Video=d.Id}),null,latest.Video==d));
                break;
            case "ram":Line("Доступно",r=>MemoryText(r.Total-r.Used));Line("Физическая память",r=>MemoryText(r.Total));break;
            case "net":
                panel.Children.Add(Entry("\uE839","Автоматически",()=>SaveWidgets(layout with{Adapter=""}),null,layout.Adapter==""));
                foreach(var n in latest.Ports)panel.Children.Add(Entry("\uE839",n.Name,()=>SaveWidgets(layout with{Adapter=n.Id}),null,layout.Adapter==n.Id));
                break;
            case "disk":
                foreach(var d in latest.Drives){
                    var pick=Entry("\uEDA2",d.Name+"  "+d.Label,()=>SaveWidgets(layout with{Drive=d.Name}),
                        $"Занято {MemoryText(d.Total-d.Free)} · свободно {MemoryText(d.Free)} / {MemoryText(d.Total)}",Drive(latest)==d);
                    panel.Children.Add(Row((0,pick),(34,IconButton("Открыть в Проводнике","\uE8B7",()=>{
                        try{Process.Start(new ProcessStartInfo(d.Name){UseShellExecute=true})?.Dispose();}catch(Exception){}
                    }))));
                }
                break;
            case "battery":Line("Питание",r=>r.Power);break;
        }
    }
}
