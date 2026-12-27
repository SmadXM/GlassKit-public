using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using GlassKit.Core.WorkspacePro;

namespace GlassKit.WorkspacePro;

// No window mutation API exists in this module. User-triggered inventory is
// volatile metadata; selected actual local images are hashed only on capture.
// A saved layout has no token and grants neither placement nor launch.
internal sealed class ReadOnlyWindowsCapture:IReadOnlyCaptureSource
{
    const int MaxCandidates=128,MaxEnumerated=1024,FileLimit=64*1024*1024,TotalProofLimit=256*1024*1024;
    readonly string monitorEpoch=Guid.NewGuid().ToString("N"); // deliberately session-scoped, not hardware identity
    readonly object gate=new();
    CaptureInventory? active;
    Dictionary<string,Observation> observed=new(StringComparer.Ordinal);
    [StructLayout(LayoutKind.Sequential)]struct Point{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int L,T,R,B;public readonly WorkspaceRect Value=>new(L,T,R,B);}
    [StructLayout(LayoutKind.Sequential)]struct Placement{public uint Length,Flags,Show;public Point Min,Max;public Rect Normal;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct MonitorInfo{
        public int Size;public Rect Full,Work;public uint Flags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;}
    delegate bool EnumWindow(nint hwnd,nint arg);delegate bool EnumMonitor(nint h,nint dc,nint rect,nint arg);
    [DllImport("user32")]static extern bool EnumDesktopWindows(nint desktop,EnumWindow callback,nint arg);
    [DllImport("user32")]static extern bool EnumDisplayMonitors(nint dc,nint clip,EnumMonitor callback,nint arg);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [DllImport("user32")]static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32")]static extern nint GetThreadDesktop(uint tid);
    [DllImport("kernel32")]static extern uint GetCurrentThreadId();
    [DllImport("user32")]static extern bool IsWindow(nint hwnd);
    [DllImport("user32")]static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")]static extern bool IsHungAppWindow(nint hwnd);
    [DllImport("user32")]static extern nint GetShellWindow();
    [DllImport("user32")]static extern nint GetAncestor(nint hwnd,uint flags);
    [DllImport("user32")]static extern nint GetWindow(nint hwnd,uint command);
    [DllImport("user32",EntryPoint="GetWindowLongPtrW")]static extern nint GetWindowLongPtr(nint hwnd,int index);
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int GetWindowTextW(nint hwnd,StringBuilder text,int n);
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int GetClassNameW(nint hwnd,StringBuilder text,int n);
    [DllImport("user32")]static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32")]static extern bool GetWindowPlacement(nint hwnd,ref Placement placement);
    [DllImport("dwmapi")]static extern int DwmGetWindowAttribute(nint hwnd,int attribute,out int value,int bytes);
    [DllImport("kernel32")]static extern nint OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32")]static extern bool CloseHandle(nint handle);
    [DllImport("kernel32")]static extern bool GetProcessTimes(nint h,out long start,out long exit,out long kernel,out long user);
    [DllImport("kernel32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern bool QueryFullProcessImageNameW(nint h,uint flags,StringBuilder name,ref int length);
    [DllImport("kernel32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder path,uint capacity,uint flags);
    // Only the two query methods in their actual vtable order. No desktop switch/move.
    [ComImport,Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IVirtualDesktop{[PreserveSig]int IsWindowOnCurrentVirtualDesktop(nint h,[MarshalAs(UnmanagedType.Bool)]out bool current);
        [PreserveSig]int GetWindowDesktopId(nint h,out Guid id);}
    sealed record Screen(nint Handle,string Device,WorkspaceRect Full,WorkspaceMonitor Monitor);
    sealed record Observation(nint Window,uint Pid,uint Thread,long Start,string Path,string Application,string Caption,string Class,Guid Desktop,WorkspacePlacement Layout);
    sealed class ReadContext:IDisposable
    {
        internal readonly IVirtualDesktop Desktop;
        internal readonly nint ThreadDesktop;
        internal readonly Screen[] Screens;
        internal ImmutableArray<WorkspaceMonitor> Monitors=>[..Screens.Select(s=>s.Monitor).OrderBy(m=>m.Id,StringComparer.Ordinal)];
        internal ReadContext(string epoch){
            ThreadDesktop=GetThreadDesktop(GetCurrentThreadId());
            if(ThreadDesktop==0)throw new IOException("Current window desktop unavailable.");
            var screens=new List<Screen>();bool valid=true;
            if(!EnumDisplayMonitors(0,0,(h,_,_,_)=>{
                var m=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>(),Device=""};
                if(screens.Count>=32||!GetMonitorInfoW(h,ref m)||string.IsNullOrWhiteSpace(m.Device)||!m.Full.Value.IsValid||!m.Work.Value.IsValid){valid=false;return false;}
                var full=m.Full.Value;var work=m.Work.Value;
                string key=FormattableString.Invariant($"{epoch}|{m.Device}|{full.L},{full.T},{full.R},{full.B}");
                string id="monitor-"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..48].ToLowerInvariant();
                screens.Add(new(h,m.Device,full,new(id,work,(m.Flags&1)!=0)));return true;
            },0)||!valid||screens.Count is <1 or >32||screens.Count(s=>s.Monitor.Primary)!=1||
                screens.Select(s=>s.Monitor.Id).Distinct().Count()!=screens.Count||screens.Select(s=>s.Device).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=screens.Count)
                throw new IOException("Current monitor topology unavailable or ambiguous.");
            Screens=[..screens];
            var type=Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"),throwOnError:true)!;
            Desktop=(IVirtualDesktop)(Activator.CreateInstance(type)??throw new IOException("Current virtual desktop query unavailable."));
        }
        public void Dispose(){if(Marshal.IsComObject(Desktop))Marshal.ReleaseComObject(Desktop);}
    }
    static bool ReadText(string value,int max)=>value.Length is >0&&value.Length<=max&&!value.Any(char.IsControl);
    static bool Near(WorkspaceRect a,WorkspaceRect b)=>Math.Abs((long)a.L-b.L)<=3&&Math.Abs((long)a.T-b.T)<=3&&Math.Abs((long)a.R-b.R)<=3&&Math.Abs((long)a.B-b.B)<=3;
    static Observation? ReadObservation(ReadContext ctx,nint hwnd){
        if(hwnd==0||!IsWindow(hwnd)||!IsWindowVisible(hwnd)||IsHungAppWindow(hwnd)||hwnd==GetShellWindow()||GetAncestor(hwnd,2)!=hwnd||GetWindow(hwnd,4)!=0)return null;
        uint thread=GetWindowThreadProcessId(hwnd,out uint pid);if(thread==0||pid==0||pid==(uint)Environment.ProcessId)return null;
        if(ctx.Desktop.IsWindowOnCurrentVirtualDesktop(hwnd,out bool current)!=0||!current||ctx.Desktop.GetWindowDesktopId(hwnd,out Guid desktop)!=0||desktop==Guid.Empty)return null;
        if(DwmGetWindowAttribute(hwnd,14,out int cloaked,sizeof(int))!=0||cloaked!=0)return null;
        if(((long)GetWindowLongPtr(hwnd,-20)&0x80)!=0)return null;
        long style=(long)GetWindowLongPtr(hwnd,-16);if(style==0)return null;
        var c=new StringBuilder(161);if(GetClassNameW(hwnd,c,c.Capacity)<=0)return null;string cls=c.ToString();
        if(!ReadText(cls,160)||cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow" or "#32768")return null;
        var placement=new Placement{Length=(uint)Marshal.SizeOf<Placement>()};
        if(!GetWindowPlacement(hwnd,ref placement)||!GetWindowRect(hwnd,out var actual)||!placement.Normal.Value.IsValid)return null;
        nint monitor=MonitorFromWindow(hwnd,0);var screen=ctx.Screens.SingleOrDefault(x=>x.Handle==monitor);if(screen==null)return null;
        var state=placement.Show switch{1 or 4 or 5 or 8 or 9=>WorkspaceWindowState.Normal,2 or 6 or 7 or 11=>WorkspaceWindowState.Minimized,3=>WorkspaceWindowState.Maximized,_=> (WorkspaceWindowState)0};
        if(!Enum.IsDefined(state)||state!=WorkspaceWindowState.Minimized&&Near(actual.Value,screen.Full)&&(state!=WorkspaceWindowState.Maximized||(style&0x00C00000)==0))return null;
        var saved=placement.Normal.Value;var work=screen.Monitor.Work;var full=screen.Full;
        int dx=work.L-full.L,dy=work.T-full.T;
        var rect=new WorkspaceRect(saved.L+dx,saved.T+dy,saved.R+dx,saved.B+dy);
        var layout=new WorkspacePlacement(screen.Monitor.Id,work,rect,state,state==WorkspaceWindowState.Minimized&&(placement.Flags&2)!=0);
        if(!layout.IsValid)return null;
        var title=new StringBuilder(257);if(GetWindowTextW(hwnd,title,title.Capacity)<=0)return null;string caption=title.ToString();
        if(!ReadText(caption,256))return null;
        nint process=OpenProcess(0x1000,false,pid);if(process==0)return null;
        try{
            var path=new StringBuilder(32768);int count=path.Capacity;
            if(!QueryFullProcessImageNameW(process,0,path,ref count)||!GetProcessTimes(process,out long start,out _,out _,out _)||start<=0)return null;
            string image=path.ToString(),app=Path.GetFileName(image);
            if(!ReadText(app,256)||app.StartsWith("GlassKit.",StringComparison.OrdinalIgnoreCase)||app.ToLowerInvariant() is
                "applicationframehost.exe" or "runtimebroker.exe" or "shellexperiencehost.exe" or "startmenuexperiencehost.exe" or "searchhost.exe" or "textinputhost.exe" or "widgets.exe")return null;
            if(GetWindowThreadProcessId(hwnd,out uint finalPid)!=thread||finalPid!=pid||!IsWindow(hwnd)||
                ctx.Desktop.IsWindowOnCurrentVirtualDesktop(hwnd,out current)!=0||!current||ctx.Desktop.GetWindowDesktopId(hwnd,out var finalDesktop)!=0||desktop!=finalDesktop)return null;
            return new(hwnd,pid,thread,start,image,app,caption,cls,desktop,layout);
        }finally{CloseHandle(process);}
    }
    static bool SameObservation(Observation before,Observation? now)=>now!=null&&before==now;
    static CaptureInventory Unavailable(string notice)=>new(Guid.NewGuid(),[],[],true,notice);
    public CaptureInventory Refresh(){
        lock(gate){active=null;observed.Clear();
            try{
                using var ctx=new ReadContext(monitorEpoch);var rows=new List<CaptureCandidate>();int enumerated=0;bool partial=false;
                bool complete=EnumDesktopWindows(ctx.ThreadDesktop,(h,_)=>{
                    if(++enumerated>MaxEnumerated||rows.Count>=MaxCandidates){partial=true;return false;}
                    try{if(ReadObservation(ctx,h) is {} item){string id="window-"+Guid.NewGuid().ToString("N");observed.Add(id,item);rows.Add(new(id,item.Application,item.Caption,item.Layout));}}
                    catch(Exception){partial=true;}return true;
                },0);
                if(!complete&&!partial){observed.Clear();return Unavailable("Перечень текущих окон не подтверждён.");}
                return active=new(Guid.NewGuid(),[..rows],ctx.Monitors,partial,partial?"Неполный список доступных окон. Захват проверяет только выбранные строки.":
                    "Текущий рабочий стол: доступные окна. Выберите нужные, затем повторно подтвердите захват.");
            }catch(Exception){observed.Clear();return Unavailable("Текущий рабочий стол или мониторы недоступны. Ничего не изменено.");}
        }
    }
    static string CanonicalImage(string path){
        if(path.Length<4||path.Length>1024||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\'||path.AsSpan(2).Contains(':')||!Path.IsPathFullyQualified(path))throw new IOException("Local image unavailable.");
        foreach(var part in path[3..].Split('\\')){
            string stem=part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if(part.Length==0||part is "." or ".."||part.EndsWith(' ')||part.EndsWith('.')||part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&("0123456789¹²³".Contains(stem[3])))throw new IOException("Unsafe image path.");
        }
        string full=Path.GetFullPath(path);if(!string.Equals(full,path,StringComparison.OrdinalIgnoreCase))throw new IOException("Noncanonical image path.");
        var drive=new DriveInfo(Path.GetPathRoot(full)!);if(drive.DriveType!=DriveType.Fixed||!string.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase))throw new IOException("Image must be fixed local NTFS.");
        return full;
    }
    static void CheckImage(string path){
        var p=CanonicalImage(path);var attrs=File.GetAttributes(p);var bad=FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.Device;
        if((attrs&(bad|FileAttributes.Directory))!=0)throw new IOException("Image file type unavailable.");
        for(DirectoryInfo? d=new(Path.GetDirectoryName(p)!);d!=null;d=d.Parent)
            if((d.Attributes&bad)!=0||(d.Attributes&FileAttributes.Directory)==0)throw new IOException("Unsafe image ancestor.");
    }
    sealed class ProofLease:IDisposable
    {
        readonly FileStream stream;internal string PathName{get;}internal string Proof{get;}internal long Size=>stream.Length;
        internal ProofLease(string path,long remaining){
            PathName=CanonicalImage(path);CheckImage(PathName);
            stream=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan);
            try{
                if(Size is <1 or >FileLimit||Size>remaining||!Verify())throw new IOException("Image identity unavailable or exceeds proof limit.");
                string bytes=Convert.ToHexString(SHA256.HashData(stream));
                Proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PathName.ToUpperInvariant()+"|"+bytes)));
                if(!Verify())throw new IOException("Image changed while verifying.");
            }catch{stream.Dispose();throw;}
        }
        internal bool Verify(){
            CheckImage(PathName);var b=new StringBuilder(32768);
            uint n=GetFinalPathNameByHandleW(stream.SafeFileHandle,b,(uint)b.Capacity,0);
            string final=b.ToString();return n>0&&n<b.Capacity&&final.StartsWith(@"\\?\",StringComparison.Ordinal)&&
                string.Equals(final[4..],PathName,StringComparison.OrdinalIgnoreCase);
        }
        public void Dispose()=>stream.Dispose();
    }
    public CaptureResult Capture(CaptureInventory inventory,IReadOnlyList<string> selected,string id,string name,string? windowsStudio,string? macStudio){
        lock(gate){
            if(!ReferenceEquals(active,inventory)||selected.Count is <1 or >24||selected.Distinct(StringComparer.Ordinal).Count()!=selected.Count||selected.Any(x=>!observed.ContainsKey(x)))
                return new(null,"Предпросмотр окон устарел или выбор неоднозначен.");
            active=null;var leases=new Dictionary<string,ProofLease>(StringComparer.OrdinalIgnoreCase);
            try{
                using var ctx=new ReadContext(monitorEpoch);
                if(!ctx.Monitors.SequenceEqual(inventory.Monitors))return new(null,"Топология экрана изменилась.");
                var originals=selected.Select(key=>observed[key]).ToArray();
                if(originals.Select(x=>x.Desktop).Distinct().Count()!=1||originals.Any(o=>!SameObservation(o,ReadObservation(ctx,o.Window))))
                    return new(null,"Выбранное окно, его состояние или рабочий стол изменились.");
                long total=0;
                foreach(var o in originals){if(leases.ContainsKey(o.Path))continue;
                    var lease=new ProofLease(o.Path,TotalProofLimit-total);leases.Add(o.Path,lease);total+=lease.Size;
                    if(total>TotalProofLimit)return new(null,"Слишком большой объём проверки выбранных приложений; выберите меньше окон.");}
                using var finalContext=new ReadContext(monitorEpoch);
                if(!finalContext.Monitors.SequenceEqual(inventory.Monitors)||originals.Any(o=>!SameObservation(o,ReadObservation(finalContext,o.Window)))||leases.Values.Any(l=>!l.Verify()))
                    return new(null,"Повторное наблюдение выбранных окон не совпало.");
                ImmutableArray<WorkspaceSlot> slots=[..originals.Select((o,i)=>new WorkspaceSlot("slot-"+(i+1),leases[o.Path].Proof,null,o.Layout))];
                var profile=new WorkspaceProProfile(id,name,slots,windowsStudio,macStudio);
                return profile.IsValid?new(profile,"Геометрия подтверждена повторным чтением. Нет привязки окна или разрешения запуска."):new(null,"Имя или профиль некорректны.");
            }catch(Exception){return new(null,"Точный локальный образ или повторное наблюдение недоступны; ничего не сохранено.");}
            finally{foreach(var lease in leases.Values)lease.Dispose();observed.Clear();}
        }
    }
}
