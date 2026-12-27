using GlassKit.Core;
using System.IO;
using System.Threading.Channels;

namespace GlassKit.Audio;

// Transport only. Production and the two-process fixture use the same session;
// no engine, UI or device enumeration is required to exercise it.
internal static class AudioPipeSession
{
    internal static async Task Run(Stream pipe,ChannelReader<bool> dirty,Func<AudioState> snapshot,
        Func<AudioCommand,CancellationToken,Task<AudioDelivery>> apply,CancellationToken cancel){
        using var session=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var ct=session.Token;
        using var writes=new SemaphoreSlim(1);
        async Task Write(AudioFrame frame){
            await writes.WaitAsync(ct);
            try{await AudioWire.Write(pipe,frame,AudioWire.StateLimit,ct);}finally{writes.Release();}
        }
        async Task Push(){
            await foreach(bool _ in dirty.ReadAllAsync(ct))await Write(new(2,"state",State:snapshot()));
        }
        async Task Commands(){
            long last=0;
            Task<AudioFrame>? next=AudioWire.Read(pipe,AudioWire.CommandLimit,ct).AsTask();
            try{
                while(true){
                    var req=await next;
                    if(req is not {Kind:"command",Command:{} cmd,State:null,Result:null}||req.Id<=last)
                        throw new InvalidDataException("Invalid Audio request");
                    last=req.Id;
                    // While the worker handles this request, detect EOF instead of executing a stale gesture after disconnect.
                    next=AudioWire.Read(pipe,AudioWire.CommandLimit,ct).AsTask();
                    using var life=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    life.CancelAfter(TimeSpan.FromSeconds(3));
                    AudioDelivery result;
                    async Task<AudioDelivery> Execute(){
                        try{return await apply(cmd,life.Token).WaitAsync(life.Token);}
                        catch(Exception) when(!ct.IsCancellationRequested){return AudioDelivery.Unconfirmed;}
                    }
                    var work=Execute();
                    if(await Task.WhenAny(work,next)==next&&!work.IsCompleted){
                        life.Cancel();await work;
                        await next;throw new InvalidDataException("Audio request already in flight");
                    }
                    result=await work;
                    await Write(new(2,"ack",req.Id,Result:result));
                }
            }finally{
                session.Cancel();
                if(next!=null)try{await next;}catch(Exception) when(ct.IsCancellationRequested){}
            }
        }
        await Write(new(2,"state",State:snapshot()));
        var reader=Commands();var sender=Push();
        try{await await Task.WhenAny(reader,sender);}
        finally{
            session.Cancel();
            try{await Task.WhenAll(reader,sender);}catch(Exception) when(ct.IsCancellationRequested){}
        }
    }
}
