using System.Management;
namespace GlassKit.ControlCenter;

interface ILight:IDisposable
{
    string Label{get;}
    int Value{get;}
    void Set(int percent);
}
sealed class DisplayLight:ILight
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Physical{public nint Monitor;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Description;}
    delegate bool Visit(nint monitor,nint dc,nint rect,nint arg);
    [DllImport("user32")]static extern bool EnumDisplayMonitors(nint h,nint rect,Visit callback,nint arg);
    [DllImport("dxva2")]static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint h,out uint count);
    [DllImport("dxva2")]static extern bool GetPhysicalMonitorsFromHMONITOR(nint h,uint count,[Out]Physical[] items);
    [DllImport("dxva2")]static extern bool GetMonitorCapabilities(nint h,out uint caps,out uint temp);
    [DllImport("dxva2")]static extern bool GetMonitorBrightness(nint h,out uint min,out uint current,out uint max);
    [DllImport("dxva2")]static extern bool SetMonitorBrightness(nint h,uint value);
    [DllImport("dxva2")]static extern bool DestroyPhysicalMonitor(nint h);
    nint handle;
    string? instance;
    public string Label{get;private init;}="";
    public int Value{get;private set;}
    public void Dispose(){lock(this){if(handle!=0)DestroyPhysicalMonitor(handle);handle=0;}}
    static void Wmi(string type,Action<ManagementObject> visit){
        using var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM "+type+" WHERE Active=TRUE");
        using var rows=search.Get();
        foreach(ManagementObject row in rows)using(row)visit(row);
    }
    public static List<ILight> Discover(){
        var found=new List<ILight>();
        try{Wmi("WmiMonitorBrightness",r=>found.Add(new DisplayLight{instance=(string)r["InstanceName"],
            Value=(byte)r["CurrentBrightness"],Label="Встроенный экран"}));}catch(Exception){}
        EnumDisplayMonitors(0,0,(h,_,_,_)=>{
            if(!GetNumberOfPhysicalMonitorsFromHMONITOR(h,out uint count)||count>32)return true;
            var items=new Physical[count];
            if(GetPhysicalMonitorsFromHMONITOR(h,count,items))foreach(var item in items){
                var p=item.Monitor;
                if(GetMonitorCapabilities(p,out uint caps,out _)&&(caps&2)!=0&&GetMonitorBrightness(p,out uint min,out uint level,out uint max)&&max>min)
                    found.Add(new DisplayLight{handle=p,Label=$"{found.Count+1} · {item.Description}",Value=(int)Math.Round(100d*(level-min)/(max-min))});
                else DestroyPhysicalMonitor(p);
            }
            return true;
        },0);
        return found;
    }
    public void Set(int percent){
        lock(this){
            if(instance!=null){
                bool ok=false;
                Wmi("WmiMonitorBrightnessMethods",r=>{
                    if((string)r["InstanceName"]==instance)ok=Convert.ToUInt32(r.InvokeMethod("WmiSetBrightness",new object[]{0u,(byte)percent}))==0;
                });
                if(!ok)throw new IOException();
                Wmi("WmiMonitorBrightness",r=>{if((string)r["InstanceName"]==instance)Value=(byte)r["CurrentBrightness"];});
            }else{
                if(handle==0||!GetMonitorBrightness(handle,out uint min,out _,out uint max)||max<=min||
                    !SetMonitorBrightness(handle,min+(uint)Math.Round((max-min)*percent/100d))||
                    !GetMonitorBrightness(handle,out min,out uint actual,out max)||max<=min)throw new IOException();
                Value=(int)Math.Round(100d*(actual-min)/(max-min));
            }
        }
    }
}
