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
        int size=MacMode?28:30;
        var badge=new Border{Width=size,Height=size,CornerRadius=new(size/2d),Background=on?PanelActive:PanelBadge,
            Child=Glyph(glyph,15,on?PanelActiveGlyph:kit.Secondary)};
        var b=kit.Button(title,action,"Ghost",MacMode?36:42,Row((size,badge),(7,Gap(1)),
            (0,Stack(kit.Label(title,14,null,550),kit.Label(hint,12,kit.Secondary))),(14,Glyph("\uE76C",10,kit.Muted))));
        b.Padding=new Thickness(3,0,2,0);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=kit.Tip(hint);return b;
    }
    Button Entry(string glyph,string name,Action action,string? subtitle=null,bool active=false){
        var b=kit.Button(name,action,"Ghost",subtitle==null?(MacMode?29:34):(MacMode?42:46),
            Row((25,Glyph(glyph,16,active?PanelLink:kit.Secondary)),(8,Gap(1)),
            (0,subtitle==null?kit.Label(name,13):Stack(kit.Label(name,14,null,550),kit.Label(subtitle,12,kit.Secondary))),
            (20,Glyph(active?"\uE73E":"\uE76C",12,active?PanelLink:kit.Muted))));
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.ToolTip=kit.Tip(name);return b;
    }
    UIElement Quick(string title,string icon,string path){
        bool night=path=="nightlight";
        var label=night?(UIElement)Stack(kit.Label(title,MacMode?13:14,null,550),kit.Label("Параметры Windows",11,kit.Secondary)):
            MacMode?(UIElement)Stack(kit.Label(title,13,null,550),kit.Label("Windows",11,kit.Secondary)):kit.Label(title,14,null,550);
        var b=kit.Button(title,()=>SystemPage(path),"Ghost",MacMode?36:40,
            Row((22,Glyph(icon,15,kit.Secondary)),(7,Gap(1)),(0,label),(14,Glyph("\uE8A7",10,kit.Muted))));
        b.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        string hint=night?"Открывает параметры Windows. Не переключает ночной свет.":"Открыть в параметрах Windows";
        b.ToolTip=kit.Tip(hint);if(night)System.Windows.Automation.AutomationProperties.SetHelpText(b,hint);return b;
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
        ApplyPanelVisual();
        var materialised=new Dictionary<string,UIElement>();
        foreach(var key in options.Order.Where(options.Has))if(resolve(key) is {} view)materialised.Add(key,view);
        var body=Stack(Row((0,kit.Label("Пункт управления",MacMode?16:21,null,600)),
            (36,materialised.ContainsKey("volume")?Gap(1):IconButton("Открыть Glass Audio","\uE9E9",Mixer)),
            (36,IconButton("Настройки","\uE713",Settings))));
        body.Children.Add(BuildWarningSlot());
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
            return new Border{Child=stack,Background=PanelPlate,CornerRadius=new(12),Padding=new(4,0,4,0),
                BorderThickness=new(kit.Contrast?1:0),BorderBrush=kit.Edge};
        }
        for(int i=0;i<runs.Length;i++){
            var section=Build(runs[i]);
            if(Width>=382&&Lane(runs[i])&&i+1<runs.Length&&Lane(runs[i+1]))
                section=Row((0,section),(8,Gap(1)),(0,Build(runs[++i])));
            if(i>0&&body.Children.Count>1){body.Children.Add(Gap(6));body.Children.Add(Rule());body.Children.Add(Gap(6));}
            else body.Children.Add(Gap(10));
            body.Children.Add(section);
        }
        if(materialised.Count==0){body.Children.Add(Gap(12));body.Children.Add(Entry("\uE713","Настроить блоки",Settings));}
        return body;
    }
    readonly Dictionary<string,ContentControl> homeSlots=new();
    readonly HashSet<string> dirtyParts=new();
    Border? warningSlot;
    ContentControl? detailSlot;
    StackPanel? mountedBody;
    string mountedPage="";
    Border BuildWarningSlot(){
        warningSlot=new Border();UpdateWarning();return warningSlot;
    }
    void UpdateWarning(){
        if(warningSlot==null)return;
        if(warning==""){warningSlot.Child=null;warningSlot.Visibility=Visibility.Collapsed;return;}
        var note=kit.Label(warning,12,kit.Warning);note.TextWrapping=TextWrapping.Wrap;
        warningSlot.Child=note;warningSlot.Visibility=Visibility.Visible;
    }
    UIElement MountedPart(string key){
        // Reserve a truthful, non-interactive entry while a provider is pending
        // or unavailable; a late response never has to regroup the home tree.
        var part=Part(key)??UnavailablePart(key);
        var host=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=part};
        homeSlots[key]=host;return host;
    }
    UIElement UnavailablePart(string key)=>kit.Label(key=="brightness"?(lightsLoading?"Проверяем дисплеи…":"Яркость недоступна"):(radioLoading?"Проверяем Bluetooth…":"Bluetooth недоступен"),13,kit.Secondary);
    void ReplaceSlot(ContentControl host,UIElement next){
        // Never guess a repeated label or steal focus from another window.
        var focus=!reviewMode&&opened&&IsActive&&host.IsKeyboardFocusWithin&&Keyboard.FocusedElement is Control old?
            GetMacFocus(old,Children<Control>(host)):null;
        host.Content=next;
        if(focus!=null&&!frame.IsKeyboardFocusWithin&&IsActive){
            host.ApplyTemplate();host.UpdateLayout();FindMacFocus(Children<Control>(host),focus)?.Focus();
        }
    }
    System.Windows.Threading.DispatcherOperation? queuedRefresh;
    void CancelQueuedRefresh(){queuedRefresh?.Abort();queuedRefresh=null;pending=pendingMedia=false;dirtyParts.Clear();}
    void ForgetPanel(){homeSlots.Clear();dirtyParts.Clear();mountedBody=null;detailSlot=null;warningSlot=null;}
    void Refresh(string? part=null){
        if(!opened||inWidgets||inNotifications||firstFramePending)return;
        if(part!=null)dirtyParts.Add(part);
        pending=true;
        if(Mouse.Captured!=null||Keyboard.FocusedElement is GlassSlider or System.Windows.Controls.Primitives.Thumb)return;
        if(reviewMode){FlushRefresh();return;}
        QueueRefresh();
    }
    void QueueRefresh(){
        if(queuedRefresh!=null)return;
        int token=epoch;
        queuedRefresh=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>{
            queuedRefresh=null;
            if(token!=epoch||!opened||inWidgets||inNotifications||firstFramePending)return;
            if(pending||pendingMedia){
                if(Mouse.Captured!=null||Keyboard.FocusedElement is GlassSlider or System.Windows.Controls.Primitives.Thumb)return;
                FlushRefresh();
            }
        }));
    }
    void FlushRefresh(){
        if(mountedBody==null||mountedPage!=page||!ReferenceEquals(scroll.Content,mountedBody)){Render();return;}
        if(pending){
            pending=false;
            UpdateWarning();
            if(page==""){
                foreach(var key in dirtyParts)if(homeSlots.TryGetValue(key,out var host))
                    ReplaceSlot(host,Part(key)??UnavailablePart(key));
            }else if(detailSlot!=null)ReplaceSlot(detailSlot,DetailBody());
            dirtyParts.Clear();
        }
        if(pendingMedia)RefreshMediaPart(false);
        // Coalesced provider updates remeasure once without transition or full
        // content replacement. Explicit navigation remains animated by Render.
        Fit(mountedBody,false);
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
        pending=pendingMedia=false;ForgetPanel();level=null;number=null;mediaHost=null;
        mountedPage=page;
        if(page==""){mountedBody=HomeBody(MountedPart);Fit(mountedBody,transition);return;}
        var body=mountedBody=Stack();
        string heading=page switch{"audio"=>"Вывод звука","input"=>"Вход звука","network"=>"Подключения","bt"=>"Bluetooth","media"=>"Медиасессии","screen"=>"Дисплеи","focus"=>"Фокус GlassKit",_=>""};
        body.Children.Add(Row((36,IconButton("Назад","\uE72B",()=>Go(""))),(6,Gap(1)),(0,kit.Label(heading,21,null,625)),(36,IconButton("Настройки","\uE713",Settings))));
        body.Children.Add(BuildWarningSlot());body.Children.Add(Gap(10));
        detailSlot=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,Content=DetailBody()};
        body.Children.Add(detailSlot);Fit(body,transition);
    }
    StackPanel DetailBody(){
        var body=Stack();
        switch(page){
            case "audio":
                foreach(var device in sound.Outputs){
                    string kind=device.Form switch{1=>"Динамики",3=>"Наушники",5=>"Гарнитура",9=>"Цифровой выход",_=>"Аудиовыход"};
                    body.Children.Add(StableAction(Entry(device.Form==3?"\uE7F6":"\uE767",device.Name,()=>Pick(device.Id),kind,device.Id==sound.Default),"audio:"+device.Id));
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
        return body;
    }
    static Button StableAction(Button button,string id){System.Windows.Automation.AutomationProperties.SetAutomationId(button,id);return button;}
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
    UIElement SectionHeading(string title,UIElement? trailing=null)=>Row((0,kit.Label(title,MacMode?15:16,null,600)),(-1,trailing??Gap(1)));
    UIElement CapsuleRail(Button leading,GlassSlider slider){
        slider.Capsule=MacMode;slider.OpticalCapsule=MacMode;slider.Height=MacMode?28:30;slider.Foreground=PanelLink;slider.VerticalAlignment=VerticalAlignment.Center;
        leading.Width=30;leading.Height=30;
        // The icon has its own hit target; every point of the real slider remains reachable.
        return Row((30,leading),(4,Gap(1)),(0,slider));
    }
    UIElement DisplaySection(GlassSlider slider,TextBlock percent,Action choose){
        return Stack(SectionHeading("Дисплей",percent),Gap(2),
            CapsuleRail(IconButton("Выбрать дисплей","\uE706",choose),slider));
    }
    UIElement AudioSection(GlassSlider slider,TextBlock percent,bool muted,string device,Action mute,Action pick,Action mixer){
        var link=kit.Button("Открыть микшер",mixer,"Ghost",32,kit.Label("Микшер  ›",12,PanelTextLink,550));
        var meters=Row((0,CapsuleRail(IconButton(muted?"Включить звук":"Выключить звук",muted?"\uE74F":"\uE767",mute),slider)),(42,percent));
        return Stack(SectionHeading("Звук",link),meters,Entry("\uE7F6",device,pick),InputEntry());
    }
    UIElement VolumeBlock(){
        level=null;number=null;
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
    static (string Title,string Detail,string Glyph,bool Online,string Profile) ReadConnection(){
        try{
            var p=NetworkInformation.GetInternetConnectionProfile();
            if(p!=null){
                bool wifi=p.IsWlanConnectionProfile;
                string name=p.ProfileName;
                if(wifi)try{name=p.WlanConnectionProfileDetails.GetConnectedSsid();}catch(Exception){}
                string signal=wifi&&p.GetSignalBars() is byte n?$" · {n}/5":"";
                string type=wifi?"Wi-Fi":p.NetworkAdapter?.IanaInterfaceType==6?"Ethernet":"Сеть";
                bool internet=p.GetNetworkConnectivityLevel()==NetworkConnectivityLevel.InternetAccess;
                return (type+signal,internet?(wifi?name:"Подключено"):"Без интернета",wifi?"\uE701":"\uE839",internet,p.ProfileName);
            }
        }catch(Exception){}
        return ("Сеть","Нет подключения","\uE839",false,"");
    }
    (string Title,string Detail,string Glyph,bool Online,string Profile) connection=("Сеть","Проверка подключения…","\uE839",false,"");
    int connectionRequest;
    (string Title,string Detail,string Glyph,bool Online,string Profile) Connection()=>connection;
    async void LoadConnection(int token){
        int pass=++connectionRequest;
        var next=await Task.Run(ReadConnection);
        if(token!=epoch||pass!=connectionRequest||!opened)return;
        bool changed=next!=connection;connection=next;
        if(changed&&page is "" or "network")Refresh("network");
        InitialReady(token,OpeningProvider.Network);
    }
    Button NetworkTile(){
        var n=Connection();return StableAction(Tile(n.Glyph,n.Title,n.Detail,()=>{Go("network");LoadNetworks();},n.Online),"center:network");
    }
}
