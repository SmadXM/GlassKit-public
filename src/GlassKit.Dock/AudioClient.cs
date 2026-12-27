using GlassKit.Core;
using System.IO;
using System.IO.Pipes;
using System.Threading.Channels;

namespace GlassKit.Dock;

sealed class AudioClient(Action<AudioState?> update,string? pipeName=null,Action<AudioDelivery>? report=null) : IDisposable
{
    readonly CancellationTokenSource stop=new();
    volatile Session? connected;
    sealed record Job(AudioCommand Command){
        internal readonly TaskCompletionSource<AudioDelivery> Done=new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    sealed class Session
    {
        readonly object sync=new();
        readonly LinkedList<Job> pending=[];
        readonly Channel<bool> wake=Channel.CreateBounded<bool>(1);
        Job? active;long serial;bool closed;
        static bool Set(AudioCommand c)=>c.Action is "volume" or "mute"&&c.ExpectedMute==null;
        internal Task<AudioDelivery> Post(AudioCommand cmd){
            lock(sync){
                if(closed)return Task.FromResult(AudioDelivery.Disconnected);
                var job=new Job(cmd);
                if(Set(cmd)){
                    for(var node=pending.Last;node!=null&&Set(node.Value.Command);node=node.Previous){
                        var old=node.Value.Command;
                        if(old.Action==cmd.Action&&string.Equals(old.Path,cmd.Path,StringComparison.OrdinalIgnoreCase)&&old.Output==cmd.Output){
                            pending.Remove(node);node.Value.Done.TrySetResult(AudioDelivery.Superseded);break;
                        }
                    }
                }
                if(pending.Count>=64)return Task.FromResult(AudioDelivery.Busy);
                pending.AddLast(job);wake.Writer.TryWrite(true);return job.Done.Task;
            }
        }
        internal void Close(){
            lock(sync){
                closed=true;active?.Done.TrySetResult(AudioDelivery.Unconfirmed);active=null;
                foreach(var job in pending)job.Done.TrySetResult(AudioDelivery.Disconnected);
                pending.Clear();wake.Writer.TryComplete();
            }
        }
        internal void Ack(AudioFrame f){
            lock(sync){
                if(active==null||f.Id!=serial||f.Result is not (AudioDelivery.Applied or AudioDelivery.Accepted or AudioDelivery.Rejected or AudioDelivery.Unconfirmed))
                    throw new InvalidDataException("Mismatched Audio acknowledgement");
                active.Done.TrySetResult(f.Result.Value);active=null;
            }
        }
        internal async Task SendLoop(Stream pipe,CancellationToken cancel){
            await foreach(bool _ in wake.Reader.ReadAllAsync(cancel)){
                while(true){
                    Job job;long id;
                    lock(sync){
                        if(closed||pending.First is not {} node)break;
                        job=node.Value;pending.RemoveFirst();active=job;id=++serial;
                    }
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    limit.CancelAfter(TimeSpan.FromSeconds(4));
                    await AudioWire.Write(pipe,new(2,"command",id,Command:job.Command),AudioWire.CommandLimit,limit.Token);
                    await job.Done.Task.WaitAsync(limit.Token);
                }
            }
        }
    }

    public Task<AudioDelivery> SendAsync(AudioCommand cmd)=>connected?.Post(cmd)??Task.FromResult(AudioDelivery.Disconnected);
    public void Send(AudioCommand cmd)=>_=Notify(SendAsync(cmd));
    async Task Notify(Task<AudioDelivery> result){var value=await result.ConfigureAwait(false);report?.Invoke(value);}

    static AudioState Snapshot(AudioFrame msg)=>msg is {Kind:"state",Id:0,State:{Apps:not null,Outputs:not null} state,Command:null,Result:null}
        ?state:throw new InvalidDataException("Expected valid Audio snapshot");
    public async Task Run(){
        var cancel=stop.Token;int retry=100;
        try{
            while(!cancel.IsCancellationRequested){
                try{
                    await using var pipe=new NamedPipeClientStream(".",pipeName??AudioState.Pipe,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                    await pipe.ConnectAsync(250,cancel);
                    using var link=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    using var hello=CancellationTokenSource.CreateLinkedTokenSource(cancel);hello.CancelAfter(1500);
                    var first=Snapshot(await AudioWire.Read(pipe,AudioWire.StateLimit,hello.Token));
                    var session=new Session();connected=session;retry=100;
                    async Task Read(){
                        for(;;){
                            var frame=await AudioWire.Read(pipe,AudioWire.StateLimit,link.Token);
                            if(frame.Kind=="ack"&&frame.Command==null&&frame.State==null)session.Ack(frame);
                            else update(Snapshot(frame));
                        }
                    }
                    Task reader=Task.CompletedTask,writer=Task.CompletedTask;
                    try{
                        update(first);reader=Read();writer=session.SendLoop(pipe,link.Token);
                        await await Task.WhenAny(reader,writer);
                    }finally{
                        connected=null;session.Close();link.Cancel();pipe.Close();
                        try{await Task.WhenAll(reader,writer);}catch(Exception) when(link.IsCancellationRequested){}
                        update(null);
                    }
                }catch(Exception e) when(e is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){}
                await Task.Delay(retry,cancel);retry=Math.Min(retry*2,800);
            }
        }catch(OperationCanceledException) when(cancel.IsCancellationRequested){}
    }
    public void Dispose()=>stop.Cancel();
}
