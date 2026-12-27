using System.Windows.Interop;

namespace GlassKit.Dock;

// Called only after DockInteractionFixture has bound and verified its never-switched desktop.
static class TrayStripContinuityFixture{
    [DllImport("user32")]static extern bool SetWindowPos(nint h,nint order,int x,int y,int w,int height,uint flags);
    [DllImport("user32")]static extern nint GetDesktopWindow();
    [DllImport("user32")]static extern nint ChildWindowFromPointEx(nint desktop,Point p,uint flags);
    [DllImport("user32")]static extern nint GetActiveWindow();
    [DllImport("user32")]static extern nint GetFocus();
    internal static void Run(Action<string,bool> check){
        static HwndSource Window(string label,int x,int y,int w,int h)=>new(new HwndSourceParameters(label){
            PositionX=x,PositionY=y,Width=w,Height=h,WindowStyle=unchecked((int)0x90000000),ExtendedWindowStyle=0x08000088});
        using var strip=Window("Private right strip",90,55,250,58);
        using var fly=Window("Private flyout",240,22,145,115);
        using var swap=Window("Private flyout replacement",270,30,125,109);
        const uint orderOnly=0x213; // no activate, move, size or owner reordering
        const uint hide=0x297;
        bool Top(nint h)=>SetWindowPos(h,-1,0,0,0,0,orderOnly);
        bool At(int x,int y,nint wanted)=>ChildWindowFromPointEx(GetDesktopWindow(),new(x,y),1)==wanted;
        bool Fixed(nint h,Rect before)=>GetWindowRect(h,out var r)&&r==before&&IsWindowVisible(h);
        if(!SetWindowPos(swap.Handle,0,0,0,0,0,hide)||!Top(fly.Handle)||!Top(strip.Handle)||
           !GetWindowRect(strip.Handle,out var rest)||!GetWindowRect(fly.Handle,out var opened)){check("private tray geometry setup",false);return;}
        var active=GetActiveWindow();var focus=GetFocus();
        using var order=new TrayFlyoutOrder(h=>h==fly.Handle||h==swap.Handle);
        check("before handoff the test strip owns the overlapping hit",At(280,77,strip.Handle));
        order.Apply(strip.Handle,fly.Handle);
        check("overlap leaves both native HWNDs visible at their original bounds",Fixed(strip.Handle,rest)&&Fixed(fly.Handle,opened));
        check("uncovered strip stays clickable and overlapping clicks go to flyout",At(120,77,strip.Handle)&&At(280,77,fly.Handle));
        // Recreate the real renderer's HWND_TOPMOST position request (e.g. geometry/DPI refresh).
        check("renderer reassertion does not steal flyout hits",Top(strip.Handle)&&At(280,77,fly.Handle));
        check("yield does not steal focus or activation",GetActiveWindow()==active&&GetFocus()==focus);
        order.Apply(strip.Handle,fly.Handle);
        check("a duplicate event neither hides the strip nor changes its anchor",Fixed(strip.Handle,rest)&&At(120,77,strip.Handle)&&At(280,77,fly.Handle));
        SetWindowPos(fly.Handle,0,0,0,0,0,hide);
        SetWindowPos(swap.Handle,-1,0,0,0,0,orderOnly|0x40);
        order.Apply(strip.Handle,swap.Handle);
        check("replacement flyout stays above the same visible right strip",Top(strip.Handle)&&At(300,78,swap.Handle)&&At(120,77,strip.Handle)&&Fixed(strip.Handle,rest));
        SetWindowPos(swap.Handle,0,0,0,0,0,hide);order.Apply(strip.Handle,0);order.Apply(strip.Handle,0);
        check("after closing the flyout both areas are immediately interactive",Fixed(strip.Handle,rest)&&At(280,77,strip.Handle)&&At(120,77,strip.Handle));
        SetWindowPos(fly.Handle,-2,0,0,0,0,orderOnly|0x40);order.Apply(strip.Handle,fly.Handle);
        check("also yields correctly when flyout is not in the topmost band",Top(strip.Handle)&&At(280,77,fly.Handle)&&At(120,77,strip.Handle));
        order.Apply(strip.Handle,0);
        check("second close restores the strip without moving the open foreign fixture",Fixed(fly.Handle,opened)&&Fixed(strip.Handle,rest)&&At(280,77,strip.Handle));
    }
}
