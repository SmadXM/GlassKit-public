using GlassKit.Core;
using System.IO.Pipes;
using System.Threading.Channels;

namespace GlassKit.Audio;

sealed class DockLink : IDisposable
{
    readonly CancellationTokenSource stop=new();
    readonly Channel<bool> dirty=System.Threading.Channels.Channel.CreateBounded<bool>(1);
    volatile Snapshot current=Snapshot.Empty;
    readonly Task server;
    volatile Preferences options=Preferences.Load();
    public void Configure(Preferences prefs){options=prefs;dirty.Writer.TryWrite(true);}
    public DockLink(Engine engine,Action mixer)=>server=Task.Run(()=>Listen(engine,mixer,stop.Token));
    public void Publish(Snapshot snapshot){current=snapshot;dirty.Writer.TryWrite(true);}
    static bool Allowed(Mix a,Preferences p)=>a.Path!=Engine.SystemKey&&!p.Excludes(a.Path);
    AudioState State(){
        var s=current;var prefs=options;
        return new(s.Apps.Where(a=>Allowed(a,prefs)).Select(a=>
            new AudioLevel(a.Path,a.Level,a.Muted,a.Playing,string.Join(" · ",a.Devices.Select(s.DeviceName)),a.Preference,a.MuteMixed)).ToArray(),
            s.Outputs.Select(d=>new AudioTarget(d.Id,d.Name)).Prepend(new("","По умолчанию")).ToArray(),s.Master,true);
    }
    Task<AudioDelivery> Dispatch(Engine engine,Action mixer,AudioCommand cmd,CancellationToken life){
        static Task<AudioDelivery> Refuse()=>Task.FromResult(AudioDelivery.Rejected);
        var ready=new TaskCompletionSource<AudioDelivery>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(AudioDelivery value)=>ready.TrySetResult(value);
        if(string.IsNullOrEmpty(cmd.Path)||string.IsNullOrEmpty(cmd.Action)||life.IsCancellationRequested)return Refuse();
        bool Active()=>!life.IsCancellationRequested;
        if(cmd.Path==":master:"){
            if(cmd.Action=="mixer"&&cmd.Output==null){mixer();return Task.FromResult(AudioDelivery.Accepted);}
            if(cmd.Output is not {} endpoint||current.Master?.Preferred!=endpoint||cmd.ExpectedMute!=null)return Refuse();
            if(cmd.Action=="volume"&&cmd.Value is >=0 and <=100)engine.SetMaster(endpoint,Active,cmd.Value,null,Done);
            else if(cmd.Action=="mute"&&cmd.Value is 0 or 1)engine.SetMaster(endpoint,Active,null,cmd.Value!=0,Done);
            else return Refuse();
            return ready.Task;
        }
        if(current.Find(cmd.Path) is not {} a||!Allowed(a,options))return Refuse();
        bool Valid()=>Active()&&current.Find(a.Path) is {} actual&&Allowed(actual,options);
        if(cmd.Action=="quick-mute"){
            AudioState Build(Mix m)=>new([new(m.Path,m.Level,m.Muted,m.Playing,"",null,m.MuteMixed)],[],QuickControls:true);
            if(!QuickAudioPolicy.AcceptPlayback(Build(a),cmd))return Refuse();
            engine.SetQuickPlayback(a.Path,cmd.ExpectedMute!.Value,cmd.Value==1,()=>Valid()&&current.Find(a.Path) is {} actual&&QuickAudioPolicy.AcceptPlayback(Build(actual),cmd),Done);
            return ready.Task;
        }
        if(cmd.ExpectedMute!=null)return Refuse();
        switch(cmd.Action){
            case "volume" when cmd.Output==null&&cmd.Value is >=0 and <=100:engine.Apply(a.Path,Valid,level:cmd.Value,done:Done);break;
            case "step" when cmd.Output==null&&cmd.Value is >=-20 and <=20:engine.Apply(a.Path,Valid,delta:cmd.Value,done:Done);break;
            case "mute" when cmd.Output==null&&cmd.Value is 0 or 1:engine.Apply(a.Path,Valid,muted:cmd.Value!=0,done:Done);break;
            case "output" when a.Preference!=null&&cmd.Output!=null:engine.Apply(a.Path,Valid,route:cmd.Output,done:Done);break;
            default:return Refuse();  // In particular, never accept a global capture action from a Dock app card.
        }
        return ready.Task;
    }
    async Task Listen(Engine engine,Action mixer,CancellationToken cancel){
        var name=AudioState.Pipe;
        while(!cancel.IsCancellationRequested){
            try{
                await using var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancel);
                dirty.Reader.TryRead(out _); // the new client receives the latest complete state before any deltas
                await AudioPipeSession.Run(pipe,dirty.Reader,State,(c,t)=>Dispatch(engine,mixer,c,t),cancel);
            }catch(OperationCanceledException) when(cancel.IsCancellationRequested){break;}
            catch(Exception){if(!cancel.IsCancellationRequested)try{await Task.Delay(80,cancel);}catch(OperationCanceledException){break;}}
        }
    }
    public void Dispose(){stop.Cancel();if(server.Wait(1200))stop.Dispose();}
}
