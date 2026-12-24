using GlassKit.Core;
using System.Text.Json;

// Pure data only: never starts Engine, device enumeration, Discord or audio streams.
static class QuickControls
{
    public static int Run(){
        int n=0;
        void Check(bool ok,string title){if(!ok)throw new InvalidOperationException(title);Console.WriteLine("PASS "+title);n++;}
        var path=@"C:\Fixtures\Demo.exe";var other=@"D:\Fixtures\Demo.exe";
        var app=new AudioLevel(path,62,false,true,"Fixture speaker",null);
        var mic=new MicrophoneControl("fixture-capture-1","Fixture microphone",false);
        var state=new AudioState([app],[],QuickControls:true,Microphone:mic);
        AudioCommand mute=new(path,"quick-mute",1,ExpectedMute:false);
        AudioCommand micMute=new(":microphone:","quick-mute-input",1,mic.Endpoint,ExpectedMute:false);
        Check(QuickAudioPolicy.AcceptPlayback(state,mute),"exact executable, explicit expected and opposite desired state accepted");
        Check(!QuickAudioPolicy.AcceptPlayback(state,mute with{Path=other}),"same executable basename on other disk denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state,mute with{Path="Demo.exe"}),"nonabsolute executable denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state,mute with{ExpectedMute=true}),"stale rendered mute state denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state,mute with{ExpectedMute=null}),"missing expected state denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state,mute with{Value=2})&&!QuickAudioPolicy.AcceptPlayback(state,mute with{Value=0}),"invalid/no-op desired state denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state with{Apps=[app,app]},mute),"duplicated app state denied");
        Check(!QuickAudioPolicy.AcceptPlayback(state with{Apps=[app with{MuteMixed=true}]},mute),"mixed mute is denied rather than inferred");
        Check(!QuickAudioPolicy.AcceptPlayback(state with{QuickControls=false},mute),"old server cannot claim guarded command support");
        Check(QuickAudioPolicy.MutesMatch([false,false],false)&&!QuickAudioPolicy.MutesMatch([false,true],false)&&!QuickAudioPolicy.MutesMatch([],false),"every current stream reobserved before mutation, mixed and empty denied");
        Check(QuickAudioPolicy.CaptureEndpoint("a","a")=="a"&&QuickAudioPolicy.CaptureEndpoint("a","b")==null&&QuickAudioPolicy.CaptureEndpoint("a","")==null,"distinct or unknown multimedia/communications capture defaults are unsafe");
        Check(QuickAudioPolicy.AcceptMicrophone(state,micMute),"explicit current endpoint and expected state accepted");
        Check(!QuickAudioPolicy.AcceptMicrophone(state,micMute with{Output="different"}),"default input switched; stale endpoint denied");
        Check(!QuickAudioPolicy.AcceptMicrophone(state,micMute with{ExpectedMute=true})&&!QuickAudioPolicy.AcceptMicrophone(state,micMute with{ExpectedMute=null}),"stale or absent input state denied");
        Check(!QuickAudioPolicy.AcceptMicrophone(state with{Microphone=null},micMute),"unavailable or ambiguous capture input denied");
        Check(!QuickAudioPolicy.AcceptMicrophone(state,micMute with{Value=2})&&!QuickAudioPolicy.AcceptMicrophone(state,micMute with{Action="mute"}),"other command or invalid desired state denied");
        Check(!QuickAudioPolicy.AcceptMicrophone(state,micMute with{Path=path}),"no per-app input impersonation");
        var old=JsonSerializer.Deserialize<AudioState>("""{"Apps":[],"Outputs":[]} """)!;
        Check(!old.QuickControls&&old.Microphone==null,"legacy snapshot has no quick capabilities");
        var round=JsonSerializer.Deserialize<AudioState>(JsonSerializer.Serialize(state));
        var command=JsonSerializer.Deserialize<AudioCommand>(JsonSerializer.Serialize(micMute));
        Check(round?.Microphone==mic&&round.QuickControls&&command==micMute,"additive JSON contract round trips exact state and endpoint");
        Console.WriteLine($"RESULT PASS {n}; synthetic provider, no real device access");return 0;
    }
}