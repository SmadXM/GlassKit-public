using System.Runtime.InteropServices;

namespace GlassKit.Dock.Search;

// A single explicit OS-owned screenshot workflow. No local image acquisition, callback token,
// clipboard access, Shell arguments built from search text, or private capture storage.
internal static class CaptureLink
{
    internal const string AppId="Microsoft.ScreenSketch_8wekyb3d8bbwe!App";
    internal const string Key="capture";
    internal static bool? Route(string source,string target,Func<bool> open)=>
        source=="glass"&&target==Key?open():null;

    internal static bool Open()=>OpenWith(ActivateSnippingTool);
    internal static bool OpenWith(Func<string,(int Hr,uint Pid)> activate)
    {
        try{var result=activate(AppId);return result.Hr>=0&&result.Pid!=0;}
        catch(Exception){return false;}
    }

    [ComImport,Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IApplicationActivationManager
    {
        [PreserveSig] int ActivateApplication(
            [MarshalAs(UnmanagedType.LPWStr)]string appUserModelId,
            [MarshalAs(UnmanagedType.LPWStr)]string? arguments,uint options,out uint processId);
    }
    static (int Hr,uint Pid) ActivateSnippingTool(string appId)
    {
        object? manager=null;
        try{
            var type=Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C"),throwOnError:true)!;
            manager=Activator.CreateInstance(type);
            if(manager is not IApplicationActivationManager activation)return(unchecked((int)0x80004002),0);
            // AO_NOERRORUI; let Glass Launcher report a denied/unregistered activation.
            int hr=activation.ActivateApplication(appId,null,2,out uint pid);
            return(hr,pid);
        }finally{if(manager!=null&&Marshal.IsComObject(manager))Marshal.ReleaseComObject(manager);}
    }
}
