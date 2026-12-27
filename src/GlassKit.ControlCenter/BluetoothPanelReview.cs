namespace GlassKit.ControlCenter;
sealed partial class Center{
    internal static int ReviewBluetooth(string path){
        List<string> checks=[];
        void Check(bool test,string name){if(!test)throw new InvalidOperationException(name);checks.Add("PASS "+name);}
        BluetoothEndpoint F(string id,string? container,bool? connected,byte? battery,string name="Гарнитура")=>new(id,container,name,connected,battery);
        try{
            Check(BluetoothInventory.Percent((byte)0)==0&&BluetoothInventory.Percent((byte)100)==100,"0 and 100 are valid reported percentages");
            Check(BluetoothInventory.Percent((byte)101)==null&&BluetoothInventory.Percent((byte)255)==null&&BluetoothInventory.Percent("50")==null&&BluetoothInventory.Percent(null)==null,"unknown, sentinel and wrong types are not percentages");
            var merged=BluetoothInventory.Collapse([F("1","c",false,null),F("2","c",true,67),F("3",null,false,43),F("4",null,null,null),F("3",null,false,43)]);
            Check(merged.Length==3&&merged[0].Connected==true&&merged[0].Battery==67,"dual transport joins only by container; connected first; duplicate identity dropped");
            Check(merged.Count(r=>r.Name=="Гарнитура")==3,"same display names never merge independent endpoints");
            Check(merged.Single(r=>r.Connected==false).Battery==null,"disconnected cached charge is not a current percentage");
            Check(merged.Single(r=>r.Connected==null).Subtitle.Contains("неизвестно")&&!merged.Single(r=>r.Connected==null).Subtitle.Contains('%'),"unknown connection and no-charge states are explicit");
            Check(BluetoothInventory.Collapse([F("1","a",true,32),F("2","a",true,87)]).Single().Battery==null,"conflicting component readings not assigned to a whole device");
            Check(BluetoothInventory.Collapse([F("1","a",true,11),F("2","a",false,90)]).Single().Battery==11,"stale disconnected charge cannot override current charge");
            Check(BluetoothInventory.Collapse([F("1",null,true,(byte)0,"")]).Single().Name.Length>0,"unnamed paired devices retained");
            ReviewBluetoothRefresh(Check).GetAwaiter().GetResult();
            File.WriteAllLines(path,checks);return 0;
        }catch(Exception e){File.WriteAllLines(path,checks.Append("FAIL "+e));return 1;}
    }
}
