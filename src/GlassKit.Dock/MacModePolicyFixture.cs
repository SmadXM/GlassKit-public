namespace GlassKit.Dock;

// Pure review entry point. Never constructs Dock or MacMenuBar, accesses a
// profile, enumerates windows, invokes native input or runs a real guard.
internal static class MacModePolicyFixture
{
    internal static int Run(string folder){
        string dest=Path.GetFullPath(folder);
        Directory.CreateDirectory(dest);
        var results=new List<string>();bool ok=true;
        void Check(string title,bool pass){results.Add((pass?"PASS ":"FAIL ")+title);ok&=pass;}
        var windows=ShellModeStatus.Resolve(false,false,false);
        var mac=ShellModeStatus.Resolve(true,false,true);
        var fallback=ShellModeStatus.Resolve(true,false,false);
        var full=ShellModeStatus.Resolve(true,true,false);
        Check("Windows uses Windows geometry and toggle",windows.Mode==ShellPresentation.Windows&&windows.AllowsTileInput(true)&&!windows.EffectiveMac);
        Check("actual top-bar placement selects Mac behavior and geometry",mac.Mode==ShellPresentation.Mac&&mac.EffectiveMac&&mac.AllowsTileInput(false));
        Check("placement failure preserves request and switches both layout and action to Windows",fallback.RequestedMac&&fallback.Mode==ShellPresentation.WindowsFallback&&!fallback.EffectiveMac&&fallback.AllowsTileInput(true));
        Check("successful retry recovers Mac without changing requested choice",ShellModeStatus.Resolve(fallback.RequestedMac,false,true)==mac);
        Check("stale geometry during placement loss or recovery refuses tile input",!fallback.AllowsTileInput(false)&&!mac.AllowsTileInput(true));
        Check("fullscreen suppresses input with requested Mac unchanged",full.Mode==ShellPresentation.FullscreenSuppressed&&full.RequestedMac&&!full.AllowsTileInput(false)&&!full.AllowsTileInput(true));
        Check("Windows fullscreen remains suppressed; no mode is invented",ShellModeStatus.Resolve(false,true,false).Mode==ShellPresentation.FullscreenSuppressed&&
            !ShellModeStatus.Resolve(false,true,false).RequestedMac);
        Check("disabled Mac request cannot activate a stale top host",ShellModeStatus.Resolve(false,false,true)==windows);

        // These are synthetic identities, not handles used on any OS.
        var a=new WindowInfo((nint)101,7,"front","fixture",11);
        var b=new WindowInfo((nint)102,7,"second","fixture",11);
        var active=b with{Presence=WindowPresence.Active};
        var hidden=a with{Presence=WindowPresence.Minimized};
        var lost=a with{Presence=WindowPresence.Unavailable};
        var minimizedB=b with{Presence=WindowPresence.Minimized};
        (GroupClickAction Action,WindowInfo? Target) Plan(ShellModeStatus mode,WindowInfo[] items,nint before=default,bool cycle=false,bool same=false,bool explicitOpen=false)
            =>Dock.PlanGroupClick(mode,items,before,cycle,same,explicitOpen);
        Check("Mac normal click focuses the active second HWND instead of a chooser",Plan(mac,[a,active])==(GroupClickAction.Activate,active));
        Check("Mac preserves the verified active-at-press window after Dock briefly owns focus",Plan(mac,[a,b],b.Handle)==(GroupClickAction.Activate,b));
        Check("Mac picks current front open HWND before a minimized one",Plan(mac,[hidden,b])==(GroupClickAction.Activate,b));
        Check("Mac all minimized restores the relevant first non-stale HWND",Plan(mac,[hidden,minimizedB])==(GroupClickAction.Activate,hidden));
        Check("Mac stale captured HWND never activates, another valid window selected",Plan(mac,[lost,b],lost.Handle)==(GroupClickAction.Activate,b));
        Check("Mac all stale yields no action",Plan(mac,[lost,b with{Presence=WindowPresence.Unavailable}]).Action==GroupClickAction.None);
        Check("Mac group already active with an explicit chooser focuses app rather than toggling chooser",Plan(mac,[a,active],active.Handle,same:true,explicitOpen:true)==(GroupClickAction.Activate,active));
        Check("explicit Ctrl cycle retained in Mac and Windows",Plan(mac,[b,a],a.Handle,cycle:true)==(GroupClickAction.Activate,b)&&
            Plan(windows,[b,a],a.Handle,cycle:true)==(GroupClickAction.Activate,b));
        Check("Windows group opens chooser for ordinary click",Plan(windows,[a,b]).Action==GroupClickAction.OpenChooser);
        Check("Windows group toggles existing explicitly selected chooser",Plan(windows,[a,b],same:true,explicitOpen:true).Action==GroupClickAction.DismissChooser);
        Check("Windows group first click on hover card remains explicit chooser",Plan(windows,[a,b],same:true).Action==GroupClickAction.OpenChooser);
        Check("requested Mac with unavailable top bar follows identical Windows group policy",Plan(fallback,[a,b]).Action==GroupClickAction.OpenChooser);
        Check("suppressed mode performs no group action",Plan(full,[a,b]).Action==GroupClickAction.None);
        results.Add("LIMIT: production state/decision helpers with synthetic identities, no real desktop/window/action/placement or input.");
        results.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(dest,"MacModePolicy.txt"),results);
        return ok?0:6;
    }
}
