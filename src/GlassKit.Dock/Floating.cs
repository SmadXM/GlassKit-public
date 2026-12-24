using System.Windows.Interop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassKit.Dock;

sealed partial class Dock
{
    [StructLayout(LayoutKind.Sequential)]
    struct MouseTracking {
        public int Size,Flags;
        public nint Window;
        public int HoverTime;
    }
    [DllImport("user32")] static extern bool TrackMouseEvent(ref MouseTracking tracking);
    [DllImport("user32")] static extern bool SetLayeredWindowAttributes(nint window,uint color,byte alpha,uint flags);
    [DllImport("user32")] static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,int flags);
    [DllImport("user32")] static extern nint GetCapture();

    readonly HwndSource?[] floatingSensors=new HwndSource?[3];
    readonly HwndSource?[] floatingMarkers=new HwndSource?[3];
    readonly Rect[] floatingMarkerBounds=new Rect[3];
    readonly uint[] floatingMarkerColors=new uint[3];
    readonly bool[] floatingMarkerShown=new bool[3];
    readonly Rect[] floatingBounds=new Rect[3];
    readonly bool[] floatingShown=new bool[3];
    readonly DispatcherTimer floatingLeave=new(){Interval=TimeSpan.FromMilliseconds(520)};
    long floatingPopupUntil;
    bool centerPinned;
    bool Floating=>!local.Bar.ReserveSpace&&local.Bar.AutoHideFloating;
    bool CenterKept=>CenterKeptVisible(local.Bar,centerPinned);
    internal static bool CenterKeptVisible(BarPlan plan,bool temporary)=>plan.KeepCenterVisible||temporary;
    internal static bool CenterVisible(BarPlan plan,bool fullscreen,bool hiding,bool temporarilyPinned,bool revealed)=>
        !fullscreen&&!hiding&&(!plan.AutoHideFloating||plan.ReserveSpace||CenterKeptVisible(plan,temporarilyPinned)||revealed);

    internal static (uint Modifiers,uint Key) CenterPinBinding(int choice)=>choice switch{
        1=>(3u,0x20u), // Ctrl+Alt+Space
        2=>(3u,0x44u), // Ctrl+Alt+D
        3=>(6u,0x20u), // Ctrl+Shift+Space
        _=>default
    };
    internal static bool CenterCanPin(bool floating,bool full,bool hiding,bool active)=>
        floating&&!full&&!hiding&&active;
    internal static bool FloatingNeedsLeave(bool pin,bool center,bool weather,bool system)=>
        center&&!pin||weather||system;

    void ToggleCenterPin(){
        if(disposed||guard==null||monitor==null||
            !CenterCanPin(Floating,full||Fullscreen(monitor),hiding,!local.Bar.KeepCenterVisible&&centerPinChoice>0&&!centerPinFailed))return;
        centerPinned=!centerPinned;
        if(centerPinned)RevealFloating(0);
        else ScheduleFloatingHide();
    }

    void ResetFloating(){
        floatingLeave.Stop();floatingPopupUntil=0;
        for(int i=0;i<floatingSensors.Length;i++){
            floatingSensors[i]?.Dispose();
            floatingSensors[i]=null;
            DropFloatingMarker(i);
            floatingShown[i]=false;
            floatingBounds[i]=default;
        }
    }

    void UpdateFloatingSensors(Point target){
        if(!Floating){centerPinned=false;ResetFloating();return;}
        Place(0,Width,target.X);
        Place(1,widgetWidth,Center(widgetWidth,true));
        Place(2,trayWidth,Center(trayWidth,false));
        void Place(int index,int width,int center){
            if(width<=0||index==2&&trayOverflowSensorBlocked){
                floatingSensors[index]?.Dispose();
                floatingSensors[index]=null;
                DropFloatingMarker(index);
                // Preserve intended visibility while verified native bounds block our tray/sensor.
                if(width<=0)floatingShown[index]=false;
                floatingBounds[index]=default;
                return;
            }
            int half=(int)Math.Round(width*monitor.Scale/2);
            var area=monitor.Full;
            var bounds=new Rect(Math.Max(area.L,center-half),
                target.Y-(int)Math.Ceiling(Height*monitor.Scale),Math.Min(area.R,center+half),area.B);
            if(floatingSensors[index]!=null&&floatingBounds[index]==bounds){
                SyncFloatingMarker(index);
                return;
            }
            floatingBounds[index]=bounds;
            var sensor=floatingSensors[index];
            if(sensor==null){
                // One physical pixel, only across the width of this panel.
                sensor=new HwndSource(new HwndSourceParameters("GlassKit.Dock.EdgeWake"){
                    WindowStyle=unchecked((int)0x80000000),
                    ExtendedWindowStyle=0x08080088,Width=1,Height=1
                });
                sensor.AddHook((nint window,int message,nint a,nint b,ref bool handled)=>{
                    if(message==0x200&&!disposed&&Floating&&!Fullscreen(monitor)){
                        var track=new MouseTracking{Size=Marshal.SizeOf<MouseTracking>(),Flags=2,Window=window};
                        TrackMouseEvent(ref track);
                        RevealFloating(index);
                    }else if(message==0x2a3)ScheduleFloatingHide();
                    return 0;
                });
                SetLayeredWindowAttributes(sensor.Handle,0,1,2);
                floatingSensors[index]=sensor;
            }
            SetWindowPos(sensor.Handle,-1,bounds.L,bounds.B-1,bounds.Width,1,0x50);
            SyncFloatingMarker(index);
        }
    }

    void DropFloatingMarker(int index){
        floatingMarkers[index]?.Dispose();
        floatingMarkers[index]=null;
        floatingMarkerBounds[index]=default;
        floatingMarkerShown[index]=false;
        floatingMarkerColors[index]=0;
    }
    internal static Rect? FloatingMarkerTarget(BarPlan plan,Rect bounds,double scale,bool available,bool visible,bool fullscreen,bool hiding){
        if(!plan.AutoHideFloating||plan.ReserveSpace||!plan.ShowFloatingHandles||
            !available||visible||fullscreen||hiding||bounds.Width<=0)return null;
        int w=Math.Min(bounds.Width,Math.Max(1,(int)Math.Round(42*scale)));
        int h=Math.Max(1,(int)Math.Round(3*scale));
        int left=bounds.L+(bounds.Width-w)/2;
        int top=bounds.B-h-Math.Max(2,(int)Math.Round(4*scale));
        return new Rect(left,top,left+w,top+h);
    }

    void SyncFloatingMarker(int index){
        bool available=!disposed&&floatingSensors[index]!=null&&guard!=null;
        if(!Floating||!local.Bar.ShowFloatingHandles||!available){
            DropFloatingMarker(index);return;
        }
        var marker=floatingMarkers[index];
        if(FloatingMarkerTarget(local.Bar,floatingBounds[index],monitor.Scale,available,
            floatingShown[index],full,hiding) is not {} target){
            if(marker!=null&&floatingMarkerShown[index]){
                SetWindowPos(marker.Handle,0,0,0,0,0,0x97); // Hide, no focus, move, resize, or z-order change.
                floatingMarkerShown[index]=false;
            }
            return;
        }

        // Separate decorative HWND. The original sensor remains exactly one physical pixel
        // high; the three-DIP cue cannot intercept clicks or focus the Dock.
        int left=target.L,top=target.T,w=target.Width,h=target.Height;
        uint color=SystemParameters.HighContrast?Ink:Light?0x46566au:0xd9e8f4u;
        if(marker==null){
            var box=new Border{CornerRadius=new CornerRadius(1.5),IsHitTestVisible=false,Focusable=false};
            marker=new HwndSource(new HwndSourceParameters("GlassKit.Dock.EdgeMark"){
                WindowStyle=unchecked((int)0x80000000),
                // NOACTIVATE | TOOLWINDOW | TOPMOST | TRANSPARENT (per-pixel opacity adds LAYERED).
                ExtendedWindowStyle=0x080000a8,UsesPerPixelOpacity=true,Width=w,Height=h,
                PositionX=left,PositionY=top
            });
            marker.CompositionTarget!.BackgroundColor=Colors.Transparent;
            marker.RootVisual=box;
            floatingMarkers[index]=marker;
            floatingMarkerColors[index]=uint.MaxValue;
        }
        if(floatingMarkerColors[index]!=color){
            var brush=new SolidColorBrush(Color.FromArgb(240,(byte)(color>>16),(byte)(color>>8),(byte)color));
            brush.Freeze();
            ((Border)marker.RootVisual!).Background=brush;
            floatingMarkerColors[index]=color;
        }
        if(!floatingMarkerShown[index]||floatingMarkerBounds[index]!=target){
            floatingMarkerShown[index]=SetWindowPos(marker.Handle,-1,left,top,w,h,0x50);
            floatingMarkerBounds[index]=target;
        }
    }

    void RevealFloating(int index){
        if(floatingShown[index]||hiding||index==2&&trayOverflowSensorBlocked)return;
        floatingShown[index]=true;
        SyncFloatingMarker(index);
        switch(index){
            case 0:Show(pin.X,pin.Y,true);break;
            case 1:widgets?.Reveal();break;
            case 2:tray?.Reveal();break;
        }
        ScheduleFloatingHide();
    }

    void ScheduleFloatingHide(){
        if(!disposed&&Floating&&!hiding&&!floatingLeave.IsEnabled&&
            FloatingNeedsLeave(CenterKept,floatingShown[0],floatingShown[1],floatingShown[2])){
            floatingLeave.Interval=TimeSpan.FromMilliseconds(520);
            floatingLeave.Start();
        }
    }

    void CheckFloating(){
        floatingLeave.Stop();
        if(disposed||hiding||!Floating)return;
        if(Fullscreen(monitor)){full=true;Hide();return;}
        long remaining=floatingPopupUntil-Environment.TickCount64;
        if(remaining>0){
            floatingLeave.Interval=TimeSpan.FromMilliseconds(remaining);
            floatingLeave.Start();
            return;
        }
        floatingLeave.Interval=TimeSpan.FromMilliseconds(520);
        if(!GetCursorPos(out var cursor)||GetAsyncKeyState(1)<0)return;
        if(!CenterKept&&floatingShown[0]&&Pressed<0&&GetCapture()!=Handle&&
            !floatingBounds[0].Contains(cursor)&&
            (open==null||open==":language:"||open==":tray-more:")&&!settings.SearchVisible&&
            !KeepCardForKeyboard(GetForegroundWindow(),Handle,card?.InputHandle??0,Focus>=0)&&!ShellSurface(GetForegroundWindow())){
            floatingShown[0]=false;
            dwell.Stop();Hot(-1);ResetWave();Redraw(10);SyncFloatingMarker(0);
        }
        bool center=IsWindowVisible(CenterLink.FindWindowW(null,"Glass Control Center"));
        if(floatingShown[1]&&!floatingBounds[1].Contains(cursor)&&!center){
            floatingShown[1]=false;widgets?.Park();SyncFloatingMarker(1);
        }
        if(!trayOverflowSuspended&&floatingShown[2]&&!floatingBounds[2].Contains(cursor)&&open is not (":language:" or ":tray-more:")&&!center&&
            !Overflow.Visible&&!IsWindowVisible(CenterLink.FindWindowW("GlassKit023","Glass Audio"))){
            floatingShown[2]=false;tray?.Park();SyncFloatingMarker(2);
        }
    }
}
