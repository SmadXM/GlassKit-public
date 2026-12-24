using System.Runtime.InteropServices;

namespace GlassKit.ControlCenter;

// One sampler/one worker. Each counter enumeration is consumed synchronously
// before the next starts. The retained native block lives only while sampling.
sealed class PdhBuffer:IDisposable{
    internal const int RetainedLimit=256*1024,MaxLength=8*1024*1024;
    nint block;
    bool disposed;
    internal int Capacity{get;private set;}
    internal int AllocationCalls{get;private set;}
    internal nint Get(int size,out bool temporary){
        ObjectDisposedException.ThrowIf(disposed,this);
        temporary=false;
        if(size<=0||size>MaxLength)return 0;
        if(size>RetainedLimit){temporary=true;var extra=Marshal.AllocHGlobal(size);AllocationCalls++;return extra;}
        if(size>Capacity){
            // Avoid repeated reallocations on small fluctuating provider size changes.
            int next=Math.Min(RetainedLimit,Math.Max(size,Math.Max(4096,Capacity*2)));
            block=block==0?Marshal.AllocHGlobal(next):Marshal.ReAllocHGlobal(block,next);
            Capacity=next;AllocationCalls++;
        }
        return block;
    }
    internal void Release(nint address,bool temporary){if(temporary&&address!=0)Marshal.FreeHGlobal(address);}
    public void Dispose(){if(disposed)return;disposed=true;if(block!=0)Marshal.FreeHGlobal(block);block=0;Capacity=0;}
}
