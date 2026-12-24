using GlassKit.Dock.Search;
using System.Windows;
using System.Windows.Interop;

namespace GlassKit.Dock;

sealed partial class Dock
{
    readonly EventWaitHandle searchChanged=new(false,EventResetMode.AutoReset,LauncherOptions.Change);
    readonly EventWaitHandle searchOpen=new(false,EventResetMode.AutoReset,LauncherOptions.Toggle);
    readonly EventWaitHandle conflict=new(false,EventResetMode.ManualReset,LauncherOptions.Conflict);
    readonly EventWaitHandle centerPinConflict=new(false,EventResetMode.ManualReset,@"Local\GlassKit.Dock.CenterPin.Conflict");
    const int CenterPinId=85;
    int centerPinChoice;
    bool centerPinFailed;
    RegisteredWaitHandle? changedWait,openWait;
    HwndSource? hotkeys;
    LauncherOptions searchConfig=new();
    [DllImport("user32")] static extern bool RegisterHotKey(nint hwnd,int id,uint modifiers,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint hwnd,int id);
    void RegisterLauncher(){
        hotkeys=new HwndSource(new HwndSourceParameters("GlassKit.Dock.Hotkeys"){ParentWindow=-3,WindowStyle=0});
        hotkeys.AddHook(HotkeyMessage);
        changedWait=ThreadPool.RegisterWaitForSingleObject(searchChanged,(_,_)=>Ui.BeginInvoke(ConfigureLauncher),null,-1,false);
        openWait=ThreadPool.RegisterWaitForSingleObject(searchOpen,(_,_)=>Ui.BeginInvoke(ToggleLauncher),null,-1,false);
        ConfigureLauncher();
    }
    void ConfigureLauncher(){
        if(disposed||hotkeys==null)return;
        SetCenterPinHotkey(0); // Keep the existing launcher shortcut when the choices collide.
        UnregisterHotKey(hotkeys.Handle,84);conflict.Reset();
        searchConfig=LauncherOptions.Load(SharedLook.Root);
        settings.HideLauncher();
        if(searchConfig.Enabled&&searchConfig.Modifiers!=0&&
            !RegisterHotKey(hotkeys.Handle,84,0x4000u|(uint)searchConfig.Modifiers,(uint)searchConfig.Key))conflict.Set();
        ConfigureCenterPinHotkey();
    }
    bool SetCenterPinHotkey(int choice){
        if(hotkeys==null||disposed)return choice==0;
        if(choice==centerPinChoice)return !centerPinFailed;
        if(centerPinChoice!=0)UnregisterHotKey(hotkeys.Handle,CenterPinId);
        centerPinChoice=choice;
        centerPinFailed=false;
        centerPinConflict.Reset();
        var binding=CenterPinBinding(choice);
        if(choice==0)return true;
        centerPinFailed=binding.Key==0||!RegisterHotKey(hotkeys.Handle,CenterPinId,0x4000u|binding.Modifiers,binding.Key);
        if(centerPinFailed)centerPinConflict.Set();
        return !centerPinFailed;
    }
    void ConfigureCenterPinHotkey(){
        if(!Floating||local.Bar.KeepCenterVisible||local.Bar.CenterPinHotkey==0)centerPinned=false;
        int choice=Floating&&!full&&!local.Bar.KeepCenterVisible?local.Bar.CenterPinHotkey:0;
        if(!SetCenterPinHotkey(choice)&&centerPinned){
            centerPinned=false;
            ScheduleFloatingHide();
        }
    }
    nint HotkeyMessage(nint hwnd,int message,nint w,nint l,ref bool handled){
        if(message==0x312&&w==84){handled=true;ToggleLauncher();}
        if(message==0x312&&w is >=86 and <=88){
            handled=true;
            int id=(int)w;uint chord=(uint)l;
            if((chord&15u)==2u&&(chord>>16)==MacKey(id)&&macRegistered.Contains(id))FocusMacPart(id);
        }
        if(message==0x312&&w==CenterPinId){
            handled=true;
            var binding=CenterPinBinding(centerPinChoice);
            uint chord=(uint)l;
            if((chord&15u)==binding.Modifiers&&(chord>>16)==binding.Key)ToggleCenterPin();
        }
        return 0;
    }
    void ReleaseLauncher(){
        changedWait?.Unregister(null);openWait?.Unregister(null);
        searchChanged.Dispose();searchOpen.Dispose();conflict.Dispose();
        SetMacHotkeys(false);macMenuConflict.Dispose();
        centerPinConflict.Dispose();
        if(hotkeys!=null){
            UnregisterHotKey(hotkeys.Handle,CenterPinId);
            UnregisterHotKey(hotkeys.Handle,84);
            hotkeys.Dispose();
        }
    }
    void ToggleLauncher(){
        if(disposed)return;
        if(!searchConfig.Enabled){ShellKeys.Windows('S');return;}
        DismissCard();dwell.Stop();CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();Overflow.Close();
        settings.ToggleLauncher(GetForegroundWindow(),key=>Ui.BeginInvoke(()=>{
            if(disposed)return;
            switch(key){
                case "hub":ShellAction(15);break;
                case "dock":Preferences();break;
                case "mixer":OpenAudio(pin.X);break;
                default:Settings.GlassAction(key);break;
            }
        }));
    }
}

sealed partial class Settings
{
    LauncherWindow? search;
    internal volatile bool SearchVisible;
    internal void ToggleLauncher(nint previous,Action<string> invoke){
        EnsureApplication();
        app!.Dispatcher.BeginInvoke(()=>{
            if(search==null){
                search=new LauncherWindow(invoke);
                search.IsVisibleChanged+=(_,_)=>SearchVisible=search.IsVisible;
            }
            search.Toggle(previous);
        });
    }
    internal void HideLauncher(){
        if(SearchVisible)app?.Dispatcher.BeginInvoke(()=>search?.Dismiss(false,true));
    }
    internal static void GlassAction(string id){
        switch(id){
            case "center":CenterLink.Open();break;
            case "widgets":CenterLink.OpenWidgets();break;
            case "notifications":CenterLink.OpenNotices();break;
            case "mixer":
                var h=CenterLink.FindWindowW("GlassKit.Audio.Tray.1","Glass Audio · Tray");
                if(h!=0)PostMessageW(h,0x8005,0,0);else CenterLink.Launch("Audio","--mixer");
                break;
            case "hub":CenterLink.Launch("Hub");break;
            case "dock":CenterLink.Launch("Hub","--dock");break;
        }
    }
    public static int Standalone(){
        if(CenterLink.Signal(LauncherOptions.Toggle))return 0;
        using var toggle=new EventWaitHandle(false,EventResetMode.AutoReset,LauncherOptions.Toggle,out bool owner);
        if(!owner){toggle.Set();return 0;}
        var current=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        current.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new LauncherWindow(GlassAction,true);
        var wait=ThreadPool.RegisterWaitForSingleObject(toggle,(_,_)=>current.Dispatcher.BeginInvoke(()=>window.Dismiss(true)),null,-1,false);
        current.Startup+=(_,_)=>window.Toggle(GetForegroundWindow());
        try{return current.Run();}finally{wait.Unregister(null);}
    }
}
