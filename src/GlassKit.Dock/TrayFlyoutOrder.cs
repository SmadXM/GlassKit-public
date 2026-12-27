namespace GlassKit.Dock;

// The renderer uses HWND_TOPMOST on every position/rebuild, so a one-off SetWindowPos
// is not sufficient. Subclass ONLY our own edge and only for the lifetime of a verified
// overlapping popup. Freeze that edge's z order during ordinary renderer requests;
// geometry, movement/animation, activation flags and input continue through normally.
internal sealed class TrayFlyoutOrder(Func<nint,bool> valid):IDisposable{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] delegate nint Hook(nint h,uint m,nint w,nint l,nuint id,nuint data);
    [DllImport("comctl32",ExactSpelling=true)] static extern bool SetWindowSubclass(nint h,Hook callback,nuint id,nuint data);
    [DllImport("comctl32",ExactSpelling=true)] static extern bool RemoveWindowSubclass(nint h,Hook callback,nuint id);
    [DllImport("comctl32",ExactSpelling=true)] static extern nint DefSubclassProc(nint h,uint m,nint w,nint l);
    [DllImport("user32")] static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,uint flags);
    [DllImport("user32",ExactSpelling=true)] static extern int GetWindowLongW(nint h,int index);
    [DllImport("kernel32")] static extern int GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] struct Position{public nint Window,After;public int X,Y,Width,Height;public uint Flags;}
    const uint OrderOnly=0x213; // SWP_NOSIZE|NOMOVE|NOACTIVATE|NOOWNERZORDER
    const nuint SubclassId=0x474b04;
    nint edge,above;
    Hook? callback;
    bool placing,restoreTop;
    static bool Topmost(nint h)=>(GetWindowLongW(h,-20)&8)!=0;
    internal void Apply(nint own,nint requested){
        if(requested==0&&edge==0)return;
        if(own==0||GetWindowThreadProcessId(own,out int pid)!=GetCurrentThreadId()||pid!=Environment.ProcessId)return;
        if(requested!=0&&(!IsWindowVisible(requested)||!valid(requested)||requested==own))requested=0;
        if(edge!=0&&(own!=edge||requested==0))Detach();
        if(requested==0||above==requested&&edge==own)return;
        if(edge==0){
            callback??=OnPosition;
            if(!SetWindowSubclass(own,callback,SubclassId,0))return;
            edge=own;restoreTop=Topmost(own);
        }
        placing=true;
        try{
            // Make the two bands compatible before inserting behind the flyout: a
            // pre-existing WS_EX_TOPMOST strip otherwise stays above an ordinary window.
            if(!Topmost(requested)&&Topmost(own)&&!SetWindowPos(own,-2,0,0,0,0,OrderOnly))return;
            if(SetWindowPos(own,requested,0,0,0,0,OrderOnly))above=requested;
        }finally{placing=false;if(above!=requested)Detach();}
    }
    unsafe nint OnPosition(nint h,uint m,nint w,nint l,nuint id,nuint data){
        if(m==0x0046&&l!=0&&!placing&&above!=0&&IsWindowVisible(above)&&valid(above)){
            // Preserve the established order even over DPI and renderer rebuilds, but
            // never suppress the renderer's geometry/show transition.
            ((Position*)l)->Flags|=0x0004; // SWP_NOZORDER
        }else if(m==0x0082){
            RemoveWindowSubclass(h,callback!,id);edge=above=0;restoreTop=false;
        }
        return DefSubclassProc(h,m,w,l);
    }
    void Detach(){
        var h=edge;if(h==0)return;
        RemoveWindowSubclass(h,callback!,SubclassId);edge=above=0;
        // Only restore the topmost band if we actually demoted the strip. A
        // normally-topmost strip doesn't need to jump ahead of other unrelated apps.
        if(restoreTop&&!Topmost(h))SetWindowPos(h,-1,0,0,0,0,OrderOnly);
        restoreTop=false;
    }
    public void Dispose()=>Detach();
}
