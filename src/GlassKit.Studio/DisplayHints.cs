using System.Runtime.InteropServices;

namespace GlassKit.Studio;

// Current-session information only. GDI names can be reused after topology
// changes; never store them as hardware identities or auto-assign profiles.
internal sealed record DisplayHint(string Label,int Width,int Height);
internal static class DisplayHints
{
    [StructLayout(LayoutKind.Sequential)] struct Rect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Info{
        public int Size;public Rect Monitor,Work;public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Device;
    }
    delegate bool Visit(nint monitor,nint dc,nint rect,nint extra);
    [DllImport("user32.dll",ExactSpelling=true)] static extern bool EnumDisplayMonitors(nint dc,nint rect,Visit callback,nint extra);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern bool GetMonitorInfoW(nint monitor,ref Info info);
    internal static IReadOnlyList<DisplayHint> Read(){
        var result=new List<DisplayHint>();
        try{
            bool success=EnumDisplayMonitors(0,0,(h,_,_,_)=>{
                var info=new Info{Size=Marshal.SizeOf<Info>(),Device=""};
                if(result.Count>=64||!GetMonitorInfoW(h,ref info))return true;
                int width=info.Monitor.Right-info.Monitor.Left,height=info.Monitor.Bottom-info.Monitor.Top;
                if(width is >0 and <=16384&&height is >0 and <=16384&&!string.IsNullOrWhiteSpace(info.Device))
                    result.Add(new(info.Device,width,height));
                return true;
            },0);
            return success?result.OrderBy(d=>d.Label,StringComparer.Ordinal).ToArray():[];
        }catch(DllNotFoundException){return [];}catch(EntryPointNotFoundException){return [];}
    }
}
