using System.Runtime.InteropServices;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace GlassKit.Dock;

// Read-only, asynchronous OS observations. No device activation, SSID, account or profile access.
internal enum MacNetwork{Unknown,Disconnected,Local,Online}
internal enum MacBluetooth{Unknown,Missing,Off,On}
internal record struct MacStatusPresentation(string Icon,string Label,bool Active);
internal record struct MacStatusSnapshot(MacNetwork Network,MacBluetooth Bluetooth,int? Battery=null,bool NoBattery=false,bool Charging=false,bool Wireless=false){
    internal MacStatusPresentation Presentation(int id)=>id switch{
        20=>Network switch{
            MacNetwork.Online=>new(Wireless?"network":"network-wired","Сеть · интернет подключён · параметры Windows",true),
            MacNetwork.Local=>new(Wireless?"network":"network-wired","Сеть · локальное/ограниченное подключение · параметры Windows",true),
            MacNetwork.Disconnected=>new("network-off","Сеть · активный интернет-профиль не найден · параметры Windows",false),
            _=>new("network","Сеть · состояние неизвестно · параметры Windows",false)},
        21=>Bluetooth switch{
            MacBluetooth.On=>new("bluetooth","Bluetooth · включён · список устройств",true),
            MacBluetooth.Off=>new("bluetooth-off","Bluetooth · выключен · список устройств",false),
            MacBluetooth.Missing=>new("bluetooth","Bluetooth · адаптер не обнаружен · список устройств",false),
            _=>new("bluetooth","Bluetooth · состояние неизвестно · список устройств",false)},
        22 when NoBattery=>new("power","Питание · батарея не обнаружена · параметры Windows",true),
        22 when Battery is {} charge=>new(charge<40?"battery-low":charge<75?"battery-half":"battery",$"Батарея · {charge}%{(Charging?" · зарядка":"")} · параметры Windows",true),
        _=>new("power","Питание · состояние неизвестно · параметры Windows",false)};
    [StructLayout(LayoutKind.Sequential)] struct PowerStatus{public byte AC,Flags,Percent,Saver;public uint Remaining,Full;}
    [DllImport("kernel32")]static extern bool GetSystemPowerStatus(out PowerStatus state);
    internal static async Task<MacStatusSnapshot> ReadAsync(){
        var snapshot=await Task.Run(()=>{
            MacNetwork network=MacNetwork.Unknown; bool wireless=false;
            try{
                var profile=NetworkInformation.GetInternetConnectionProfile(); wireless=profile?.IsWlanConnectionProfile==true;
                network=profile?.GetNetworkConnectivityLevel() switch{
                    NetworkConnectivityLevel.InternetAccess=>MacNetwork.Online,
                    NetworkConnectivityLevel.LocalAccess or NetworkConnectivityLevel.ConstrainedInternetAccess=>MacNetwork.Local,
                    NetworkConnectivityLevel.None or null=>MacNetwork.Disconnected,_=>MacNetwork.Unknown};
            }catch(Exception){}
            if(!GetSystemPowerStatus(out var power)||power.Flags==255)return new MacStatusSnapshot(network,MacBluetooth.Unknown,Wireless:wireless);
            return new MacStatusSnapshot(network,MacBluetooth.Unknown,power.Percent<=100?power.Percent:null,(power.Flags&128)!=0,(power.Flags&8)!=0,wireless);
        });
        try{
            var radios=await Radio.GetRadiosAsync();
            var radio=radios.Where(r=>r.Kind==RadioKind.Bluetooth).ToArray();
            return snapshot with{Bluetooth=radio.Length==0?MacBluetooth.Missing:radio.Any(r=>r.State==RadioState.On)?MacBluetooth.On:
                radio.All(r=>r.State==RadioState.Off)?MacBluetooth.Off:MacBluetooth.Unknown};
        }catch(Exception){return snapshot;}
    }
}
