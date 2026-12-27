using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Threading;
using System.Text.Json;
using System.Text.Json.Nodes;
using GlassKit.Core;

internal static class SettingsLatencyCheck
{
    internal record Profile(int Icon=30,bool Mac=false);
    static Profile Read(string json)=>JsonSerializer.Deserialize<Profile>(json)!;
    static Task<Profile> Save(string path,Profile baseline,Profile desired)=>
        SettingsTransaction.UpdateAsync(path,baseline,desired,Read);

    // No Window, registry, SharedLook or installed-profile access. This exercises the
    // real transaction with a contending lock, and the WPF dispatcher that a Hub
    // settings edit would normally occupy.
    internal static void Run(string root)
    {
        if(Directory.Exists(root))throw new IOException("Fixture directory must be new.");
        Directory.CreateDirectory(root);
        var path=Path.Combine(root,"fixture-settings.json");
        File.WriteAllText(path,"""{"Icon":30,"Mac":true,"Future":42}""");
        var baseline=new Profile();
        using var holderReady=new ManualResetEventSlim();
        using var releaseHolder=new ManualResetEventSlim();
        var holder=Task.Factory.StartNew(()=>{
            using var held=new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            holderReady.Set();
            if(!releaseHolder.Wait(TimeSpan.FromSeconds(6)))throw new TimeoutException("Test lock holder not released.");
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        if(!holderReady.Wait(TimeSpan.FromSeconds(3)))throw new TimeoutException("Test lock holder not ready.");
        var dispatcher=Dispatcher.CurrentDispatcher;
        var previous=SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var frame=new DispatcherFrame();
        bool started=false,completed=false,heartbeatWhilePending=false,returnedOnUi=false;
        long heartbeatMs=-1,completionMs=-1;
        Exception? error=null;
        Profile? confirmed=null;
        var clock=Stopwatch.StartNew();
        void FinishIfReady(){if(completed&&heartbeatMs>=0)frame.Continue=false;}
        dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(async ()=>{
            started=true;
            try{
                confirmed=await Save(path,baseline,baseline with{Icon=34});
                returnedOnUi=dispatcher.CheckAccess();
            }catch(Exception e){error=e;}
            finally{completed=true;completionMs=clock.ElapsedMilliseconds;FinishIfReady();}
        }));
        dispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(()=>{
            heartbeatMs=clock.ElapsedMilliseconds;
            heartbeatWhilePending=started&&!completed;
            releaseHolder.Set();
            FinishIfReady();
        }));
        try{Dispatcher.PushFrame(frame);}
        finally{
            releaseHolder.Set();
            holder.GetAwaiter().GetResult();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        Console.WriteLine($"heartbeat={heartbeatMs} ms; completion={completionMs} ms; pending_at_heartbeat={heartbeatWhilePending}; result={error?.GetType().Name??"saved"}");
        if(!heartbeatWhilePending||heartbeatMs>=1200)
            throw new InvalidOperationException("The dispatcher was blocked by the settings lock.");
        if(error!=null||confirmed is not {Icon:34,Mac:true}||!returnedOnUi)
            throw new InvalidOperationException("Save failed, lost unrelated edit or resumed outside the dispatcher.",error);
        var json=File.ReadAllText(path);
        if(JsonNode.Parse(json)!["Future"]!.GetValue<int>()!=42)
            throw new InvalidOperationException("Unknown field was lost.");
        try{
            Save(path,baseline,baseline with{Icon=32}).GetAwaiter().GetResult();
            throw new InvalidOperationException("Stale same-field edit was accepted.");
        }catch(IOException){}
        if(File.ReadAllText(path)!=json)throw new InvalidOperationException("Conflict changed saved profile.");
        Console.WriteLine("PASS dispatcher heartbeat, UI continuation, disjoint edit, unknown field, stale same-field conflict.");
    }
}
