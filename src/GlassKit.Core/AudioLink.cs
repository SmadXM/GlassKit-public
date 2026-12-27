namespace GlassKit.Core;

public record AudioTarget(string Id,string Name);
public record AudioLevel(string Path,int Level,bool Muted,bool Playing,string Actual,string? Preferred,bool MuteMixed=false);
public record MicrophoneControl(string Endpoint,string Name,bool Muted);
public record AudioState(AudioLevel[] Apps,AudioTarget[] Outputs,AudioLevel? Master=null,bool QuickControls=false,MicrophoneControl? Microphone=null)
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")] public static string Pipe=>AudioWire.CurrentPipe();
    public AudioLevel? Find(string path){
        // The Dock calls this once per visible tile per animation frame when audio badges are enabled.
        // Preserve Array.Find's ordering/null semantics without a capturing predicate.
        var apps=Apps;
        ArgumentNullException.ThrowIfNull(apps,"array");
        foreach(var app in apps)
            if(string.Equals(app.Path,path,StringComparison.OrdinalIgnoreCase))return app;
        return null;
    }
}

public record AudioCommand(string Path,string Action,int Value=0,string? Output=null,bool? ExpectedMute=null);

// Additive opt-in capability. Legacy services ignore these action names; no client-side
// assumed state. The provider rechecks live stream/endpoint state before changing it.
public static class QuickAudioPolicy
{
    public const string MicrophonePath=":microphone:";
    public static bool MutesMatch(IEnumerable<bool> states,bool expected){var all=states.ToArray();return all.Length>0&&all.All(s=>s==expected);}
    public static string? CaptureEndpoint(string? multimedia,string? communications)=>
        !string.IsNullOrEmpty(multimedia)&&string.Equals(multimedia,communications,StringComparison.Ordinal)?multimedia:null;
    public static AudioLevel? Playback(AudioState? state,string? path){
        if(state?.QuickControls!=true||string.IsNullOrEmpty(path)||!Path.IsPathFullyQualified(path))return null;
        var matches=state.Apps.Where(a=>string.Equals(a.Path,path,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1&&!matches[0].MuteMixed?matches[0]:null;
    }
    static bool Opposite(AudioCommand command,bool expected)=>command.ExpectedMute==expected&&command.Value==(expected?0:1);
    public static bool AcceptPlayback(AudioState state,AudioCommand command)=>command.Action=="quick-mute"&&command.Output==null&&
        Playback(state,command.Path) is {} app&&Opposite(command,app.Muted);
    public static bool AcceptMicrophone(AudioState state,AudioCommand command)=>state.QuickControls&&command.Path==MicrophonePath&&command.Action=="quick-mute-input"&&
        state.Microphone is {} microphone&&microphone.Endpoint.Length>0&&command.Output==microphone.Endpoint&&Opposite(command,microphone.Muted);
}