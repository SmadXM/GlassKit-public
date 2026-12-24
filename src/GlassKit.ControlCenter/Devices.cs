using Windows.Devices.Radios;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
namespace GlassKit.ControlCenter;

sealed partial class Center
{
    readonly IWireless wifi=new Wireless();
    AccessPoint[] networks=[];
    Radio? radio;
    DeviceInformation[] paired=[];
    List<ILight> lights=[];
    int screen;
    bool Connected(DeviceInformation d)=>d.Properties.TryGetValue("System.Devices.Aep.IsConnected",out object? v)&&v is true;
    void StartDevices(int sessionId){
        if(options.Has("bluetooth"))LoadRadio(sessionId);
        if(options.Has("brightness"))LoadLights(sessionId);
    }
    void StopDevices(){
        if(radio!=null)try{radio.StateChanged-=RadioChanged;}catch(Exception){}
        radio=null;paired=[];networks=[];
        var old=lights;lights=[];screen=0;
        _=Task.Run(()=>old.ForEach(l=>l.Dispose()));
    }
    async void LoadLights(int token){
        try{
            var found=await Task.Run(DisplayLight.Discover);
            if(epoch!=token){found.ForEach(l=>l.Dispose());return;}
            bool changed=found.Count!=lights.Count||found.Count!=0;lights=found;if(changed&&page is "" or "screen")Refresh();
        }catch(Exception){}finally{InitialReady(token,OpeningProvider.Lights);}
    }
    UIElement? LightBlock(){
        if(lights.Count==0)return null;
        var display=lights[screen];
        var text=kit.Label($"{display.Value}%",13,kit.Secondary,600);
        text.HorizontalAlignment=HorizontalAlignment.Right;
        var slider=kit.Slider("Яркость",display.Value,n=>text.Text=$"{n:0}%");
        int token=epoch;
        async void Commit(){
            int value=(int)slider.Value;
            try{await Task.Run(()=>display.Set(value));if(epoch==token)Refresh();}
            catch(Exception){if(epoch==token)Error("Яркость дисплея недоступна");}
        }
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
            radio.StateChanged+=RadioChanged;if(page is "" or "bt")Refresh();LoadPaired();
        }catch(Exception){}finally{InitialReady(token,OpeningProvider.Radio);}
    }
    void RadioChanged(Radio sender,object args)=>Dispatcher.BeginInvoke(()=>{if(sender==radio){if(page is "" or "bt")Refresh();LoadPaired();}});
    async void LoadPaired(){
        int token=epoch;
        try{
            var props=new[]{"System.Devices.Aep.IsConnected","System.Devices.Aep.Bluetooth.Le.BatteryLevel"};
            var list=await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true),props,DeviceInformationKind.AssociationEndpoint);
            var le=await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),props,DeviceInformationKind.AssociationEndpoint);
            if(token==epoch){
                var before=paired.FirstOrDefault(Connected)?.Name;
                paired=list.Concat(le).Where(d=>!string.IsNullOrWhiteSpace(d.Name)).OrderByDescending(Connected).DistinctBy(d=>d.Name).ToArray();
                if(page=="bt"||page==""&&before!=paired.FirstOrDefault(Connected)?.Name)Refresh();
            }
        }catch(Exception){}
    }
    bool EnabledRadio{get{try{return radio?.State==RadioState.On;}catch(Exception){return false;}}}
    UIElement? BluetoothTile(){
        if(radio==null)return null;
        return Tile("\uE702","Bluetooth",EnabledRadio?paired.FirstOrDefault(Connected)?.Name??"Включён":"Выключен",
            ()=>{Go("bt");LoadPaired();},EnabledRadio);
    }
    async void SwitchRadio(){
        var r=radio;
        if(r==null)return;
        try{
            var target=EnabledRadio?RadioState.Off:RadioState.On;
            if(await Radio.RequestAccessAsync()!=RadioAccessStatus.Allowed||radio!=r||
                await r.SetStateAsync(target)!=RadioAccessStatus.Allowed)throw new IOException();
            Refresh();
        }catch(Exception){if(radio==r)Error("Управление доступно в параметрах Bluetooth");}
    }
    void BluetoothList(StackPanel panel){
        if(radio!=null)panel.Children.Add(Entry("\uE702",EnabledRadio?"Выключить Bluetooth":"Включить Bluetooth",SwitchRadio));
        foreach(var d in paired){
            var state=Connected(d)&&EnabledRadio?"Подключено":"Сопряжено";
            if(d.Properties.TryGetValue("System.Devices.Aep.Bluetooth.Le.BatteryLevel",out var b)&&b is byte n&&n<=100)state+=$" · {n}%";
            panel.Children.Add(Entry("\uE702",d.Name,()=>SystemPage("bluetooth"),state));
        }
        panel.Children.Add(Entry("\uE710","Добавить устройство в Windows",()=>SystemPage("bluetooth")));
    }
    async void LoadNetworks(){
        int token=epoch;
        try{var items=await Task.Run(wifi.List);if(token==epoch){networks=items;Refresh();}}
        catch(Exception){if(token==epoch){networks=[];Refresh();}}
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
        string profile=n.Detail;
        try{
            var p=Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if(p!=null&&p.ProfileName!=n.Title)profile=p.ProfileName+" · "+n.Detail;
        }catch(Exception){}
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
