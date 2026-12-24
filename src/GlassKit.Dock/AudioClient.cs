using GlassKit.Core;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Channels;

namespace GlassKit.Dock;

sealed class AudioClient(Action<AudioState?> update,string pipeName=AudioState.Pipe) : IDisposable
{
    readonly CancellationTokenSource stop=new();
    volatile Channel<AudioCommand>? queue;
    public void Send(AudioCommand command)=>queue?.Writer.TryWrite(command);
    public async Task Run(){
        var cancel=stop.Token;
        while(!cancel.IsCancellationRequested){
            try{
                await using var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,
                    PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.ConnectAsync(300,cancel);
                using var reader=new StreamReader(pipe,leaveOpen:true);
                using var writer=new StreamWriter(pipe,leaveOpen:true){AutoFlush=true};
                using var session=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                var commands=Channel.CreateBounded<AudioCommand>(new BoundedChannelOptions(64){FullMode=BoundedChannelFullMode.DropOldest});
                queue=commands;
                var sending=Task.Run(async ()=>{
                    await foreach(var cmd in commands.Reader.ReadAllAsync(session.Token))
                        await writer.WriteLineAsync(JsonSerializer.Serialize(cmd).AsMemory(),session.Token);
                });
                try{
                    while(await reader.ReadLineAsync(cancel) is {} line)
                        update(JsonSerializer.Deserialize<AudioState>(line));
                }finally{queue=null;update(null);session.Cancel();await sending;}
            }catch(Exception) when(!cancel.IsCancellationRequested){}
            await Task.Delay(4000,cancel);
        }
    }
    public void Dispose()=>stop.Cancel();
}
