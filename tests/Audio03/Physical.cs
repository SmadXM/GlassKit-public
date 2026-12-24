using GlassKit.Audio;
using System.Runtime.InteropServices;

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPeak { void GetPeakValue(out float peak); }

static class Physical
{
    // Observe the test PID independently of the mixer's snapshot and routing policy.
    public static float Peak(string deviceId, int pid)
    {
        var devices = (IEndpoints)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;
        var release = new Stack<object>();
        release.Push(devices);
        try
        {
            devices.GetDevice(deviceId, out var device); release.Push(device);
            device.Activate(typeof(ISessions).GUID, 23, 0, out var obj); release.Push(obj);
            ((ISessions)obj).GetSessionEnumerator(out var sessions); release.Push(sessions);
            sessions.GetCount(out int count);
            float max = 0;
            for (int i = 0; i < count; i++)
            {
                sessions.GetSession(i, out var item); release.Push(item);
                var stream = (IStreamInfo)item;
                if (stream.Pid(out int id) != 0 || id != pid) continue;
                stream.GetState(out int state);
                if (state != 1) continue;
                for (int j = 0; j < 20; j++)
                {
                    ((IPeak)item).GetPeakValue(out float value);
                    max = Math.Max(max, value); Thread.Sleep(10);
                }
            }
            return max;
        }
        finally { foreach (var obj in release) Marshal.ReleaseComObject(obj); }
    }
}
