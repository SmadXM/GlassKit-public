namespace GlassKit.Dock;

sealed partial class Dock
{
    MacMenuBar? macBar;
    long macRetry;
    const int MacRetryMs=5000;
    readonly DispatcherTimer macRetryTimer=new(){Interval=TimeSpan.FromMilliseconds(MacRetryMs)};
    void StopMacRetry(){macRetryTimer.Stop();macRetry=0;}
    void ScheduleMacRetry(){
        macRetry=Environment.TickCount64+MacRetryMs;macRetryTimer.Stop();
        macRetryTimer.Interval=TimeSpan.FromMilliseconds(MacRetryMs);macRetryTimer.Start();
    }
    void RetryMacBar(){
        macRetryTimer.Stop();
        if(disposed||!local.Bar.MacMode||full){StopMacRetry();return;}
        var remaining=macRetry-Environment.TickCount64;
        if(remaining>0){macRetryTimer.Interval=TimeSpan.FromMilliseconds(remaining);macRetryTimer.Start();return;}
        Refresh();
    }
    bool macKeysConfigured;
    readonly HashSet<int> macRegistered=[];
    readonly EventWaitHandle macMenuConflict=new(false,EventResetMode.ManualReset,@"Local\GlassKit.Dock.MacMenu.Conflict");
    internal static uint MacKey(int id)=>id switch{86=>0x71u,87=>0x72u,88=>0x77u,_=>0u};
    void SetMacHotkeys(bool enabled){
        if(hotkeys==null||macKeysConfigured==enabled)return;
        macKeysConfigured=enabled;
        foreach(int id in macRegistered)UnregisterHotKey(hotkeys.Handle,id);
        macRegistered.Clear();macMenuConflict.Reset();
        if(!enabled)return;
        for(int id=86;id<=88;id++){
            if(RegisterHotKey(hotkeys.Handle,id,0x4002,MacKey(id)))macRegistered.Add(id);else macMenuConflict.Set();
        }
    }
    void FocusMacPart(int id){
        if(!MacActive||full||hiding||Fullscreen(monitor))return;
        if(id==87){
            if(Floating)RevealFloating(0);
            Focus=slots.Length>0?1:-1;Redraw(3);Redraw(12,GetForegroundWindow());
        }else macBar?.Focus(id==88);
    }
    // Requested mode stays in BarPlan; observed presentation is read-only and
    // drives every visible action. A missing top host is a Windows fallback.
    ShellModeStatus EffectiveShellMode=>ShellModeStatus.Resolve(local.Bar.MacMode,full,macBar?.Active==true);
    bool MacActive=>EffectiveShellMode.EffectiveMac;
    bool UpdateMacBar(){
        bool was=macBar?.Active==true;
        if(!local.Bar.MacMode||full){StopMacBar();return was;}
        if(!was&&Environment.TickCount64<macRetry)return false;
        try{
            macBar??=new MacMenuBar(MacAction,()=>{if(!disposed){foreground=-1;Refresh();}});
            if(!macBar.Place(monitor,Config)){
                StopMacBar(closePanels:was||!Utilities);ScheduleMacRetry();
            }else StopMacRetry();
        }catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException){
            StopMacBar(closePanels:was||!Utilities);ScheduleMacRetry();
        }
        SetMacHotkeys(MacActive&&local.Bar.MacKeyboardShortcuts);
        if(was!=MacActive){
            Overflow.Close();ResetFloating();foreground=-1;
            if(MacActive){CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();}
        }
        return was!=MacActive;
    }
    void StopMacBar(bool closePanels=true){
        StopMacRetry();SetMacHotkeys(false);
        if(macBar==null)return;
        if(closePanels)Overflow.Close();macBar.Dispose();macBar=null;
        // A failed retry while already in the Windows fallback must not close
        // the user's native tray, lower Control Center or Audio every five seconds.
        if(closePanels){CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();}
    }
    void UpdateMacVisual(){
        if(!MacActive||disposed||full||hiding)return;
        nint h=GetForegroundWindow();
        if(macBar!.OwnsFocus(h))h=lastTarget;
        var target=MacMenuBar.Target(ordered,h);
        status=status with{Unseen=unseen,Sound=audio?.Master??direct,FocusActive=focusActive,
            Layout=target is {} w?KeyboardChoice.Code(Live.GetKeyboardLayout(w.Window.OwnerThread==0?GetWindowThreadProcessId(w.Window.Handle,out _):w.Window.OwnerThread)):Live.Language()};
        macBar.Update(status,target,widgetOptions.Enabled);
    }
    void MacAction(int id,int x){
        if(!MacActive||disposed||full||hiding||Fullscreen(monitor))return;
        if(id is 1 or 2 or 5 or 6 or 7 or 9){SystemAction(id,x);return;}
        if(id==21){DismissCard();dwell.Stop();Overflow.Close();CenterLink.OpenBluetooth();return;}
        DismissCard();dwell.Stop();CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();Overflow.Close();
        switch(id){
            case 10:ToggleLauncher();break;
            case 11:ShellKeys.Start();break;
            case 12:ShellKeys.Windows('D');break;
            case 13:DropLink.Show();break;
            case 14:ShellKeys.Settings("regionlanguage");break;
            case 20:ShellKeys.Settings("network-status");break;
            case 22:ShellKeys.Settings("powersleep");break;
            case 15:case 16:case 19:ShellAction(id);break;
        }
    }
}
