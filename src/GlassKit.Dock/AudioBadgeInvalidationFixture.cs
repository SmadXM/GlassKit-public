using GlassKit.Core;
using System.Diagnostics;
using System.IO;

namespace GlassKit.Dock;

// CLI-only deterministic snapshot fixture. No window creation, settings,
// named pipes or live Audio/Desktop. The predicate under test is the actual
// Dock callback gate; a requested paint is counted, not a measured GPU frame.
static class AudioBadgeInvalidationFixture
{
    static AudioLevel App(string path,int level=40,bool muted=false,bool playing=false,bool mixed=false)=>
        new(path,level,muted,playing,"fixture-output",null,mixed);
    static AudioState State(params AudioLevel[] apps)=>new(apps,[]);
    static Tile TileFor(string key,params string[] windows)=>
        new(new Pin(key,key,key),windows.Select((p,i)=>new WindowInfo(i+1,100+i,"Fixture",p)).ToArray(),true);
    static bool Should(AudioState? previous,AudioState? next,Tile[] tiles,
        bool visible=true,bool hiding=false,bool indicators=true,bool audioEnabled=true)=>
        AudioBadgeInvalidation.ShouldRedraw(visible,hiding,indicators,audioEnabled,tiles,previous,next);
    readonly record struct Transition(AudioState? Before,AudioState? After,bool Paint);
    readonly record struct Sample(int Paints,long Bytes,double Ms);
    static Sample Count(Transition[] updates,Tile[] tiles,bool legacy)
    {
        int paints=0;
        long allocated=GC.GetAllocatedBytesForCurrentThread(),start=Stopwatch.GetTimestamp();
        foreach(var update in updates)
            if(legacy?true:Should(update.Before,update.After,tiles))paints++;
        return new(paints,GC.GetAllocatedBytesForCurrentThread()-allocated,Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var lines=new List<string>();bool ok=true;
        void Check(string title,bool condition){lines.Add((condition?"PASS ":"FAIL ")+title);ok&=condition;}
        const string app=@"X:\Fixture\App.exe",other=@"X:\Fixture\Other.exe",key=@"X:\Fixture\Shortcut.exe";
        Tile[] tiles=[TileFor(key,app,other)];
        var silent=State(App(app));
        var playing=State(App(app,playing:true));
        var muted=State(App(app,muted:true));
        Check("visible volume-only snapshot does not request another Dock paint",
            !Should(playing,State(App(app,level:95,playing:true)),tiles));
        Check("hidden app audio change does not paint a visible tile",
            !Should(playing,State(App(app,playing:true),App(other,muted:true)),tiles));
        Check("unchanged first window path takes precedence over launcher key",
            !Should(State(App(app,playing:true),App(key)),State(App(app,playing:true),App(key,playing:true)),tiles));
        Check("first visible tile uses its launcher key when no task is open",
            Should(State(App(key)),State(App(key,playing:true)),[TileFor(key)]));
        Check("case-insensitive first match keeps the same badge",
            !Should(playing,State(App(app.ToUpperInvariant(),playing:true)),tiles));
        Check("muted paint ignores playing and mixed flags, same actual glyph",
            !Should(muted,State(App(app,level:22,muted:true,playing:true,mixed:true)),tiles));
        Check("playing entry requests paint",Should(silent,playing,tiles));
        Check("playing exit requests paint",Should(playing,silent,tiles));
        Check("mute entry and exit request paint",
            Should(playing,muted,tiles)&&Should(muted,playing,tiles));
        Check("removing visible audio entry removes badge",Should(playing,State(),tiles));
        Check("duplicate app entries use first result exactly as AudioState.Find",
            !Should(playing,State(App(app,playing:true),App(app,muted:true)),tiles)&&
              Should(playing,State(App(app,muted:true),App(app,playing:true)),tiles));
        Check("disconnect/reconnect retain old invalidation even with no badge",
            Should(silent,null,tiles)&&Should(null,silent,tiles));
        Check("disconnected no-op stays quiet",!Should(null,null,tiles));
        Check("hidden, hiding or indicator-disabled callbacks never request paint",
            !Should(playing,muted,tiles,visible:false)&&!Should(playing,muted,tiles,hiding:true)&&
            !Should(playing,muted,tiles,indicators:false));
        Check("disabled audio ignores badge changes but preserves reconnect invalidation",
            !Should(playing,muted,tiles,audioEnabled:false)&&Should(null,playing,tiles,audioEnabled:false));
        // This optimization must not introduce a new UI-thread exception while
        // inspecting an old malformed snapshot. Fall back to the former paint
        // request; transport/renderer validation is not part of this change.
        bool SafeRequest(AudioState previous,AudioState next){
            try{return Should(previous,next,tiles);}catch(ArgumentNullException){return false;}catch(NullReferenceException){return false;}
        }
        var malformedArray=new AudioState(null!,[]);
        var malformedEntry=new AudioState([null!,App(app)],[]);
        Check("malformed previous snapshot fails open to old paint without throwing",
            SafeRequest(malformedArray,playing)&&SafeRequest(malformedEntry,playing));
        Check("malformed incoming snapshot fails open to old paint without throwing",
            SafeRequest(playing,malformedArray)&&SafeRequest(playing,malformedEntry));
        // Identical 2,048 snapshot callback opportunities for both old and new.
        // 31 volume/unrelated-app updates per block, followed by one real visual
        // change. This is deliberately labelled a synthetic workload, not a
        // claim about the frequencies in a user's audio session.
        var sequence=new List<Transition>();AudioState prior=playing;bool active=true;
        for(int batch=0;batch<64;batch++){
            for(int i=0;i<31;i++){
                var next=State(App(app,level:i,playing:active),App(other,muted:i%2==0));
                sequence.Add(new(prior,next,false));prior=next;
            }
            active=!active;var transition=State(App(app,playing:active));
            sequence.Add(new(prior,transition,true));prior=transition;
        }
        var updates=sequence.ToArray();int expected=updates.Count(x=>x.Paint);
        foreach(var update in updates)
            if(Should(update.Before,update.After,tiles)!=update.Paint){Check("every synthetic callback matches the expected paint state",false);break;}
        Check("every synthetic callback matches the expected paint state",updates.All(u=>Should(u.Before,u.After,tiles)==u.Paint));
        for(int i=0;i<6;i++){_=Count(updates,tiles,false);_=Count(updates,tiles,true);}
        var old=Count(updates,tiles,true);var newer=Count(updates,tiles,false);
        Check("equal-call paint count keeps every required change and suppresses only redundant updates",
            old.Paints==updates.Length&&newer.Paints==expected&&expected==64);
        lines.Add($"TRACE callbacks={updates.Length}; old requests={old.Paints}; new requests={newer.Paints}; required={expected}; new predicate allocated bytes={newer.Bytes}; legacy predicate ms={old.Ms:F3}; new predicate ms={newer.Ms:F3}");
        lines.Add("LIMIT: synthetic immutable snapshots only; counts requested paints, not rendered frames or physical desktop performance. No user audio, window, settings or services touched.");
        lines.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(directory,"AudioBadgeInvalidation.txt"),lines);
        return ok?0:6;
    }
}
