using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace GlassKit.NativePrototype;

// Lab only. Explicit --accent opt-in. The 19/4 pair is not a supported Windows contract.
internal static class AccentExperiment
{
    [StructLayout(LayoutKind.Sequential)]
    struct Request { public int Attribute; public nint Payload; public nuint Length; }
    [DllImport("user32.dll")]
    static extern bool SetWindowCompositionAttribute(nint window,ref Request request);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    internal static bool Apply(Window window,bool dark)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621))return false;
        var hwnd=new WindowInteropHelper(window).Handle;
        int off=1;
        DwmSetWindowAttribute(hwnd,38,ref off,4);
        var data=new Request {Attribute=19,Length=16,Payload=Marshal.AllocHGlobal(16)};
        try
        {
            Marshal.Copy(new int[]{4,0,dark?0x282A201A:0x28F8F1EA,0},0,data.Payload,4);
            return SetWindowCompositionAttribute(hwnd,ref data);
        }
        catch(EntryPointNotFoundException){return false;}
        finally{Marshal.FreeHGlobal(data.Payload);}
    }
}
