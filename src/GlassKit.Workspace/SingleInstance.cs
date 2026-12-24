using System.Diagnostics;
using System.Security.Principal;

namespace GlassKit.Workspace;
// Lifetime is exactly the visible app. Reopening raises a user/session-scoped event;
// no timer, keyboard hook, resident service or restoration is started.
internal sealed class SingleInstance : IDisposable
{
    readonly EventWaitHandle show;readonly Mutex mutex;internal bool First{get;}
    internal SingleInstance(string? fixtureSuffix=null)
    {
        using var id=WindowsIdentity.GetCurrent();using var proc=Process.GetCurrentProcess();
        string key=$@"Local\GlassKit.Workspace.{id.User?.Value}.{proc.SessionId}"+(fixtureSuffix==null?"":"."+fixtureSuffix);
        show=new EventWaitHandle(false,EventResetMode.AutoReset,key+".Show");
        mutex=new Mutex(true,key,out bool first);First=first;
        if(!first)show.Set();
    }
    internal RegisteredWaitHandle Listen(Action notify)=>ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>notify(),null,-1,false);
    internal bool TakePendingForReview()=>show.WaitOne(250);
    public void Dispose(){if(First)mutex.ReleaseMutex();mutex.Dispose();show.Dispose();}
}