using Windows.Devices.Radios;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
namespace GlassKit.ControlCenter;

sealed partial class Center
{
    readonly IWireless wifi=new Wireless();
    AccessPoint[] networks=[];
    Radio? radio;
    BluetoothRefreshSession? pairedSession;
    BluetoothRefreshSession PairedSession=>pairedSession??=new(ct=>Task.Run(()=>BluetoothInventory.Read(ct),ct),()=>{
        if(BluetoothPanelVisible)Refresh("bluetooth");
    });
    readonly System.Windows.Threading.DispatcherTimer pairedTimer=new(){Interval=TimeSpan.FromSeconds(8)};
    bool pairedTimerBound;
    BluetoothRead paired=>PairedSession.Current;
    bool pairedLoading=>PairedSession.Loading;
    bool BluetoothPanelVisible=>opened&&!reviewMode&&!inWidgets&&!inNotifications&&(page=="bt"||page==""&&options.Has("bluetooth"));
    void SyncBluetoothVisibility(){
        if(reviewMode)return;
        if(!pairedTimerBound){
            pairedTimerBound=true;pairedTimer.Tick+=(_,_)=>{if(BluetoothPanelVisible&&IsVisible)_=PairedSession.Refresh();};
        }
        if(BluetoothPanelVisible){
            if(!pairedTimer.IsEnabled)pairedTimer.Start();
            _=PairedSession.SetVisible(true);
        }else{
            pairedTimer.Stop();if(pairedSession!=null)_=pairedSession.SetVisible(false);
        }
    }
    string? ConnectedBluetooth=>paired.Rows.FirstOrDefault(x=>x.Connected==true)?.Name;
    List<ILight> lights=[];
    int screen;
    bool lightsLoading,radioLoading;
    readonly ProviderRequests networkRequests=new();
    LatestValueWriter<ILight>? lightWriter;
    ILight? activeLight;
    GlassSlider? brightnessSlider;
    TextBlock? brightnessNumber;
    void FinishLightWrite(LatestValueWriter<ILight> writer,int token,ILight display,long request,Exception? error){
        Dispatcher.BeginInvoke(()=>{
            if(!opened||epoch!=token||writer!=lightWriter||!writer.IsLatest(display,request))return;
            if(error!=null){Error("Яркость дисплея недоступна");return;}
            if(page=="screen"){Refresh();return;}
            if(page==""&&display==activeLight&&brightnessSlider is {} slider&&brightnessNumber is {} text&&!slider.IsMouseCaptureWithin){
                slider.Value=display.Value;text.Text=$"{display.Value}%";
            }
        });
    }
    void StartDevices(int sessionId){
        if(options.Has("bluetooth")||page=="bt"){radioLoading=true;LoadRadio(sessionId);}
        SyncBluetoothVisibility();
        if(options.Has("brightness")){
            LatestValueWriter<ILight>? writer=null;
            writer=new((display,value)=>display.Set(value),(display,request,error)=>FinishLightWrite(writer!,sessionId,display,request,error));
            lightWriter=writer;lightsLoading=true;LoadLights(sessionId);
        }
    }
    void StopDevices(){
        if(radio!=null)try{radio.StateChanged-=RadioChanged;}catch(Exception){}
        radio=null;pairedTimer.Stop();if(pairedSession!=null)_=pairedSession.SetVisible(false);networks=[];lightsLoading=radioLoading=false;
        var old=lights;lights=[];screen=0;
        activeLight=null;brightnessSlider=null;brightnessNumber=null;
        var writer=lightWriter;lightWriter=null;
        var drained=writer?.Close()??Task.CompletedTask;
        _=Task.Run(async ()=>{await drained;old.ForEach(l=>l.Dispose());});
    }
    async void LoadLights(int token){
        try{
            var found=await Task.Run(DisplayLight.Discover);
            if(epoch!=token){found.ForEach(l=>l.Dispose());return;}
            bool changed=found.Count!=lights.Count||found.Count!=0;lights=found;if(changed&&page is "" or "screen")Refresh("brightness");
        }catch(Exception){}finally{if(token==epoch&&opened){lightsLoading=false;if(page is "" or "screen")Refresh("brightness");}InitialReady(token,OpeningProvider.Lights);}
    }
    UIElement? LightBlock(){
        if(lights.Count==0)return null;
        var display=activeLight=lights[screen];
        var text=brightnessNumber=kit.Label($"{display.Value}%",13,kit.Secondary,600);
        text.HorizontalAlignment=HorizontalAlignment.Right;
        var slider=brightnessSlider=kit.Slider("Яркость",display.Value,n=>text.Text=$"{n:0}%");
        int token=epoch;
        void Commit(){if(opened&&epoch==token&&lightWriter is {} writer)writer.Enqueue(display,(int)slider.Value);}
        slider.LostMouseCapture+=(_,_)=>Commit();slider.KeyUp+=(_,_)=>Commit();slider.MouseWheel+=(_,_)=>Commit();
        return DisplaySection(slider,text,()=>Go("screen"));
    }
    void Screens(StackPanel panel){
        for(int i=0;i<lights.Count;i++){
            int index=i;
            panel.Children.Add(Entry("\uE7F4",lights[i].Label,()=>{screen=index;Go("");},lights[i].Value+"%",i==screen));
        }
    }
    async void LoadRadio(int token){
        try{
            var radios=await Radio.GetRadiosAsync();
            if(token!=epoch)return;
            radio=radios.FirstOrDefault(x=>x.Kind==RadioKind.Bluetooth);
            if(radio==null)return;
            radio.StateChanged+=RadioChanged;if(page is "" or "bt")Refresh("bluetooth");
        }catch(Exception){}finally{if(token==epoch&&opened){radioLoading=false;if(page is "" or "bt")Refresh("bluetooth");}InitialReady(token,OpeningProvider.Radio);}
    }
    void RadioChanged(Radio sender,object args)=>Dispatcher.BeginInvoke(()=>{
        if(sender!=radio)return;
        if(pairedSession!=null)_=pairedSession.Invalidate();
        if(BluetoothPanelVisible)Refresh("bluetooth");
    });
    void LoadPaired(){if(BluetoothPanelVisible)_=PairedSession.Refresh(true);}
    static T[] DistinctDeviceIdentities<T>(IEnumerable<T> items,Func<T,string> identity)=>items.DistinctBy(identity).ToArray();
    bool EnabledRadio{get{try{return radio?.State==RadioState.On;}catch(Exception){return false;}}}
    UIElement? BluetoothTile(){
        return StableAction(Tile("\uE702","Bluetooth",radio==null?(radioLoading?"Проверяем…":"Устройства"):EnabledRadio?ConnectedBluetooth??"Включён":"Выключен",
            ()=>{Go("bt");LoadPaired();},EnabledRadio),"center:bluetooth");
    }
    async void SwitchRadio(){
        var r=radio;
        if(r==null)return;
        try{
            var target=EnabledRadio?RadioState.Off:RadioState.On;
            if(await Radio.RequestAccessAsync()!=RadioAccessStatus.Allowed||radio!=r||
                await r.SetStateAsync(target)!=RadioAccessStatus.Allowed)throw new IOException();
            if(radio==r)Refresh("bluetooth");
        }catch(Exception){if(radio==r)Error("Управление доступно в параметрах Bluetooth");}
    }
    void BluetoothList(StackPanel panel){
        if(radio!=null)panel.Children.Add(Entry("\uE702",EnabledRadio?"Выключить Bluetooth":"Включить Bluetooth",SwitchRadio));
        bool radioOff=false;try{radioOff=radio?.State is RadioState.Off or RadioState.Disabled;}catch(Exception){}
        foreach(var reading in paired.Rows){
            var row=radioOff?reading with{Connected=false,Battery=null}:reading;
            var name=kit.Label(row.Name,14,null,550);name.TextTrimming=TextTrimming.CharacterEllipsis;
            var state=kit.Label(row.Subtitle,12,kit.Secondary);state.TextWrapping=TextWrapping.Wrap;
            var item=Row((25,Glyph("\uE702",16,row.Connected==true?PanelLink:kit.Secondary)),(8,Gap(1)),(0,Stack(name,state)));
            item.Margin=new Thickness(4,5,4,5);item.ToolTip=row.Name;
            System.Windows.Automation.AutomationProperties.SetName(item,row.Name+". "+row.Subtitle);panel.Children.Add(item);
        }
        string? hint=pairedLoading?"Проверяем сопряжённые устройства…":paired.Unavailable?"Не удалось прочитать список устройств":
            paired.Partial?"Windows вернула неполный список":paired.Rows.Length==0?"Нет сопряжённых устройств":null;
        if(hint!=null)panel.Children.Add(kit.Label(hint,12,kit.Secondary));
        panel.Children.Add(StableAction(Entry("\uE72C","Обновить список",LoadPaired),"bluetooth:refresh"));
        panel.Children.Add(StableAction(Entry("\uE713","Параметры Bluetooth в Windows",()=>SystemPage("bluetooth"),"Добавление и управление устройствами"),"bluetooth:settings"));
    }
    async void LoadNetworks(){
        int token=epoch,pass=networkRequests.Begin();
        try{var items=await Task.Run(wifi.List);if(networkRequests.IsCurrent(pass,token,epoch,opened)){networks=items;if(page=="network")Refresh("network");}}
        catch(Exception){if(networkRequests.IsCurrent(pass,token,epoch,opened)){networks=[];if(page=="network")Refresh("network");}}
    }
    async void Connect(AccessPoint item){
        if(!item.Connected&&item.Profile==""){SystemPage("network-wifi");return;}
        int token=epoch;
        try{
            await Task.Run(()=>wifi.Change(item));await Task.Delay(1300);
            if(epoch==token)LoadNetworks();
        }catch(Exception){if(epoch==token)Error("Проверьте разрешения Wi-Fi в Windows");}
    }
    void Networks(StackPanel panel){
        var n=Connection();
        // Provider profile was acquired off the dispatcher with connection.
        string profile=n.Profile.Length!=0&&n.Profile!=n.Title?n.Profile+" · "+n.Detail:n.Detail;
        panel.Children.Add(Entry(n.Glyph,n.Title,()=>SystemPage("network-status"),profile,n.Online));
        foreach(var item in networks){
            string info=$"{item.Signal}% · "+(item.Secure?"Защищена":"Открытая")+" · "+
                (item.Connected?"Отключить":item.Profile==""?"В Windows":"Подключить");
            panel.Children.Add(Entry("\uE701",item.Name,()=>Connect(item),info,item.Connected));
        }
        panel.Children.Add(Entry("\uE72C","Обновить список Wi-Fi",LoadNetworks));
        panel.Children.Add(Entry("\uE713","Параметры сети Windows",()=>SystemPage("network-status")));
    }
}
