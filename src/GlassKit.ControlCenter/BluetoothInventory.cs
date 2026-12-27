using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace GlassKit.ControlCenter;

internal sealed record BluetoothEndpoint(string Id,string? Container,string Name,bool? Connected,byte? Battery);
internal sealed record BluetoothRow(string Name,bool? Connected,byte? Battery){
    internal string Subtitle=>(Connected switch{true=>"Подключено",false=>"Сопряжено · не подключено",null=>"Сопряжено · подключение неизвестно"})+
        (Battery is {} p?$" · Заряд: {p}%":" · Заряд недоступен");
}
internal sealed record BluetoothRead(BluetoothRow[] Rows,bool Partial,bool Unavailable);
internal static class BluetoothInventory{
    const string Battery="System.Devices.BatteryLife",Connection="System.Devices.Aep.IsConnected",
        AepContainer="System.Devices.Aep.ContainerId",DeviceContainer="System.Devices.ContainerId";
    static readonly string[] Props=[Connection,Battery,AepContainer,DeviceContainer];
    static object? Prop(DeviceInformation d,string key)=>d.Properties.TryGetValue(key,out var v)?v:null;
    internal static byte? Percent(object? value)=>value is byte p&&p<=100?p:null;
    static Guid? Container(object? value)=>value is Guid g&&g!=Guid.Empty?g:null;
    internal static BluetoothRow[] Collapse(IEnumerable<BluetoothEndpoint> entries)=>entries
        .DistinctBy(x=>x.Id,StringComparer.OrdinalIgnoreCase)
        .GroupBy(x=>x.Container is {} c?"group:"+c:"endpoint:"+x.Id,StringComparer.OrdinalIgnoreCase)
        .Select(g=>{
            bool? connected=g.Any(x=>x.Connected==true)?true:g.All(x=>x.Connected==false)?false:null;
            var charges=g.Where(x=>x.Connected==true&&x.Battery.HasValue).Select(x=>x.Battery).Distinct().Take(2).ToArray();
            var name=g.OrderByDescending(x=>x.Connected==true).Select(x=>x.Name).FirstOrDefault(n=>!string.IsNullOrWhiteSpace(n))??"Устройство Bluetooth";
            return new BluetoothRow(name,connected,charges.Length==1?charges[0]:null);
        }).OrderByDescending(x=>x.Connected==true).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    // Only Windows cached metadata. Reading a property must never create a device connection.
    static async Task<byte?> ContainerCharge(Guid id,DeviceInformationKind kind,CancellationToken cancel){
        try{
            var node=await DeviceInformation.CreateFromIdAsync(id.ToString("B"),new[]{Battery},kind).AsTask(cancel);
            return node==null?null:Percent(Prop(node,Battery));
        }catch(Exception) when(!cancel.IsCancellationRequested){return null;}
    }
    static async Task<(DeviceInformation[] Items,bool Ok)> Family(bool le,CancellationToken token){
        try{
            string selector=le?BluetoothLEDevice.GetDeviceSelectorFromPairingState(true):BluetoothDevice.GetDeviceSelectorFromPairingState(true);
            var devices=await DeviceInformation.FindAllAsync(selector,Props,DeviceInformationKind.AssociationEndpoint).AsTask(token);
            return(devices.ToArray(),true);
        }catch(Exception) when(!token.IsCancellationRequested){return([],false);}
    }
    internal static async Task<BluetoothRead> Read(CancellationToken token){
        var families=await Task.WhenAll(Family(false,token),Family(true,token));
        var endpoints=families.SelectMany(f=>f.Items).DistinctBy(d=>d.Id,StringComparer.OrdinalIgnoreCase);
        var readings=new List<BluetoothEndpoint>();
        var cache=new Dictionary<(Guid,DeviceInformationKind),byte?>();
        async Task<byte?> Reports(Guid? id,DeviceInformationKind kind){
            if(id is not {} g)return null;
            if(!cache.TryGetValue((g,kind),out var n))cache[(g,kind)]=n=await ContainerCharge(g,kind,token);
            return n;
        }
        foreach(var d in endpoints){
            token.ThrowIfCancellationRequested();
            var aep=Container(Prop(d,AepContainer));var device=Container(Prop(d,DeviceContainer));
            bool? connected=Prop(d,Connection) as bool?;
            byte? charge=null;
            if(connected==true){
                charge=Percent(Prop(d,Battery))??await Reports(device,DeviceInformationKind.DeviceContainer)??await Reports(aep,DeviceInformationKind.AssociationEndpointContainer);
            }
            readings.Add(new(d.Id,aep?.ToString("D"),d.Name,connected,charge));
        }
        return new(Collapse(readings),families.Any(f=>!f.Ok)&&families.Any(f=>f.Ok),families.All(f=>!f.Ok));
    }
}