using System.Text;
namespace GlassKit.ControlCenter;

record AccessPoint(Guid Adapter,string Name,string Profile,int Signal,bool Secure,bool Connected);
interface IWireless
{
    AccessPoint[] List();
    void Change(AccessPoint item);
}
sealed class Wireless:IWireless
{
    [DllImport("wlanapi")]static extern int WlanOpenHandle(int version,nint reserved,out int agreed,out nint client);
    [DllImport("wlanapi")]static extern int WlanCloseHandle(nint client,nint reserved);
    [DllImport("wlanapi")]static extern int WlanEnumInterfaces(nint c,nint r,out nint list);
    [DllImport("wlanapi")]static extern int WlanGetAvailableNetworkList(nint c,in Guid id,int flags,nint r,out nint list);
    [DllImport("wlanapi")]static extern void WlanFreeMemory(nint address);
    [DllImport("wlanapi")]static extern int WlanDisconnect(nint c,in Guid id,nint r);
    [DllImport("wlanapi")]static extern int WlanConnect(nint c,in Guid id,in Join join,nint r);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Join{public int Mode;public string Profile;public nint Ssid,Bssids;public int BssType,Flags;}
    static nint Open()=>WlanOpenHandle(2,0,out _,out var client)==0?client:throw new IOException();
    public void Change(AccessPoint item){
        nint client=Open();
        try{
            int result=item.Connected?WlanDisconnect(client,item.Adapter,0):
                WlanConnect(client,item.Adapter,new Join{Profile=item.Profile,BssType=3},0);
            if(result!=0)throw new IOException();
        }finally{WlanCloseHandle(client,0);}
    }
    public AccessPoint[] List(){
        nint client=Open();var results=new List<AccessPoint>();
        try{
            if(WlanEnumInterfaces(client,0,out var list)!=0)throw new IOException();
            try{
                for(int i=0;i<Marshal.ReadInt32(list);i++){
                    var id=Marshal.PtrToStructure<Guid>(list+8+i*532);
                    if(WlanGetAvailableNetworkList(client,id,0,0,out var nets)!=0)continue;
                    try{
                        // wlanapi.h WLAN_AVAILABLE_NETWORK (fixed arrays, 4-byte alignment).
                        for(int j=0;j<Marshal.ReadInt32(nets);j++){
                            var p=nets+8+j*628;
                            int n=Marshal.ReadInt32(p,512);if(n is <1 or >32)continue;
                            byte[] bytes=new byte[n];Marshal.Copy(p+516,bytes,0,n);
                            results.Add(new(id,Encoding.UTF8.GetString(bytes),Marshal.PtrToStringUni(p,256)!.TrimEnd('\0'),
                                Marshal.ReadInt32(p,604),Marshal.ReadInt32(p,608)!=0,(Marshal.ReadInt32(p,620)&1)!=0));
                        }
                    }finally{WlanFreeMemory(nets);}
                }
            }finally{WlanFreeMemory(list);}
        }finally{WlanCloseHandle(client,0);}
        return results.OrderByDescending(x=>x.Connected).ThenByDescending(x=>x.Signal).ToArray();
    }
}
