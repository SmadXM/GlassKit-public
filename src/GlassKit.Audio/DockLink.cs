using GlassKit.Core;
using System.IO.Pipes;
using System.Text.Json;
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
    public void Publish(Snapshot snapshot){
        current=snapshot;
        dirty.Writer.TryWrite(true);
    }
    static bool Allowed(Mix a, Preferences p)=>a.Path!=Engine.SystemKey&&!p.Excludes(a.Path);
    async Task Push(StreamWriter writer,CancellationToken cancel){
        while(await dirty.Reader.ReadAsync(cancel)){
            var s=current;
            var prefs=options;
            var state=new AudioState(s.Apps.Where(a=>Allowed(a,prefs)).Select(a=>
                new AudioLevel(a.Path,a.Level,a.Muted,a.Playing,string.Join(" · ",a.Devices.Select(s.DeviceName)),a.Preference,a.MuteMixed)).ToArray(),
                s.Outputs.Select(d=>new AudioTarget(d.Id,d.Name)).Prepend(new("","По умолчанию")).ToArray(),s.Master,true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(state).AsMemory(),cancel);
        }
    }
    async Task Listen(Engine engine,Action mixer,CancellationToken cancel){
        while(!cancel.IsCancellationRequested){
            try{
                await using var pipe=new NamedPipeServerStream(AudioState.Pipe,PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(cancel);
                using var session=CancellationTokenSource.CreateLinkedTokenSource(cancel);
                using var reader=new StreamReader(pipe,leaveOpen:true);
                using var writer=new StreamWriter(pipe,leaveOpen:true){AutoFlush=true};
                dirty.Writer.TryWrite(true);
                var push=Push(writer,session.Token);
                try{
                    while(await reader.ReadLineAsync(cancel) is {Length: <= 8192} line){
                        if(JsonSerializer.Deserialize<AudioCommand>(line) is not {} cmd)continue;
                        // A Dock app card can never issue a Windows capture-endpoint change, even if an older client asks.
                        if(cmd.Action=="quick-mute-input")continue;
                        if(cmd.Action=="quick-mute"){
                            bool ValidSession()=>!session.IsCancellationRequested;
                            if(current.Find(cmd.Path) is {} level&&Allowed(level,options)){
                                AudioState Build(Mix a)=>new([new(a.Path,a.Level,a.Muted,a.Playing,"",null,a.MuteMixed)],[],QuickControls:true);
                                if(QuickAudioPolicy.AcceptPlayback(Build(level),cmd))engine.SetQuickPlayback(level.Path,cmd.ExpectedMute!.Value,cmd.Value==1,
                                    ()=>ValidSession()&&current.Find(level.Path) is {} actual&&Allowed(actual,options)&&QuickAudioPolicy.AcceptPlayback(Build(actual),cmd));
                            }
                            continue;
                        }
                        if(cmd.Path==":master:"){
                            if(cmd.Action=="mixer")mixer();
                            else if(cmd.Output is {} endpoint&&current.Master?.Preferred==endpoint)
                                engine.SetMaster(endpoint,()=>!session.IsCancellationRequested,
                                    cmd.Action=="volume"?cmd.Value:null,cmd.Action=="mute"?cmd.Value!=0:null);
                            continue;
                        }
                        if(current.Find(cmd.Path) is not {} a || !Allowed(a,options))continue;
                        bool Valid()=>!session.IsCancellationRequested&&current.Find(a.Path)!=null;
                        switch(cmd.Action){
                            case "volume" when cmd.Value is >=0 and <=100:engine.Apply(a.Path,Valid,level:cmd.Value);break;
                            case "step" when cmd.Value is >=-20 and <=20:engine.Apply(a.Path,Valid,delta:cmd.Value);break;
                            case "mute":engine.Apply(a.Path,Valid,muted:cmd.Value!=0);break;
                            case "output" when a.Preference!=null && cmd.Output!=null:
                                engine.Apply(a.Path,Valid,route:cmd.Output);break;
                        }
                    }
                }finally{session.Cancel();await push;}
            }catch(OperationCanceledException){}catch(Exception){if(!cancel.IsCancellationRequested)await Task.Delay(500);}
        }
    }
    public void Dispose(){stop.Cancel();server.Wait(1200);stop.Dispose();}
}
