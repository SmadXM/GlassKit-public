using GlassKit.Core;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Principal;

namespace GlassKit;

internal record SharedLook(Theme Theme=Theme.System, Effects Effects=Effects.Glass,bool Motion=true,bool Audio=false,bool Dock=false,GlassStyle Material=GlassStyle.Liquid)
{
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassKit");
    static string FileName=>Path.Combine(Root,"appearance-v1.json");
    public static SharedLook Load(){
        try{
            return Parse(File.ReadAllText(FileName));
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }
    internal static SharedLook Parse(string json){
        if(JsonSerializer.Deserialize<SharedLook>(json) is not {} s||!Enum.IsDefined(s.Theme)||!Enum.IsDefined(s.Effects))return new();
        // An unknown material must not discard the user's previous theme, effects or module choices.
        return Enum.IsDefined(s.Material)?s:s with{Material=GlassStyle.Liquid};
    }
    public void Save(){
        SaveTo(FileName);
    }
    internal void SaveTo(string file){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var tmp=file+"."+Guid.NewGuid();
        File.WriteAllText(tmp,JsonSerializer.Serialize(this));File.Move(tmp,file,true);
    }
}
internal static class MacShellIdentity{
    public const string Title="GlassKit · Menu Bar",Anchor="GlassKit.MenuAnchor.v1",Sentinel="GlassKit.MenuBar.v1";
}
internal record BarPlan(int Mode=0,bool Widgets=true,bool Tray=true,int Height=52,int Gap=10,int Margin=18,
    bool Overflow=true,bool Language=true,bool Network=true,bool Volume=true,bool Bluetooth=true,
    bool Battery=true,bool Clock=true,bool Date=true,bool Notices=true,int Motion=100,bool Reverse=false,int Icon=30,bool Magnify=true,int Intensity=1,bool ReserveSpace=false,bool AutoHideFloating=false,bool ShowFloatingHandles=false,int CenterPinHotkey=0,bool MacMode=false,bool KeepCenterVisible=false,bool MacKeyboardShortcuts=false,CornerPlan? Corners=null);
internal record LinkOptions(bool Audio,bool Wheel,bool Indicators,bool Connected=false,BarPlan? Bar=null);
internal record Request(string Command,LinkOptions? Link=null,int Protocol=1,Guid Token=default);
internal record Reply(Guid Token,string Id,string Name,string Version,int Pid,string[] Commands,string[] Parameters,
    LinkOptions? Link,Theme Theme,Effects Effects,string State="running",int Protocol=1);

internal sealed class ModuleControl : IDisposable
{
    readonly CancellationTokenSource stop=new();
    static string Pipe(string id){
        using var user=WindowsIdentity.GetCurrent();
        using var process=Process.GetCurrentProcess();
        return $"GlassKit.{user.User}.{process.SessionId}.{id}.Control.v1";
    }
    static async Task Send<T>(Stream stream,T value,CancellationToken cancel){
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value);
        if(bytes.Length>16384)throw new InvalidDataException();
        await stream.WriteAsync(BitConverter.GetBytes(bytes.Length),cancel);
        await stream.WriteAsync(bytes,cancel);
    }
    static async Task<T> Read<T>(Stream stream,CancellationToken cancel){
        byte[] header=new byte[4];await stream.ReadExactlyAsync(header,cancel);
        int length=BitConverter.ToInt32(header);
        if(length is <1 or >16384)throw new InvalidDataException();
        var body=new byte[length];await stream.ReadExactlyAsync(body,cancel);
        return JsonSerializer.Deserialize<T>(body)??throw new InvalidDataException();
    }
    public static async Task<Reply> Ask(string id,string action="status",LinkOptions? link=null){
        using var limit=new CancellationTokenSource(2000);
        await using var pipe=new NamedPipeClientStream(".",Pipe(id),PipeDirection.InOut,PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous);
        await pipe.ConnectAsync(500,limit.Token);
        var request=new Request(action,link,Token:Guid.NewGuid());
        await Send(pipe,request,limit.Token);
        var reply=await Read<Reply>(pipe,limit.Token);
        if(reply.Token!=request.Token||reply.Protocol!=1||reply.Id!=id||reply.State!="running")throw new InvalidDataException("Несовместимый ответ модуля");
        return reply;
    }
    public ModuleControl(string id,Action<Action> post,Func<Request,(LinkOptions?,Theme,Effects)> handle,Action quit){
        var cancel=stop.Token;
        string[] commands=id=="Dock"?["status","stop","settings","appearance","integration","taskbar","restore"]:["status","stop","settings","appearance"];
        var name=Pipe(id);
        _=Task.Run(async ()=>{
            while(!cancel.IsCancellationRequested){
                try{
                    await using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                        PipeOptions.CurrentUserOnly|PipeOptions.Asynchronous);
                    await pipe.WaitForConnectionAsync(cancel);
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    limit.CancelAfter(2000);
                    var token=limit.Token;
                    var req=await Read<Request>(pipe,token);
                    if(req.Protocol!=1||!commands.Contains(req.Command))continue;
                    var ready=new TaskCompletionSource<Reply>(TaskCreationOptions.RunContinuationsAsynchronously);
                    post(()=>{
                        if(token.IsCancellationRequested)return;
                        try{
                            var (link,theme,effects)=handle(req);
                            ready.TrySetResult(new(req.Token,id,"Glass "+id,typeof(ModuleControl).Assembly.GetName().Version!.ToString(3),
                                Environment.ProcessId,commands,link==null?["theme","effects","motion"]:["theme","effects","motion","audio","wheel","indicators"],link,theme,effects));
                        }catch(Exception e){ready.TrySetException(e);}
                    });
                    await Send(pipe,await ready.Task.WaitAsync(token),token);
                    if(req.Command=="stop"){post(quit);return;}
                }catch(Exception){if(!cancel.IsCancellationRequested)await Task.Delay(150);}
            }
        });
    }
    public void Dispose()=>stop.Cancel();
}
