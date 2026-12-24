global using System.Runtime.InteropServices;
global using System.IO;
using System.Runtime.InteropServices.ComTypes;

namespace GlassKit.Audio;

// Windows SDK mmdeviceapi.h, audiopolicy.h, audioclient.h. Unused slots are never called.
[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEndpoints
{
    void EnumAudioEndpoints(int flow, uint mask, out IDevices devices);
    void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
    void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    void Register(IEndpointEvents sink);
    void Unregister(IEndpointEvents sink);
}
[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevices { void GetCount(out int n); void Item(int index, out IDevice device); }
[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice
{
    void Activate(in Guid id, int context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object manager);
    void OpenPropertyStore(int access, out IProperties props);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out int state);
}
[StructLayout(LayoutKind.Sequential)] readonly record struct PropertyKey(Guid Key, int Id);
[StructLayout(LayoutKind.Explicit, Size = 24)]
struct PropertyValue
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public nint Data;
    [DllImport("ole32")] static extern int PropVariantClear(ref PropertyValue value);
    public static string Read(IProperties store, PropertyKey key)
    {
        store.GetValue(key, out var v);
        try { return v.Type == 31 ? Marshal.PtrToStringUni(v.Data) ?? "" : v.Type is 19 or 3 ? v.Data.ToInt32().ToString() : ""; }
        finally { PropVariantClear(ref v); }
    }
}
[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IProperties { void Count(); void At(); void GetValue(in PropertyKey key, out PropertyValue value); }
[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ISessions
{
    void Control(); void Volume(); void GetSessionEnumerator(out IStreams items);
    void Register(ICreated sink); void Unregister(ICreated sink);
}
[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IStreams { void GetCount(out int n); void GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object item); }
[ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IStreamInfo
{
    void GetState(out int state); void GetName(); void SetName(); void GetIcon(); void SetIcon(); void GetGroup(); void SetGroup();
    void Register(IStreamEvents events); void Unregister(IStreamEvents events);
    void Identifier(); void Instance([MarshalAs(UnmanagedType.LPWStr)] out string instance);
    [PreserveSig] int Pid(out int pid);
    [PreserveSig] int IsSystem();
}
[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ILevel
{
    void SetVolume(float volume, in Guid source); void GetVolume(out float volume);
    void SetMute(int mute, in Guid source); void GetMute(out int mute);
}
[ComVisible(true), Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IEndpointEvents
{
    void DeviceState(nint id, uint state); void Added(nint id); void Removed(nint id);
    void Default(int flow, int role, nint id); void Property(nint id, PropertyKeyNative key);
}
[StructLayout(LayoutKind.Sequential)] public struct PropertyKeyNative { public Guid Key; public int Id; }
[ComVisible(true), Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface ICreated { void Created(nint stream); }
[ComVisible(true), Guid("24918ACC-64B3-37C1-8CA9-74A66E9957A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IStreamEvents
{
    void Display(nint text, nint origin); void Icon(nint path, nint origin);
    void Volume(float value, int muted, nint origin); void Channels(int count, nint data, int changed, nint origin);
    void Group(nint group, nint origin); void State(int value); void Disconnected(int reason);
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class AudioEvents(Action<bool> signal,bool captureControls=false) : IEndpointEvents, ICreated, IStreamEvents, IEndpointObserver
{
    public void Notify(nint data)=>signal(false);
    public void DeviceState(nint id, uint state) => signal(true);
    public void Added(nint id) => signal(true);
    public void Removed(nint id) => signal(true);
    public void Default(int flow, int role, nint id) { if (flow == 0 || captureControls && flow == 1) signal(true); }
    public void Property(nint id, PropertyKeyNative key) { if (key.Id == 14) signal(true); }
    public void Created(nint stream) => signal(true);
    public void Display(nint text, nint origin) => signal(false);
    public void Icon(nint path, nint origin) { }
    public void Volume(float value, int muted, nint origin) => signal(false);
    public void Channels(int count, nint data, int changed, nint origin) { }
    public void Group(nint group, nint origin) => signal(true);
    public void State(int value) => signal(true);
    public void Disconnected(int reason) => signal(true);
}
[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IEndpointLevel
{
    void Register(IEndpointObserver observer);
    void Unregister(IEndpointObserver observer);
    void ChannelCount();
    void SetDb();
    void SetScalar(float value,in Guid context);
    void GetDb();
    void Scalar(out float value);
    void SetChannelDb();
    void SetChannelScalar();
    void GetChannelDb();
    void GetChannelScalar();
    void SetMute(int muted,in Guid context);
    void GetMute(out int muted);
}
[ComVisible(true),Guid("657804FA-D6AD-4496-8A60-352752AF4F89"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IEndpointObserver {void Notify(nint data);}
