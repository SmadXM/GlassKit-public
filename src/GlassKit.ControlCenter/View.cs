using Windows.Networking.Connectivity;
using System.Windows.Media.Animation;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    TextBlock Glyph(string glyph,double size=17,Brush? color=null){
        var icon=kit.Label(glyph,size,color??kit.Text);icon.FontFamily=new("Segoe Fluent Icons, Segoe MDL2 Assets");
        icon.HorizontalAlignment=HorizontalAlignment.Center;return icon;
    }
    Button IconButton(string name,string glyph,Action action,double size=17){
        var b=kit.Button(name,action,"Icon",32,Glyph(glyph,size));b.ToolTip=kit.Tip(name);return b;
    }
    Button Tile(string glyph,string title,string hint,Action action,bool on=false){
        var badge=new Border{Width=28,Height=28,CornerRadius=new(14),Background=on?kit.Selection:kit.Inset,
            Child=Glyph(glyph,15,on?kit.Accent:kit.Secondary)};
        var b=kit.Button(title,action,"Ghost",44,Row((30,badge),(8,Gap(1)),
            (0,Stack(kit.Label(title,15,null,550),kit.Label(hint,13,kit.Secondary))),(14,Glyph("\uE76C",10,kit.Muted))));
        b.Padding=new Thickness(5,0,3,0);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=kit.Tip(hint);return b;
    }
    Button Entry(string glyph,string name,Action action,string? subtitle=null,bool active=false){
        var b=kit.Button(name,action,"Ghost",subtitle==null?36:50,
            Row((25,Glyph(glyph,16,active?kit.Accent:kit.Secondary)),(8,Gap(1)),
            (0,subtitle==null?kit.Label(name,13):Stack(kit.Label(name,15,null,550),kit.Label(subtitle,13,kit.Text))),
            (20,Glyph(active?"\uE73E":"\uE76C",12,active?kit.Accent:kit.Muted))));
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=kit.Tip(name);return b;
    }
    UIElement Quick(string title,string icon,string path){
        var b=kit.Button(title,()=>SystemPage(path),"Ghost",44,
            Row((20,Glyph(icon,15,kit.Accent)),(8,Gap(1)),(0,kit.Label(title,13,null,550)),(14,Glyph("\uE8A7",10,kit.Muted))));
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=kit.Tip("Открыть в параметрах Windows");return b;
    }
    Border Rule()=>new(){Height=1,Background=kit.Edge,IsHitTestVisible=false};
    UIElement? Part(string key)=>key switch{
        "network"=>NetworkTile(),"bluetooth"=>BluetoothTile(),
        "quiet"=>FocusTile(),"night"=>Quick("Ночной свет","\uE706","nightlight"),
        "brightness"=>LightBlock(),"volume"=>VolumeBlock(),"media"=>BuildMediaHost(),_=>null};
    // Only consecutive siblings are grouped. An existing personalised order is never normalised.
    internal static string[][] GroupBlocks(IEnumerable<string> sequence){
        static int Lane(string id)=>id is "network" or "bluetooth"?1:id is "quiet" or "night"?2:0;
        var runs=new List<List<string>>();
        foreach(var id in sequence){
            if(runs.Count==0||Lane(id)==0||Lane(runs[^1][0])!=Lane(id))runs.Add([]);
            runs[^1].Add(id);
        }
        return runs.Select(x=>x.ToArray()).ToArray();
    }
    StackPanel HomeBody(Func<string,UIElement?> resolve){
        var materialised=new Dictionary<string,UIElement>();
        foreach(var key in options.Order.Where(options.Has))if(resolve(key) is {} view)materialised.Add(key,view);
        var body=Stack(Row((0,kit.Label("Пункт управления",MacMode?18:26,null,600)),
            (36,materialised.ContainsKey("volume")?Gap(1):IconButton("Открыть Glass Audio","\uE9E9",Mixer)),
            (36,IconButton("Настройки","\uE713",Settings))));
        if(warning!=""){var note=kit.Label(warning,12,kit.Warning);note.TextWrapping=TextWrapping.Wrap;body.Children.Add(note);}
        if(MacMode)return AppendMacHome(body,materialised);
        var runs=GroupBlocks(options.Order.Where(materialised.ContainsKey));
        bool Lane(string[] run)=>run[0] is "network" or "bluetooth" or "quiet" or "night";
        UIElement Build(string[] run){
            if(!Lane(run))return materialised[run[0]];
            bool connections=run[0] is "network" or "bluetooth";var stack=Stack();
            foreach(var key in run){
                if(stack.Children.Count>0)stack.Children.Add(connections?Rule():Gap(8));
                stack.Children.Add(materialised[key]);
            }
            if(!connections)return stack;
            // Grouping is spatial; the window already provides the material. No second glass shell.
            return new Border{Child=stack,Background=kit.ContentPlate,CornerRadius=new(12),Padding=new(4,0,4,0),
                BorderThickness=new(kit.Contrast?1:0),BorderBrush=kit.Edge};
        }
        for(int i=0;i<runs.Length;i++){
            var section=Build(runs[i]);
            if(Width>=382&&Lane(runs[i])&&i+1<runs.Length&&Lane(runs[i+1]))
                section=Row((0,section),(8,Gap(1)),(0,Build(runs[++i])));
            if(i>0&&body.Children.Count>1){body.Children.Add(Gap(8));body.Children.Add(Rule());body.Children.Add(Gap(8));}
            else body.Children.Add(Gap(16));
            body.Children.Add(section);
        }
        if(materialised.Count==0){body.Children.Add(Gap(12));body.Children.Add(Entry("\uE713","Настроить блоки",Settings));}
        return body;
    }
    System.Windows.Threading.DispatcherOperation? queuedRefresh;
    void CancelQueuedRefresh(){queuedRefresh?.Abort();queuedRefresh=null;pending=pendingMedia=false;}
    void Refresh(){
        if(!opened||inWidgets||inNotifications||firstFramePending)return;
        if(Mouse.Captured!=null||Keyboard.FocusedElement is GlassSlider or System.Windows.Controls.Primitives.Thumb){pending=true;return;}
        if(reviewMode){Render();return;}
        pending=true;QueueRefresh();
    }
    void QueueRefresh(){
        if(queuedRefresh!=null)return;
        int token=epoch;
        queuedRefresh=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>{
            queuedRefresh=null;
            if(token!=epoch||!opened||inWidgets||inNotifications||firstFramePending)return;
            if(pending){
                if(Mouse.Captured!=null||Keyboard.FocusedElement is GlassSlider or System.Windows.Controls.Primitives.Thumb)return;
                Render();
            }else if(pendingMedia)RefreshMediaPart();
        }));
    }
    bool pending;
    void SchedulePending(){
        if(!pending&&!pendingMedia)return;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input,new Action(()=>{
            if(!opened||reviewMode||inWidgets||inNotifications)return;
            QueueRefresh();
        }));
    }
    void Render(bool transition=false){
        if(inWidgets||inNotifications)return;
        pending=pendingMedia=false;level=null;number=null;mediaHost=null;
        if(page==""){Fit(HomeBody(Part),transition);return;}
        var body=Stack();
        string heading=page switch{"audio"=>"Вывод звука","input"=>"Вход звука","network"=>"Подключения","bt"=>"Bluetooth","media"=>"Медиасессии","screen"=>"Дисплеи","focus"=>"Фокус GlassKit",_=>""};
        body.Children.Add(Row((36,IconButton("Назад","\uE72B",()=>Go(""))),(6,Gap(1)),(0,kit.Label(heading,21,null,625)),(36,IconButton("Настройки","\uE713",Settings))));
        if(warning!=""){var note=kit.Label(warning,12,kit.Warning);note.TextWrapping=TextWrapping.Wrap;body.Children.Add(note);}
        {
            body.Children.Add(Gap(10));
            switch(page){
                case "audio":
                    foreach(var device in sound.Outputs){
                        string kind=device.Form switch{1=>"Динамики",3=>"Наушники",5=>"Гарнитура",9=>"Цифровой выход",_=>"Аудиовыход"};
                        body.Children.Add(Entry(device.Form==3?"\uE7F6":"\uE767",device.Name,()=>Pick(device.Id),kind,device.Id==sound.Default));
                    }
                    body.Children.Add(Entry("\uE713","Параметры звука Windows",()=>SystemPage("sound")));
                    body.Children.Add(Entry("\uE9E9","Открыть Glass Audio",Mixer));break;
                case "input":InputList(body);break;
                case "media":MediaList(body);break;
                case "network":Networks(body);break;
                case "bt":BluetoothList(body);break;
                case "screen":Screens(body);break;
                case "focus":FocusBody(body);break;
            }
        }
        Fit(body,transition);
    }
    int bodySwaps;
    void Fit(StackPanel body,bool transition){
        // Measure the destination before exposing it. A native Auto scrollbar changes
        // the available width while the viewport is still animating from the old size.
        double inner=Width-frame.Padding.Left-frame.Padding.Right-2;
        double inset=frame.Padding.Top+frame.Padding.Bottom+2;
        double max=SystemParameters.WorkArea.Height-35;
        bool hasMonitor=Work(out var mi);
        if(hasMonitor)max=(mi.Work.B-mi.Work.T)/ScaleFactor-35;
        if(MacMode&&AvailableAnchorHeight() is int pixels)max=Math.Min(max,pixels/ScaleFactor-12);
        else if(inWidgets&&LiveTray&&hasMonitor&&GetWindowRect(tray,out var anchor))
            max=Math.Min(max,(anchor.T-mi.Work.T)/ScaleFactor-20);
        max=Math.Max(100,max);
        body.Margin=new Thickness(0);body.Measure(new Size(inner,double.PositiveInfinity));
        longList=body.DesiredSize.Height+inset>max;
        if(longList){
            body.Margin=new Thickness(0,0,10,0);
            body.Measure(new Size(inner,double.PositiveInfinity));
        }
        double height=Math.Clamp(Math.Ceiling(body.DesiredSize.Height+inset),68,max);
        if(!longList)rail.Visibility=Visibility.Collapsed;
        if(Math.Abs(targetHeight-height)>.1){
            double old=Height;targetHeight=height;
            Height=height;
            BeginAnimation(HeightProperty,IsVisible&&!firstFramePending&&kit.Motion&&transition?Curve(old,height,Tokens.Open):null);
            if(!reviewMode&&tray==0&&IsVisible)Position();
        }
        if(transition&&kit.Motion)body.BeginAnimation(OpacityProperty,Curve(.15,1,Tokens.Open));
        if(!ReferenceEquals(scroll.Content,body)){scroll.Content=body;bodySwaps++;}
        if(transition||!longList)scroll.ScrollToTop();
    }
    GlassSlider? level;
    TextBlock? number;
    bool syncing;
    void SyncLevel(int n){
        if(level==null||number==null||level.IsMouseCaptureWithin||level.IsKeyboardFocusWithin)return;
        syncing=true;level.Value=n;number.Text=n+"%";syncing=false;
    }
    UIElement SectionHeading(string title,UIElement? trailing=null)=>Row((0,kit.Label(title,18,null,600)),(-1,trailing??Gap(1)));
    UIElement CapsuleRail(Button leading,GlassSlider slider){
        slider.Capsule=true;slider.Height=34;slider.VerticalAlignment=VerticalAlignment.Center;
        leading.Width=32;leading.Height=32;
        // The icon has its own hit target; every point of the real slider remains reachable.
        return Row((34,leading),(4,Gap(1)),(0,slider));
    }
    UIElement DisplaySection(GlassSlider slider,TextBlock percent,Action choose){
        return Stack(SectionHeading("Дисплей",percent),Gap(2),
            CapsuleRail(IconButton("Выбрать дисплей","\uE706",choose),slider));
    }
    UIElement AudioSection(GlassSlider slider,TextBlock percent,bool muted,string device,Action mute,Action pick,Action mixer){
        var link=kit.Button("Открыть микшер",mixer,"Ghost",32,kit.Label("Микшер  ›",13,kit.Accent,550));
        var meters=Row((0,CapsuleRail(IconButton(muted?"Включить звук":"Выключить звук",muted?"\uE74F":"\uE767",mute),slider)),(42,percent));
        return Stack(SectionHeading("Звук",link),meters,Entry("\uE7F6",device,pick),InputEntry());
    }
    UIElement VolumeBlock(){
        if(sound.Master is not {} a)return Stack(SectionHeading("Звук",IconButton("Открыть микшер","\uE9E9",Mixer)),Entry("\uE767","Вывод звука",()=>Go("audio")),InputEntry());
        var id=sound.Default;
        var text=number=kit.Label(a.Level+"%",13,kit.Secondary,600);text.HorizontalAlignment=HorizontalAlignment.Right;
        level=kit.Slider("Громкость",a.Level,v=>{
            if(syncing)return;text.Text=$"{v:0}%";engine?.SetMaster(id,()=>true,(int)v,null);
        });
        return AudioSection(level,text,a.Muted,a.Actual,()=>engine?.SetMaster(id,()=>true,null,!a.Muted),()=>Go("audio"),Mixer);
    }
    async void Pick(string id){
        var session=epoch;
        try{
            if(id!=sound.Default)await Task.Run(()=>DefaultOutput.Select(id));
            if(session==epoch){engine?.Refresh();Go("");}
        }catch(Exception){if(session==epoch)Error("Выберите устройство в параметрах звука Windows.");}
    }
    static (string Title,string Detail,string Glyph,bool Online) ReadConnection(){
        try{
            var p=NetworkInformation.GetInternetConnectionProfile();
            if(p!=null){
                bool wifi=p.IsWlanConnectionProfile;
                string name=p.ProfileName;
                if(wifi)try{name=p.WlanConnectionProfileDetails.GetConnectedSsid();}catch(Exception){}
                string signal=wifi&&p.GetSignalBars() is byte n?$" · {n}/5":"";
                string type=wifi?"Wi-Fi":p.NetworkAdapter?.IanaInterfaceType==6?"Ethernet":"Сеть";
                bool internet=p.GetNetworkConnectivityLevel()==NetworkConnectivityLevel.InternetAccess;
                return (type+signal,internet?(wifi?name:"Подключено"):"Без интернета",wifi?"\uE701":"\uE839",internet);
            }
        }catch(Exception){}
        return ("Сеть","Нет подключения","\uE839",false);
    }
    (string Title,string Detail,string Glyph,bool Online) connection=("Сеть","Проверка подключения…","\uE839",false);
    int connectionRequest;
    (string Title,string Detail,string Glyph,bool Online) Connection()=>connection;
    async void LoadConnection(int token){
        int pass=++connectionRequest;
        var next=await Task.Run(ReadConnection);
        if(token!=epoch||pass!=connectionRequest||!opened)return;
        bool changed=next!=connection;connection=next;
        if(changed&&page is "" or "network")Refresh();
        InitialReady(token,OpeningProvider.Network);
    }
    Button NetworkTile(){
        var n=Connection();return Tile(n.Glyph,n.Title,n.Detail,()=>{Go("network");LoadNetworks();},n.Online);
    }
}
