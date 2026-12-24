using System.Diagnostics;
using System.Net.NetworkInformation;
using Microsoft.Win32;

namespace GlassKit.ControlCenter;

record VideoDevice(string Name,string Id,double Capacity);
record Volume(string Name,string Label,double Free,double Total);
record NetworkPort(string Id,string Name);
record Reading
{
    internal string Processor="";
    internal double? Cpu,Frequency,Gpu,Used,Total,VideoUsed,Down,Up;
    internal (string Name,double Load)[] Cores=[];
    internal VideoDevice[] Devices=[];
    internal VideoDevice? Video;
    internal Volume[] Drives=[];
    internal NetworkPort[] Ports=[];
    internal NetworkPort? Port;
    internal string Battery="",Power="";
}

sealed class Telemetry(WidgetOptions options):IDisposable
{
    [DllImport("pdh")] static extern int PdhOpenQueryW(nint data,nuint user,out nint query);
    [DllImport("pdh",CharSet=CharSet.Unicode)] static extern int PdhAddEnglishCounterW(nint query,string path,nuint user,out nint counter);
    [DllImport("pdh")] static extern int PdhCollectQueryData(nint query);
    [DllImport("pdh")] static extern int PdhGetFormattedCounterArrayW(nint counter,uint format,ref uint bytes,out uint count,nint data);
    [DllImport("pdh")] static extern int PdhCloseQuery(nint query);
    [DllImport("dxgi")] static extern int CreateDXGIFactory1(in Guid iid,out nint factory);
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memory data);
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out Power data);
    [StructLayout(LayoutKind.Sequential)] struct Memory{
        public uint Size,Load;
        public ulong Total,Available,Page,FreePage,Virtual,FreeVirtual,Extended;
    }
    [StructLayout(LayoutKind.Sequential)] struct Power{
        public byte AC,Flags,Percent,Saver;
        public int Seconds,Full;
    }
    public static bool HasBattery=>GetSystemPowerStatus(out var p)&&p.Flags!=255&&(p.Flags&128)==0;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Description{
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Name;
        public uint Vendor,Device,SubSystem,Revision;
        public nuint Dedicated,System,Shared;
        public uint Low,High,Flags;
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Enumerate(nint factory,uint index,out nint adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Describe(nint adapter,out Description desc);
    static T Method<T>(nint obj,int slot) where T:Delegate=>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size));
    static VideoDevice[] Discover(){
        // IDXGIFactory1::EnumAdapters1 and IDXGIAdapter1::GetDesc1. Match PDH by LUID, never by ordinal.
        var id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if(CreateDXGIFactory1(id,out var factory)<0)return [];
        try{
            var result=new List<VideoDevice>();
            var next=Method<Enumerate>(factory,12);
            for(uint i=0;next(factory,i,out var adapter)>=0;i++){
                try{
                    if(Method<Describe>(adapter,10)(adapter,out var d)>=0&&(d.Flags&2)==0)
                        result.Add(new(d.Name,$"luid_0x{d.High:x8}_0x{d.Low:x8}",d.Dedicated));
                }finally{Marshal.Release(adapter);}
            }
            return result.OrderByDescending(g=>g.Capacity).ToArray();
        }finally{Marshal.Release(factory);}
    }
    nint query,cpu,freq,gpu,vram;
    readonly Reading data=new();
    int tick;
    (string Id,long Time,long In,long Out)? previous;
    void Begin(){
        bool processor=options.Has("cpu"),graphics=options.Has("gpu")||options.Has("vram");
        if(graphics)try{
            data.Devices=Discover();
            data.Video=data.Devices.FirstOrDefault(x=>x.Id==options.Video)??data.Devices.FirstOrDefault();
        }catch(Exception){}
        if(!(processor||graphics)||PdhOpenQueryW(0,0,out query)!=0)return;
        if(processor){
            PdhAddEnglishCounterW(query,@"\Processor Information(*)\% Processor Time",0,out cpu);
            PdhAddEnglishCounterW(query,@"\Processor Information(*)\Processor Frequency",0,out freq);
            data.Processor=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null) as string??"CPU";
        }
        if(options.Has("gpu"))PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out gpu);
        if(graphics)PdhAddEnglishCounterW(query,@"\GPU Adapter Memory(*)\Dedicated Usage",0,out vram);
    }
    [StructLayout(LayoutKind.Sequential)] struct Item{public nint Name;public uint Status;public double Value;}
    readonly PdhBuffer counterBuffer=new();
    IEnumerable<(string Name,double Load)> Values(nint counter){
        if(counter==0)yield break;
        uint size=0;
        PdhGetFormattedCounterArrayW(counter,0x200,ref size,out _,0);
        if(size is 0 or >PdhBuffer.MaxLength)yield break;
        uint requested=size;var block=counterBuffer.Get((int)size,out bool temporary);
        try{
            if(PdhGetFormattedCounterArrayW(counter,0x200,ref size,out var count,block)!=0)yield break;
            int stride=Marshal.SizeOf<Item>();
            if(size>requested||count>size/(uint)stride)yield break;
            for(int i=0;i<count;i++){
                var item=Marshal.PtrToStructure<Item>(block+i*stride);
                if(item.Status<=1&&double.IsFinite(item.Value))yield return(Marshal.PtrToStringUni(item.Name)??"",item.Value);
            }
        }finally{counterBuffer.Release(block,temporary);}
    }
    void Counters(){
        data.Cpu=data.Frequency=data.Gpu=data.VideoUsed=null;data.Cores=[];
        if(query==0||PdhCollectQueryData(query)!=0)return;
        var cores=Values(cpu).ToArray();
        data.Cores=cores.Where(x=>!x.Name.Contains("_Total")).ToArray();
        data.Cpu=cores.Where(x=>x.Name=="_Total").Select(x=>(double?)x.Load).FirstOrDefault();
        data.Frequency=Values(freq).Where(x=>x.Name=="_Total").Select(x=>(double?)x.Load).FirstOrDefault();
        if(data.Video is not {} device)return;
        bool Match(string name)=>name.Contains(device.Id,StringComparison.OrdinalIgnoreCase);
        data.VideoUsed=Values(vram).Where(x=>Match(x.Name)).Select(x=>(double?)x.Load).FirstOrDefault();
        // Sum per-process shares of each engine, then take the busiest engine.
        data.Gpu=Values(gpu).Where(x=>Match(x.Name)&&x.Name.Contains("_eng_"))
            .GroupBy(x=>x.Name[x.Name.IndexOf("_eng_",StringComparison.Ordinal)..])
            .Select(g=>(double?)Math.Clamp(g.Sum(x=>x.Load),0,100)).Max();
    }
    void Network(){
        data.Down=data.Up=null;
        var active=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&n.NetworkInterfaceType!=NetworkInterfaceType.Loopback)
            .OrderByDescending(n=>n.GetIPProperties().GatewayAddresses.Count>0).ThenByDescending(n=>n.Speed).ToArray();
        data.Ports=active.Select(n=>new NetworkPort(n.Id,n.Name)).ToArray();
        var nic=options.Adapter==""?active.FirstOrDefault():active.FirstOrDefault(n=>n.Id==options.Adapter);
        data.Port=data.Ports.FirstOrDefault(n=>n.Id==nic?.Id);
        if(nic==null){previous=null;return;}
        var s=nic.GetIPStatistics();long now=Stopwatch.GetTimestamp();
        if(previous is {} p&&p.Id==nic.Id&&s.BytesReceived>=p.In&&s.BytesSent>=p.Out){
            double seconds=Stopwatch.GetElapsedTime(p.Time,now).TotalSeconds;
            data.Down=(s.BytesReceived-p.In)/seconds;data.Up=(s.BytesSent-p.Out)/seconds;
        }
        previous=(nic.Id,now,s.BytesReceived,s.BytesSent);
    }
    static Volume[] Volumes(){
        var result=new List<Volume>();
        foreach(var d in DriveInfo.GetDrives())try{
            if((d.DriveType is DriveType.Fixed or DriveType.Removable)&&d.IsReady)
                result.Add(new(d.Name,d.VolumeLabel,d.TotalFreeSpace,d.TotalSize));
        }catch(Exception){}
        return result.ToArray();
    }
    public Reading Read(){
        if(tick==0)try{Begin();}catch(Exception){}
        try{Counters();}catch(Exception){}
        if(options.Has("ram")){
            Memory m=new(){Size=(uint)Marshal.SizeOf<Memory>()};
            if(GlobalMemoryStatusEx(ref m)){data.Total=m.Total;data.Used=m.Total-m.Available;}
            else data.Total=data.Used=null;
        }
        if(options.Has("net"))try{Network();}catch(Exception){previous=null;}
        if(tick%30==0){
            if(options.Has("disk"))try{data.Drives=Volumes();}catch(Exception){data.Drives=[];}
            if(options.Has("battery")&&GetSystemPowerStatus(out var b)&&b.Percent<=100){
                data.Battery=b.Percent+"%";
                data.Power=(b.Flags&8)!=0?"Заряжается":b.AC==1?"От сети":b.Seconds>0?$"Осталось {TimeSpan.FromSeconds(b.Seconds):h\\:mm}":"От батареи";
            }
        }
        tick++;return data with{};
    }
    public void Dispose(){try{if(query!=0)PdhCloseQuery(query);}finally{counterBuffer.Dispose();}}
}
