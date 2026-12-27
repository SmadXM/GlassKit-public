using System.IO;
using System.Windows.Controls;
using System.Windows.Threading;

namespace GlassKit.Dock;

// Runs a private STA dispatcher and genuine WPF DependencyObject, without a
// Window/HwndSource, live status providers, profiles, native taskbar or IPC.
internal static class MacStatusDispatchFixture
{
    static TaskCompletionSource<MacStatusSnapshot> Source()=>new(TaskCreationOptions.RunContinuationsAsynchronously);
    static MacStatusSnapshot Status(int percent)=>new(MacNetwork.Online,MacBluetooth.On,percent);
    static void Check(bool condition,string label,List<string> result){
        if(!condition)throw new InvalidOperationException(label);
        result.Add("PASS "+label);
    }
    static void Pump(Task task){
        var frame=new DispatcherFrame();
        var dispatcher=Dispatcher.CurrentDispatcher;
        var deadline=new DispatcherTimer(DispatcherPriority.Send){Interval=TimeSpan.FromSeconds(4)};
        bool timedOut=false;
        deadline.Tick+=(_,_)=>{timedOut=true;frame.Continue=false;};
        _=task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);
        deadline.Start();try{Dispatcher.PushFrame(frame);}finally{deadline.Stop();}
        if(timedOut&&!task.IsCompleted)throw new TimeoutException("Private dispatcher did not complete.");
        task.GetAwaiter().GetResult();
    }
    internal static int Run(string root){
        if(Directory.Exists(root))return 2;
        Directory.CreateDirectory(root);
        var lines=new List<string>();
        var output=Path.Combine(root,"MacStatusDispatch.txt");
        var ui=Dispatcher.CurrentDispatcher;
        var prior=SynchronizationContext.Current;
        try{
            // Same first-call condition as Dock.Start before its native loop: no WPF context.
            SynchronizationContext.SetSynchronizationContext(null);
            var button=new Button{Tag=0};
            bool active=true;
            int reads=0,publishes=0;
            var queue=new Queue<TaskCompletionSource<MacStatusSnapshot>>();
            Task<MacStatusSnapshot> Read(){reads++;return queue.Dequeue().Task;}
            void Publish(MacStatusSnapshot status){
                if(!ui.CheckAccess())throw new InvalidOperationException("WPF publication is off the owning dispatcher.");
                button.Tag=status.Battery;publishes++;
            }
            using var sampler=new MacStatusSampler(ui,()=>active,Read,Publish);
            var first=Source();queue.Enqueue(first);
            Task t=sampler.SampleAsync();
            Check(sampler.SampleAsync().IsCompleted&&reads==1,"overlapping status poll is coalesced",lines);
            Task.Run(()=>first.SetResult(Status(71))).GetAwaiter().GetResult();
            Pump(t);
            Check((int)button.Tag==71&&publishes==1,"initial no-context async provider publishes on actual WPF owner",lines);

            var obsolete=Source();queue.Enqueue(obsolete);var oldTask=sampler.SampleAsync();
            sampler.Invalidate();
            var fresh=Source();queue.Enqueue(fresh);var freshTask=sampler.SampleAsync();
            Task.Run(()=>fresh.SetResult(Status(48))).GetAwaiter().GetResult();Pump(freshTask);
            Task.Run(()=>obsolete.SetResult(Status(92))).GetAwaiter().GetResult();Pump(oldTask);
            Check((int)button.Tag==48&&publishes==2,"stale prior registration cannot overwrite new status",lines);

            active=false;int count=reads;
            Check(sampler.SampleAsync().IsCompleted&&reads==count,"inactive/Windows mode never samples or publishes",lines);
            active=true;
            var hiding=Source();queue.Enqueue(hiding);var hiddenTask=sampler.SampleAsync();active=false;
            Task.Run(()=>hiding.SetResult(Status(85))).GetAwaiter().GetResult();Pump(hiddenTask);
            Check((int)button.Tag==48&&publishes==2,"sample finished while inactive is ignored",lines);

            active=true;
            var fault=Source();queue.Enqueue(fault);var faultTask=sampler.SampleAsync();
            Task.Run(()=>fault.SetException(new IOException("fixture provider unavailable"))).GetAwaiter().GetResult();Pump(faultTask);
            Check(button.Tag==null&&publishes==3,"provider failure returns unknown status without crashing",lines);

            var closing=Source();queue.Enqueue(closing);var closingTask=sampler.SampleAsync();
            sampler.Dispose();count=reads;
            Task.Run(()=>closing.SetResult(Status(100))).GetAwaiter().GetResult();Pump(closingTask);
            Check(button.Tag==null&&publishes==3&&sampler.SampleAsync().IsCompleted&&reads==count,"disposed sampler drops pending result and rejects new samples",lines);
            File.WriteAllLines(output,lines);
            return 0;
        }catch(Exception e){
            lines.Add("FAIL "+e.GetType().Name+": "+e.Message);
            File.WriteAllLines(output,lines);
            return 1;
        }finally{SynchronizationContext.SetSynchronizationContext(prior);}
    }
}
