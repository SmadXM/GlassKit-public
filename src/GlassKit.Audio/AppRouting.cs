namespace GlassKit.Audio;

// Undocumented Windows 11 WinRT contract. Never request a machine-wide device change.
sealed unsafe class AppRouting : IDisposable
{
    const string Prefix = @"\\?\SWD#MMDEVAPI#";
    const string Suffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    nint factory;
    [DllImport("combase")] static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string text, uint length, out nint value);
    [DllImport("combase")] static extern int WindowsDeleteString(nint value);
    [DllImport("combase")] static extern nint WindowsGetStringRawBuffer(nint value, out int count);
    [DllImport("combase")] static extern int RoGetActivationFactory(nint name, in Guid iid, out nint factory);
    static nint Pack(string value)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(value, (uint)value.Length, out var s)); return s;
    }
    public AppRouting()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !Environment.Is64BitProcess) return;
        nint name = Pack("Windows.Media.Internal.AudioPolicyConfig");
        try
        {
            if (RoGetActivationFactory(name, new Guid("ab3d4648-e242-459f-b02f-541c70306324"), out factory) < 0) factory = 0;
        }
        finally { WindowsDeleteString(name); }
    }
    public string? Read(int pid, int role = 1)
    {
        if (factory == 0 || pid <= 0) return null;
        var get = (delegate* unmanaged<nint, int, int, int, nint*, int>)(*(nint**)factory)[26];
        nint value = 0;
        try
        {
            int hr = get(factory, pid, 0, role, &value);
            if (hr < 0) return null;
            if (value == 0) return "";
            var ptr = WindowsGetStringRawBuffer(value, out int n);
            string id = Marshal.PtrToStringUni(ptr, n) ?? "";
            if (id.Length == 0) return "";
            return id.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && id.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) ? id[Prefix.Length..^Suffix.Length] : null;
        }
        finally { WindowsDeleteString(value); }
    }
    void Set(int pid, int role, string id)
    {
        var set = (delegate* unmanaged<nint, int, int, int, nint, int>)(*(nint**)factory)[25];
        nint value = id == "" ? 0 : Pack(Prefix + id + Suffix);
        try { Marshal.ThrowExceptionForHR(set(factory, pid, 0, role, value)); }
        finally { WindowsDeleteString(value); }
    }
    public bool Assign(int[] pids, string id, Func<int, bool> valid)
    {
        var old = (from pid in pids from role in new[] { 0, 1 } select (pid, role, value: Read(pid, role))).ToArray();
        if (old.Length == 0 || old.Any(x => x.value == null)) return false;
        try
        {
            foreach (var x in old)
            {
                if (!valid(x.pid)) throw new InvalidOperationException();
                Set(x.pid, x.role, id);
            }
            if (old.All(x => string.Equals(Read(x.pid, x.role), id, StringComparison.OrdinalIgnoreCase))) return true;
        }
        catch (Exception) { }
        foreach (var x in old.Reverse()) try { if (valid(x.pid)) Set(x.pid, x.role, x.value!); } catch (Exception) { }
        return false;
    }
    public void Dispose() { if (factory != 0) { Marshal.Release(factory); factory = 0; } }
}