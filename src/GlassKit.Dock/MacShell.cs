namespace GlassKit.Dock;

sealed partial class Dock
{
    MacMenuBar? macBar;
    long macRetry;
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
            Focus=slots.Length>0?1:0;Redraw(3);Redraw(12,GetForegroundWindow());
        }else macBar?.Focus(id==88);
    }
    bool MacActive=>macBar?.Active==true;
    bool UpdateMacBar(){
        bool was=MacActive;
        if(!local.Bar.MacMode||full){StopMacBar();return was;}
        if(!was&&Environment.TickCount64<macRetry)return false;
        try{
            macBar??=new MacMenuBar(MacAction,()=>{if(!disposed){foreground=-1;Refresh();}});
            if(!macBar.Place(monitor,Config)){
                StopMacBar();macRetry=Environment.TickCount64+5000;
            }
        }catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException){
            StopMacBar();macRetry=Environment.TickCount64+5000;
        }
        SetMacHotkeys(MacActive&&local.Bar.MacKeyboardShortcuts);
        if(was!=MacActive){ResetFloating();foreground=-1;}
        return was!=MacActive;
    }
    void StopMacBar(){
        SetMacHotkeys(false);
        if(macBar==null)return;
        macBar.Dispose();macBar=null;
        CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();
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
        DismissCard();dwell.Stop();CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();Overflow.Close();
        switch(id){
            case 10:ToggleLauncher();break;
            case 11:ShellKeys.Start();break;
            case 12:ShellKeys.Windows('D');break;
            case 13:DropLink.Show();break;
            case 14:ShellKeys.Settings("regionlanguage");break;
            case 15:case 16:case 19:ShellAction(id);break;
        }
    }
}
