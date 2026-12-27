using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;

namespace GlassKit.Core;

// A decoded snapshot is authoritative. Applied means the provider completed; Accepted is
// used only for the asynchronous mixer-open request, not for volume/mute/routing.
public enum AudioDelivery { Applied=1, Accepted, Rejected, Unconfirmed, Disconnected, Busy, Superseded }
public sealed record AudioFrame(int Version, string Kind, long Id=0, AudioState? State=null, AudioCommand? Command=null, AudioDelivery? Result=null);
public static class AudioWire
{
    public const int Version=2;
    public const int CommandLimit=8192, StateLimit=512*1024;
    [SupportedOSPlatform("windows")]
    internal static string CurrentPipe(){
        using var id=WindowsIdentity.GetCurrent();
        using var process=Process.GetCurrentProcess();
        return ScopedName(id.User?.Value??throw new InvalidOperationException("No Windows SID"),process.SessionId);
    }
    public static string ScopedName(string sid,int session)=>$"GlassKit.{sid}.{session}.Audio.v2";
    public static async ValueTask Write(Stream stream,AudioFrame frame,int max,CancellationToken cancel){
        byte[] body=JsonSerializer.SerializeToUtf8Bytes(frame);
        if(body.Length>max)throw new InvalidDataException("Audio IPC frame exceeds its bound");
        byte[] header=new byte[4];BinaryPrimitives.WriteInt32LittleEndian(header,body.Length);
        await stream.WriteAsync(header,cancel);await stream.WriteAsync(body,cancel);
    }
    public static async ValueTask<AudioFrame> Read(Stream stream,int max,CancellationToken cancel){
        byte[] header=new byte[4];await stream.ReadExactlyAsync(header,cancel);
        int n=BinaryPrimitives.ReadInt32LittleEndian(header);
        if(n<1||n>max)throw new InvalidDataException("Invalid Audio IPC frame size");
        byte[] body=new byte[n];await stream.ReadExactlyAsync(body,cancel);
        var msg=JsonSerializer.Deserialize<AudioFrame>(body);
        return msg is {Version:Version}?msg:throw new InvalidDataException("Incompatible Glass Audio; update both modules");
    }
}
