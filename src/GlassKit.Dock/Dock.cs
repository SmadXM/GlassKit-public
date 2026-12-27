namespace GlassKit.Dock;

internal enum GroupClickAction { None, Activate, OpenChooser, DismissChooser }
sealed partial class Dock : Surface
{
    readonly EventProc events;
    readonly List<nint> hooks=[];
    readonly DispatcherTimer rescan=new(), dwell=new(), leave=new();
    readonly AudioClient client;
    readonly Settings settings=new();
    AudioState? audio;
    Screen monitor=null!;
    Tile[] slots=[];
    int page, capacity, total, generation;
    readonly Dictionary<string,int> ranks=new(StringComparer.OrdinalIgnoreCase);
    bool hiding;
    long approachUntil,shellUntil;
    float lastY;
    DockLayout dockLayout=new(0,0,true);
    int layoutIcon=>dockLayout.Icon>0?dockLayout.Icon:Config.Icon;
    bool Utilities=>dockLayout.Utilities;
    int UtilityOffset=>Utilities?1:0;
    int pitch=>layoutIcon+15;
    int FirstTile=>Utilities?88:10;
    Tile[] ordered=[];
    int split;
    protected override int Height=>Config.Size;
    protected override int Width=>Math.Max(Utilities?78:64,FirstTile+18+pitch*slots.Length+(split>0?14:0)+(total>capacity?60:0));
    protected override int SurfaceKind=>1;
    protected override int RenderingOptions=>base.RenderingOptions|(Math.Min(GlassKit.Design.Tokens.DockRadius,Height/2-3)<<8);
    int StartX(int i)=>FirstTile+i*pitch+(split>0&&i>=split?14:0);
    Point pin;
    long launchTime;
    int hot=-1,launch=-1,drag=-1,insert=-1;
    float startX;
    bool full,disposed,context,cancelDrag;
    nint foreground,activeAtPress;
    WindowPressSnapshot windowPress;
    TaskForegroundStamp lastTaskFocus;
    TaskForegroundTrail focusTrail;
    TaskActivationEvidence nativeActivation;
    DockTilePress? mousePress,releasedMouse;
    readonly MiddleTaskGesture middleTask=new();
    sealed record PendingTaskClick(string Key,WindowInfo Window,TaskForegroundStamp Before,nint Interruption,long Deadline);
    PendingTaskClick? pendingTaskClick;
    readonly DispatcherTimer taskReturnTimer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    bool repeatAtPress,repeatActivation,cycleAtPress,cycleActivation;
    readonly Dictionary<string,long> launching=new(StringComparer.OrdinalIgnoreCase);
    string? open;
    bool explicitlyOpened,groupSelected;
    readonly WheelDetents<string> tileWheel=new();
    Card? card;
    Thread? worker;

    Options local=Options.Load();
    Options Effective(){
        var s=SharedLook.Load();
        var effective=s.Dock?local with{Theme=s.Theme,Effects=s.Effects,Motion=s.Motion?local.Motion:0}:local;
        return effective with{Material=s.Material};
    }
    public ModuleControl Listen()=>new("Dock",a=>Ui.BeginInvoke(a),r=>{
        HandleTaskbar(r);
        if(r.Command=="settings")Preferences();
        if(r.Command=="appearance")Reload();
        if(r.Command=="integration"&&r.Link is {} l){
            if(r.Baseline is {} baseline){
                try{l=SettingsTransaction.Merge(new LinkOptions(local.Audio,local.Wheel,local.Indicators),baseline with{Bar=null,Connected=false},l with{Bar=null,Connected=false});}
                catch(IOException){goto Reply;}
            }
            Apply(local with{Audio=l.Audio,Wheel=l.Wheel,Indicators=l.Indicators});
        }
        Reply:
        return (new LinkOptions(Config.Audio,Config.Wheel,Config.Indicators,audio!=null,Plan),Config.Theme,Config.Effects);
    },()=>PostQuitMessage(0),()=>EffectiveShellMode);
    public Dock(){
        Config=Effective();
        client=new AudioClient(s=>Ui.BeginInvoke(()=>{
            if(disposed)return;
            if((audio==null)!=(s==null))settings.Connection(s!=null);
            var previousAudio=audio;
            bool lost=audio?.Master!=null&&s?.Master==null;
            audio=s;MonitorSound();
            if(lost&&open==":master:")DismissCard();
            if(status.Sound!=audio?.Master)UpdateTray();
            if(AudioBadgeInvalidation.ShouldRedraw(Visible,hiding,Config.Indicators,Config.Audio,slots,previousAudio,s))Redraw();
            card?.Audio(s);
        }),report:settings.Delivery);
        events=OnEvent;
        rescan.Interval=TimeSpan.FromMilliseconds(110);
        rescan.Tick+=(_,_)=>{rescan.Stop();Refresh();};
        dwell.Tick+=(_,_)=>ConfirmHover();
        leave.Interval=TimeSpan.FromMilliseconds(80);
        leave.Tick+=(_,_)=>CheckLeave();
        floatingLeave.Tick+=(_,_)=>CheckFloating();
        taskReturnTimer.Tick+=(_,_)=>ResolvePendingTaskClick();
        macRetryTimer.Tick+=(_,_)=>RetryMacBar();
    }
    public void Start(){
        lastTarget=GetForegroundWindow();RememberTaskFocus(lastTarget);
        RegisterLauncher();
        BeginReplacement();
        foreach(var (a,b) in new (uint,uint)[]{(3,3),(0x10,0x11),(0x16,0x17),(0x8001,0x8003),(0x800b,0x800b)}){
            var hook=SetWinEventHook(a,b,0,events,0,0,2);
            if(hook!=0)hooks.Add(hook);
        }
        SystemEvents.DisplaySettingsChanged+=DisplayChanged;
        SystemEvents.UserPreferenceChanged+=PreferencesChanged;
        _=Task.Run(client.Run);
        SettingsChanged();StartStatus();Refresh();
    }
    void PreferencesChanged(object? sender,UserPreferenceChangedEventArgs args){
        if(args.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Color or UserPreferenceCategory.General or UserPreferenceCategory.Accessibility)Ui.BeginInvoke(()=>{
            foreground=-1;Refresh();
        });
    }
    void DisplayChanged(object? sender,EventArgs args)=>Ui.BeginInvoke(Refresh);
    nint observedOverflow;
    void OnEvent(nint hook,uint evt,nint h,int obj,int child,uint tid,uint ms){
        if(disposed||obj!=0||child!=0||h==0)return;
        if(evt==0x800b&&h!=GetForegroundWindow()&&h!=observedOverflow)return;
        if(evt==3){
            GetWindowThreadProcessId(h,out int pid);
            if(pid!=Environment.ProcessId)lastTarget=h;
            // Events are delivered asynchronously. Never let a queued older
            // foreground event replace the actual last task before a click.
            if(h==GetForegroundWindow()){
                RememberTaskFocus(h,TaskForegroundTrail.EventMoment(ms,Environment.TickCount64));
                if(pendingTaskClick is {} click&&h!=click.Interruption&&!OwnsTaskChrome(h)&&NormalizeAppWindow(h)!=click.Window.Handle)
                    CancelPendingTaskClick();
            }
            if(open!=null&&h!=Handle&&h!=card?.InputHandle)DismissCard();
        }
        if(evt==0x8002&&Overflow.IsPopup(h)){observedOverflow=h;Overflow.NoteShow();if(full||hiding)Overflow.Close();else UpdateTray();}
        else if(h==observedOverflow&&evt is 0x8001 or 0x8003){observedOverflow=0;Overflow.NoteHide();UpdateTray();}
        else if(h==observedOverflow&&evt==0x800b){UpdateTray();return;} // Only an already identified shell popup moved.
        if(evt==0x8002&&open!=null&&(h==CenterLink.FindWindowW("GlassKit023","Glass Audio")||h==CenterLink.FindWindowW(null,"Glass Control Center")))DismissCard();
        if(evt==3&&!hiding&&monitor!=null&&Fullscreen(monitor)){
            full=true;Hide();
        }
        if(evt is 3 or 0x8002 or 0x8003 or 0x8001)ScheduleFloatingHide();
        if(!rescan.IsEnabled)rescan.Start();
    }
    void Refresh(){
        if(disposed)return;
        var screens=Monitors();
        if(screens.Length==0)return;
        var previous=monitor;
        monitor=screens[0];
        if(previous!=monitor)middleTask.Cancel();
        full=Fullscreen(monitor);
        ConfigureCenterPinHotkey();
        if(open!=null&&ShellSurface(GetForegroundWindow()))DismissCard();
        if(full){Hide();return;}
        bool macChanged=UpdateMacBar();SyncCorners();
        if(macChanged)middleTask.Cancel();
        // If a top host disappears/reappears during a held pointer gesture,
        // discard its old hit geometry before the new policy can act on it.
        if(!EffectiveShellMode.AllowsTileInput(Utilities)){
            middleTask.Cancel();
            CancelPendingTaskClick();mousePress=releasedMouse=null;nativeActivation=default;
            drag=insert=-1;ClearInteraction();DismissCard();dwell.Stop();
        }
        if(Pressed>=0||drag>=0){rescan.Start();return;}
        var available=ArrangeEdges();
        var list=Enumerate(Config);
        foreach(var t in list)if(t.Windows.Length>0)launching.Remove(t.App.Key);

        int Rank(Tile tile){
            if(tile.Pinned)return -1;
            int saved=Array.FindIndex(Config.RunningOrder,k=>string.Equals(k,tile.App.Key,StringComparison.OrdinalIgnoreCase));
            return saved>=0?saved:Config.RunningOrder.Length+ranks.GetValueOrDefault(tile.App.Key,100000);
        }
        var stable=ordered=list.OrderBy(Rank).ToArray();
        ranks.Clear();
        for(int j=0;j<stable.Length;j++)ranks[stable[j].App.Key]=j;
        var oldTotal=total;
        total=stable.Length;
        var nextLayout=DockLayout.Plan(available,Config.Icon,total,MacActive);
        bool geometryChanged=nextLayout!=dockLayout;
        if(geometryChanged){page=0;ResetWave();}
        capacity=nextLayout.Capacity;
        page=Math.Clamp(page,0,Math.Max(0,(total-1)/capacity));
        var next=stable.Skip(page*capacity).Take(capacity).ToArray();
        bool changed=geometryChanged||!slots.Select(t=>(t.App.Key,t.Pinned)).SequenceEqual(next.Select(t=>(t.App.Key,t.Pinned)));
        var current=GetForegroundWindow();
        bool same=previous==monitor&&oldTotal==total&&!hiding&&!changed&&current==foreground&&(Visible||Floating)&&slots.Zip(next).All(p=>
            p.First.Pinned==p.Second.Pinned&&p.First.Windows.SequenceEqual(p.Second.Windows));
        foreground=current;
        if(changed||previous!=monitor){CancelPendingTaskClick();mousePress=releasedMouse=null;nativeActivation=default;DismissCard();hot=-1;ClearInteraction();dwell.Stop();}
        if(changed)middleTask.Cancel();
        if(changed&&!geometryChanged)CaptureLayout();
        dockLayout=nextLayout;
        slots=next;TrimIcons(slots);
        split=Array.FindIndex(slots,t=>!t.Pinned);
        var previousItems=Items;int previousFocus=Focus;
        var items=new List<Control>();
        if(Utilities)items.Add(new(0,Role.Button,"Пуск",UtilityHitbox(0,Height)));
        for(int i=0;i<slots.Length;i++)
            items.Add(new Control(i+1,Role.Button,slots[i].App.Name,new(StartX(i),4,pitch,Height-8)){AutomationKey=slots[i].App.Key});
        if(Utilities)items.Add(new(89,Role.Button,"Поиск",UtilityHitbox(89,Height)));
        if(total>capacity){
            items.Add(new(90,Role.Button,"Назад",new(Width-68,8,30,Height-16),page>0));
            items.Add(new(91,Role.Button,"Далее",new(Width-38,8,30,Height-16),(page+1)*capacity<total));
        }
        Items=items.ToArray();
        Focus=FocusAfterRefresh(previousItems,Items,previousFocus);
        NotifyControlsChanged(previousItems,previousFocus);
        LayoutWave(changed);
        var area=monitor.Area;
        int bottom=monitor.Full.B-(int)Math.Round(Config.Offset*monitor.Scale);
        var target=new Point((area.L+area.R)/2,bottom);
        bool returning=hiding;
        hiding=false;
        if(Floating&&CenterKept)floatingShown[0]=true;
        UpdateFloatingSensors(target);
        UpdateMacVisual();
        bool wantCenter=CenterVisible(local.Bar,full,hiding,centerPinned,floatingShown[0]);
        if(same&&pin==target&&!macChanged&&(!wantCenter||Visible)){ScheduleFloatingHide();return;}
        pin=target;
        if(wantCenter)Show(pin.X,pin.Y);
        ShowEdges();
        if(returning||Floating)ScheduleFloatingHide();
        if(open!=null&&open is not (":master:" or ":shell:" or ":language:" or ":tray-more:")){
            var i=Array.FindIndex(slots,t=>t.App.Key==open);
            if(i<0)DismissCard();else Open(i,context,fromHover:!explicitlyOpened);
        }
        if(changed&&layout<1)Transition();
    }
    void Hide(){
        middleTask.Cancel();
        if(full){SetCenterPinHotkey(0);StopMacBar();StopCorners();} // Do not reserve the chord or show overlays over a fullscreen app.
        CancelPendingTaskClick();mousePress=releasedMouse=null;nativeActivation=default;ResetFloating();
        if(!hiding){Overflow.Close();CenterLink.Signal(CenterLink.Dismiss);}
        DismissCard();dwell.Stop();leave.Stop();ResetWave();
        drag=insert=-1;tileWheel.Reset();ClearInteraction();
        HideEdges();
        if(Handle!=0&&(!hiding||full))Redraw(!full&&Motion?8:2);
        hiding=true;hot=-1;outside=0;
    }
    long outside;
    internal static bool GroupClickDismiss(bool sameApp,bool explicitlyOpened)=>sameApp&&explicitlyOpened;
    internal static bool KeepCardForKeyboard(nint foreground,nint dock,nint card,bool dockHasKeyboardFocus)=>
        foreground!=0&&(foreground==card||dockHasKeyboardFocus&&foreground==dock);
    // A keyboard selection refers to the same visible application, not the
    // slot now occupied by a different app after paging or a drag reorder.
    internal static int FocusAfterRefresh(Control[] previous,Control[] next,int previousFocus){
        if(previousFocus<0||Array.Find(previous,c=>c.Id==previousFocus) is not { Enabled:true } before)return -1;
        Control? match=null;
        foreach(var c in next){
            bool same=before.AutomationKey is {} key?string.Equals(key,c.AutomationKey,StringComparison.OrdinalIgnoreCase):
                c.AutomationKey==null&&c.Id==before.Id;
            if(!same)continue;
            if(!c.Enabled||match!=null)return -1;
            match=c;
        }
        return match?.Id??-1;
    }
    internal static int AdjacentApp(int focusedId,int direction,int count)=>
        count<=0?-1:focusedId<1||focusedId>count?(direction<0?count:1):Math.Clamp(focusedId+Math.Sign(direction),1,count);
    internal static bool IsContextKey(int key,bool shift)=>key==0x5d||key==0x79&&shift;
    protected override void FocusRequested()=>Redraw(12,GetForegroundWindow());
    protected override bool Shortcut(int key){
        if(key==27){if(open!=null)DismissCard();else Redraw(13);return true;}
        if(key is 37 or 39){
            int next=AdjacentApp(Focus,key==37?-1:1,slots.Length);
            if(next<0)return false;
            Focus=next;return true;
        }
        if(IsContextKey(key,GetAsyncKeyState(16)<0)){
            if(Focus>0&&Focus<=slots.Length){Open(Focus-1,true,keyboardFrom:Handle);return true;}
            if(Focus==0){ShellMenu(Handle);return true;}
        }
        return false;
    }
    void CheckLeave(){
        if(!GetCursorPos(out var p))return;
        if(Fullscreen(monitor)){full=true;Hide();return;}
        bool overDock=GetWindowRect(Handle,out var r)&&r.Contains(p);
        bool overCard=open!=null&&card?.Contains(p)==true;
        if(overCard){dwell.Stop();Hot(-1);}
        if(open==":master:"&&overDock&&!overCard)DismissCard();
        if(!overCard&&!overDock&&!OverEdges(p)&&(GetAsyncKeyState(1)<0||GetAsyncKeyState(2)<0)){DismissCard();return;}
        if(open==":language:"){if(GetAsyncKeyState(1)<0&&!overCard&&!OverEdges(p))DismissCard();return;}
        bool inside=overDock||overCard||Pressed>=0||OverEdges(p)||groupSelected||
            KeepCardForKeyboard(GetForegroundWindow(),Handle,card?.InputHandle??0,Focus>=0);
        if(inside){outside=0;return;}
        if(outside==0)outside=Environment.TickCount64;
        if(Environment.TickCount64-outside<350)return;
        DismissCard();leave.Stop();
    }
    void DismissCard(){
        if(open!=null&&Visible)Redraw();
        ScheduleFloatingHide();
        leave.Stop();generation++;open=null;context=explicitlyOpened=groupSelected=false;card?.DismissCard();
    }
    void Open(int i,bool actions,bool fromHover=false,nint keyboardFrom=0){
        if(i<0||i>=slots.Length||!Visible||hiding||Fullscreen(monitor))return;
        int x=pin.X+(int)Math.Round((centers[i]-Width/2)*monitor.Scale);
        PresentCard(slots[i],actions,x,fromHover,keyboardFrom);
    }
    void PresentCard(Tile tile,bool actions,int center,bool fromHover=false,nint keyboardFrom=0){
        CenterLink.Signal(CenterLink.Dismiss);CenterLink.CloseAudio();Overflow.Close();
        if(card==null){
            using var ready=new ManualResetEventSlim();
            worker=new Thread(()=>{
                using var view=new Card(client,(id,t)=>Ui.BeginInvoke(()=>Command(id,t)),
                    token=>Ui.BeginInvoke(()=>{
                        if(generation!=token)return;
                        open=null;context=explicitlyOpened=groupSelected=false;dwell.Stop();ScheduleFloatingHide();
                        leave.Stop();
                        Redraw();
                    }));
                card=view;ready.Set();view.Run(hidden:true,hosted:true);
            }){IsBackground=true,Name="Dock · карточка"};
            worker.SetApartmentState(ApartmentState.STA);worker.Start();ready.Wait();
        }
        int y=pin.Y-(int)Math.Round((Height+(Config.Bar.Magnify&&Motion?24:9))*monitor.Scale);
        open=tile.App.Key;context=actions;explicitlyOpened=!fromHover;
        groupSelected=explicitlyOpened&&!actions&&tile.Windows.Length>1;
        outside=0;leave.Start();
        Redraw();card!.Open(tile,actions,new(center,y),Config,audio,++generation,keyboardFrom);
    }
    void Command(int id,Tile tile){
        if(tile.Layouts is {} layouts){
            if(open!=":language:")return;
            if(id==Card.LanguageFallbackId){DismissCard();ShellKeys.Settings("regionlanguage");}
            else if(id>=100&&id-100<layouts.Length)ChooseLanguage(layouts[id-100]);
            return;
        }
        if(tile.TrayActions!=null){
            if(tile.TrayActions.Any(item=>item.Id==id))SystemAction(id,trayMoreX);
            return;
        }
        if(id==24){
            var cardWindow=card?.InputHandle??0;
            Open(Array.FindIndex(slots,t=>t.App.Key==tile.App.Key),true,keyboardFrom:cardWindow);
            return;
        }
        if(id==18){RepeatLaunch(tile);return;}
        if(id>=15&&id<=19){DismissCard();ShellAction(id);return;}
        if(id==14){
            Open(Array.FindIndex(slots,t=>t.App.Key==tile.App.Key),false);
            return;
        }
        DismissCard();
        if(id==10){
            var pins=Config.Pins.Where(p=>!p.Key.Equals(tile.App.Key,StringComparison.OrdinalIgnoreCase)).ToList();
            if(!tile.Pinned)pins.Add(tile.App);
            Apply(local with{Pins=pins.ToArray()});
        }else if(id==11)Launch(tile.App);
        else if(id==12)Preferences();
        else if(id==13)foreach(var window in tile.Windows)Close(window);
    }
    bool Apply(Options options,Options? original=null){
        try{options=options.Save(original??local);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){ConfigureCenterPinHotkey();return false;}
        if(options.Bar.ReserveSpace!=local.Bar.ReserveSpace||
            options.Bar.ReserveSpace&&(options.Size!=local.Size||options.Offset!=local.Offset))Recovery.Resize();
        bool modeChanged=options.Bar.MacMode!=local.Bar.MacMode;
        local=options;if(modeChanged){ResetFloating();StopMacRetry();}
        Reload();return true;
    }
    void Reload(){
        middleTask.Cancel();
        ConfigureCenterPinHotkey();
        foreground=-1;Config=Effective();ResetWeather();SettingsChanged();ResetWave();leave.Stop();DismissCard();
        Hot(-1);Redraw(4);Refresh();
    }
    void Preferences(){
        DismissCard();dwell.Stop();
        settings.Show(local,audio!=null,async (original,edited)=>await Ui.InvokeAsync(()=>Apply(edited,original)),()=>Ui.BeginInvoke(()=>PostQuitMessage(0)));
    }
    internal static bool RepeatModifier(int mouseFlags)=>(mouseFlags&0x0c)==0x04; // MK_SHIFT only, never elevation
    internal static bool CycleModifier(int mouseFlags)=>(mouseFlags&0x0c)==0x08; // MK_CONTROL
    internal static WindowInfo? NextGroupWindow(IEnumerable<WindowInfo> windows,nint current){
        // HWND order stays deterministic when activation changes the z order.
        var list=windows.Where(w=>w.Presence!=WindowPresence.Unavailable).OrderBy(w=>w.Handle.ToInt64()).ToArray();
        if(list.Length<2)return null;
        int index=Array.FindIndex(list,w=>w.Handle==current);
        return list[(index+1)%list.Length];
    }
    internal static (GroupClickAction Action,WindowInfo? Target) PlanGroupClick(ShellModeStatus mode,WindowInfo[] windows,nint before,bool cycle,bool sameApp,bool explicitlyOpened){
        if(mode.Mode==ShellPresentation.FullscreenSuppressed)return(GroupClickAction.None,null);
        if(cycle)return NextGroupWindow(windows,before) is {} next?(GroupClickAction.Activate,next):(GroupClickAction.None,null);
        if(mode.EffectiveMac){
            // Live presence has been refreshed from verified HWND ownership;
            // prefer the actual current app window, then a proven press owner,
            // then the first visible front candidate, finally restore one.
            var valid=windows.Where(w=>w.Presence!=WindowPresence.Unavailable);
            var target=valid.FirstOrDefault(w=>w.Presence==WindowPresence.Active)??
                valid.FirstOrDefault(w=>w.Handle==before&&w.Presence==WindowPresence.Open)??
                valid.FirstOrDefault(w=>w.Presence==WindowPresence.Open)??valid.FirstOrDefault();
            return target!=null?(GroupClickAction.Activate,target):(GroupClickAction.None,null);
        }
        return(GroupClickDismiss(sameApp,explicitlyOpened)?GroupClickAction.DismissChooser:GroupClickAction.OpenChooser,null);
    }
    void RepeatLaunch(Tile tile){
        int i=Array.FindIndex(slots,t=>t.App.Key.Equals(tile.App.Key,StringComparison.OrdinalIgnoreCase)&&
            t.App.Launch.Equals(tile.App.Launch,StringComparison.OrdinalIgnoreCase));
        if(i<0||hiding||full||Fullscreen(monitor))return;
        try{
            if(RepeatLaunchTarget(slots[i].App) is not {} start){Open(i,true);return;}
            DismissCard();
            using var request=System.Diagnostics.Process.Start(start);
            // Launch accepted is not proof of a new window; the app can reuse an instance.
        }catch(Exception e) when(e is InvalidOperationException or ArgumentException or IOException or System.ComponentModel.Win32Exception){
            System.Windows.MessageBox.Show("Не удалось запустить приложение ещё раз.","Glass Dock");
        }
    }
    protected override void Activate(int id){
        var gesture=releasedMouse;releasedMouse=null;
        if(gesture!=null)LayoutWave(false); // native mouse-up hit test has completed
        bool repeat=repeatActivation,cycle=cycleActivation;repeatActivation=cycleActivation=false;
        var mode=EffectiveShellMode;
        if(!mode.AllowsTileInput(Utilities)){CancelPendingTaskClick();Refresh();return;}
        CenterLink.Signal(CenterLink.Dismiss);
        if(id is 0 or 89){
            DismissCard();dwell.Stop();CenterLink.CloseAudio();
            shellUntil=Environment.TickCount64+400;
            if(id==0){settings.HideLauncher();ShellKeys.Start();}else ToggleLauncher();
            return;
        }
        settings.HideLauncher();
        if(id>=90){page+=id==90?-1:1;Refresh();return;}
        int i=id-1;
        if(i<0||i>=slots.Length)return;
        dwell.Stop();
        var t=slots[i];
        if(gesture is {} pressed&&!string.Equals(t.App.Key,pressed.Key,StringComparison.OrdinalIgnoreCase))return;
        if(gesture is {} click)activeAtPress=click.Direct.Current;
        if(repeat){RepeatLaunch(t);return;}
        // A click can arrive before the debounced WinEvent scan, especially on launch.
        if(t.Windows.Length==0||rescan.IsEnabled){
            var latest=Enumerate(Config).FirstOrDefault(a=>a.App.Key.Equals(t.App.Key,StringComparison.OrdinalIgnoreCase));
            if(latest==null||latest.Windows.Length==0&&t.Windows.Length!=0){Refresh();return;}
            slots[i]=t=latest;
        }
        if(t.Windows.Length>1){
            var group=t.Windows;
            if(cycle)group=group.Where(Valid).ToArray();
            else if(mode.EffectiveMac){
                var current=NormalizeAppWindow(GetForegroundWindow());
                group=group.Select(w=>RefreshWindow(w,current)).ToArray();
            }
            var plan=PlanGroupClick(mode,group,activeAtPress,cycle,open==t.App.Key&&!context,explicitlyOpened);
            switch(plan.Action){
                case GroupClickAction.Activate when plan.Target is {} target:DismissCard();Switch(target);break;
                case GroupClickAction.DismissChooser:DismissCard();break;
                case GroupClickAction.OpenChooser:Open(i,false,keyboardFrom:Focus==id&&GetForegroundWindow()==Handle?Handle:0);break;
                default:if(mode.EffectiveMac)DismissCard();Refresh();break;
            }
            return;
        }
        DismissCard();
        if(t.Windows.Length==1){FinishTaskClick(t.App.Key,t.Windows[0],gesture,mode);return;}
        long now=Environment.TickCount64;
        if(launching.GetValueOrDefault(t.App.Key)>now)return;
        if(mode.EffectiveMac&&RunningWithoutWindow(t.App)){Open(i,true);return;}
        launching[t.App.Key]=now+2000;
        if(Motion){launch=i;launchTime=now;Transition();}
        Launch(t.App);
    }
    void ConfirmHover(){
        dwell.Stop();
        if(PreviewBlocked()||!Visible||hiding||context||Pressed>=0||hot<0||hot>=slots.Length||
           !GetCursorPos(out var p)||!GetWindowRect(Handle,out var r)||WindowFromPoint(p)!=Handle)return;
        float x=(p.X-r.L-PaddingPixels)/DpiScale,y=(p.Y-r.T-PaddingPixels)/DpiScale;
        if(!Items[hot+UtilityOffset].Bounds.Contains(x,y))return;
        long remaining=approachUntil-Environment.TickCount64;
        if(open!=null&&remaining>0){
            dwell.Interval=TimeSpan.FromMilliseconds(remaining);dwell.Start();return;
        }
        if(!groupSelected)Open(hot,false,fromHover:true);
    }
    void Hot(int i){
        if(hot==i)return;
        hot=i;dwell.Stop();
        if(i>=0&&Pressed<0&&Config.Preview&&!PreviewBlocked()&&!context&&!groupSelected&&slots[i].App.Key!=open){
            dwell.Interval=TimeSpan.FromMilliseconds(open==null?Config.Delay:200);dwell.Start();
        }
    }
    bool OwnsTaskChrome(nint h)=>h!=0&&(h==Handle||h==card?.InputHandle||macBar?.OwnsFocus(h)==true);
    void RememberTaskFocus(nint active,long? timestamp=null){
        bool owned=OwnsTaskChrome(active);
        focusTrail.Observe(active,owned,timestamp??Environment.TickCount64);
        if(active!=0&&!owned)lastTaskFocus=TaskForegroundStamp.Capture(active);
    }
    int AppAt(float x,float y){
        for(int j=0;j<slots.Length;j++)if(Items[j+UtilityOffset].Bounds.Contains(x,y))return j;
        return -1;
    }
    string? ActivationKey(){
        if(DpiScale<=0||!GetCursorPos(out var cursor)||!GetWindowRect(Handle,out var r))return null;
        int i=AppAt((cursor.X-r.L-PaddingPixels)/DpiScale,(cursor.Y-r.T-PaddingPixels)/DpiScale);
        return i>=0?slots[i].App.Key:null;
    }
    void CancelPendingTaskClick(){taskReturnTimer.Stop();pendingTaskClick=null;}
    void ResolvePendingTaskClick(){
        if(pendingTaskClick is not {} p){taskReturnTimer.Stop();return;}
        var mode=EffectiveShellMode;
        if(disposed||hiding||!mode.AllowsTileInput(Utilities)||mode.EffectiveMac||GetAsyncKeyState(1)<0||
            !slots.Any(t=>t.App.Key.Equals(p.Key,StringComparison.OrdinalIgnoreCase)&&t.Windows.Length==1&&t.Windows[0].Identity==p.Window.Identity)){
            CancelPendingTaskClick();return;
        }
        nint foreground=GetForegroundWindow();
        var result=TaskClickReturn.Decide(p.Window,p.Before,p.Interruption,foreground,OwnsTaskChrome(foreground),Environment.TickCount64>=p.Deadline);
        if(result==TaskReturnDecision.Wait)return;
        CancelPendingTaskClick();
        if(result==TaskReturnDecision.Minimize)MinimizeTask(p.Window,p.Before);
        else if(result==TaskReturnDecision.Activate)Switch(p.Window);
    }
    void FinishTaskClick(string key,WindowInfo target,DockTilePress? gesture,ShellModeStatus mode){
        if(gesture is not {} click){Switch(target,mode.EffectiveMac?null:activeAtPress);return;}
        // An unknown foreign foreground is NOT ours. The causal check returns
        // a minimize for the exact captured target, without activating an unrelated window.
        var decision=TaskClickReturn.Initial(target,click,GetForegroundWindow(),OwnsTaskChrome,Environment.TickCount64,!mode.EffectiveMac);
        switch(decision.Decision){
            case TaskReturnDecision.Minimize:MinimizeTask(target,decision.Before);break;
            case TaskReturnDecision.MinimizeWithoutActivation:MinimizeTask(target,decision.Before,true);break;
            case TaskReturnDecision.Activate:Switch(target);break;
            case TaskReturnDecision.Wait:
                pendingTaskClick=new(key,target,decision.Before,decision.Interruption,click.ReleasedAt+TaskClickReturn.WaitMs);
                taskReturnTimer.Start();break;
        }
    }
    protected override int? Pointer(uint m,int data,float x,float y){
        if(m is 0x2a3 or 0x215 or 8 or 0x201 or 0x205 or 0x100 or 0x8014 or 0x8066)middleTask.Cancel();
        if(m==0x200)middleTask.Move(x,y,data);
        if(m is 0x207 or 0x208){
            var mode=EffectiveShellMode;
            bool allowed=!disposed&&Visible&&!hiding&&!full&&mode.AllowsTileInput(Utilities)&&
                !mode.EffectiveMac&&mousePress==null&&Pressed<0&&drag<0&&!Fullscreen(monitor);
            int index=allowed?AppAt(x,y):-1;
            var app=index>=0?slots[index].App:null;
            if(m==0x207){
                if(allowed){CancelPendingTaskClick();dwell.Stop();}
                middleTask.Begin(allowed,app,index+1,index>=0?Items[index+UtilityOffset].Bounds:default,data,Environment.TickCount64);
            }else if(middleTask.Release(allowed,app,index+1,x,y,data,Environment.TickCount64))RepeatLaunch(slots[index]);
            return 0;
        }
        // Observe the real foreground before any activation/capture on a mouse press.
        if(m==0x21){
            long now=Environment.TickCount64;
            nint before=GetForegroundWindow();RememberTaskFocus(before,now);
            windowPress.Observe(before,now);
            nativeActivation=TaskActivationEvidence.Capture(ActivationKey(),now,focusTrail);
            return 0;
        }
        int i=m is 0x200 or 0x201 or 0x202 or 0x205 or 0x20a?AppAt(x,y):-1;
        if(m is 0x201 or 0x8014 or 0x100){
            CancelPendingTaskClick();
            long now=Environment.TickCount64;
            var active=GetForegroundWindow();RememberTaskFocus(active,now);
            // Preserve a physical press's immutable identity until native up;
            // focus/key/UIA messages cannot overwrite it midway.
            if(m==0x201||mousePress==null){
                activeAtPress=m==0x201?windowPress.Consume(active,Handle,now,lastTaskFocus,OwnsTaskChrome):NormalizeAppWindow(active);
                repeatActivation=cycleActivation=false;
                repeatAtPress=m==0x201&&RepeatModifier(data);
                cycleAtPress=m==0x201&&CycleModifier(data);
            }
            if(m==0x201){
                releasedMouse=null;
                if(i>=0){
                    var tile=slots[i];
                    var pre=tile.Windows.Length==1?nativeActivation.Match(tile.App.Key,tile.Windows[0],now):default;
                    bool preExact=tile.Windows.Length==1&&nativeActivation.IsCurrent(tile.App.Key,tile.Windows[0],now);
                    mousePress=new(tile.App.Key,i+1,Items[i+UtilityOffset].Bounds,now,TaskForegroundStamp.Capture(activeAtPress),pre,active,PreactivationExact:preExact);
                }else mousePress=null;
                nativeActivation=default;
            }
        }
        if(m==0x8066){CancelPendingTaskClick();mousePress=releasedMouse=null;nativeActivation=default;ResetWave();LayoutWave(false);hot=drag=insert=-1;return null;}
        if(m==0x806d){
            foreach(var item in Items)if(item.Bounds.Contains(x,y))return 1;
            return 0;
        }

        if(m is 0x2a3 or 0x202 or 0x215)ScheduleFloatingHide();
        if(m==0x2a3&&drag<0){Hot(-1);Aim(float.NaN);AimUtilities(-1);}
        if(m==0x201&&i>=0&&Motion){press=i;pressTime=Environment.TickCount64;Transition();}
        if(m==0x200){
            if(Pressed>0&&Pressed<=slots.Length&&(drag>=0||Math.Abs(x-startX)>6)){
                AimUtilities(-1);MoveDrag(x,y);return 1;
            }
            AimUtilities(Utilities?UtilityAt(x,y,Height):-1);
            if(open!=null&&y<Height*.46f&&y<lastY)approachUntil=Environment.TickCount64+420;
            Aim(i>=0?x:float.NaN);lastY=y;Hot(i);
        }
        if(m==0x201){
            if(context)DismissCard();
            cancelDrag=false;startX=x;dwell.Stop();
            if(i<0&&x>FirstTile-6&&x<Width-70)return 0;
        }
        if(m==0x202){
            var held=mousePress;mousePress=null;
            bool confirmed=drag<0&&i>=0&&Pressed==i+1&&held is {} stamp&&stamp.Confirms(slots[i].App.Key,i+1,x,y);
            releasedMouse=confirmed&&held is {} released?released with{ReleasedAt=Environment.TickCount64}:null;
            if(held!=null&&!confirmed){Pressed=-1;LayoutWave(false);}
            repeatActivation=repeatAtPress&&confirmed;cycleActivation=cycleAtPress&&confirmed;
            repeatAtPress=cycleAtPress=false;
            if(drag>=0){releasedMouse=null;FinishDrag(x,y);Pressed=-1;}
        }
        if(m==0x215){
            // ReleaseCapture can synchronously send this after the valid mouse-up;
            // keep releasedMouse until Activate consumes it.
            bool lost=mousePress!=null;mousePress=null;nativeActivation=default;
            if(drag>=0){drag=insert=-1;ResetWave();LayoutWave(false);}
            else if(lost)LayoutWave(false);
        }
        if(m==0x205){
            CancelPendingTaskClick();
            dwell.Stop();
            if(context&&open==(i>=0?slots[i].App.Key:":shell:"))DismissCard();
            else if(i>=0)Open(i,true);else if(Utilities&&x<=82)ShellMenu();else Preferences();
            return 1;
        }
        if(m==0x20a){
            if(i>=0&&Config.Wheel&&Level(slots[i]) is {} level){
                int steps=tileWheel.Push(level.Path,(short)(data>>16),Environment.TickCount64);
                if(steps!=0)client.Send(new(level.Path,"step",Math.Clamp(steps*2,-20,20)));
            }else tileWheel.Reset();
            return 0;
        }
        return null;
    }
    AudioLevel? Level(Tile tile)=>Config.Audio?audio?.Find(tile.Windows.FirstOrDefault()?.Path??tile.App.Key):null;
    protected override void Paint(ref Canvas c){
        float cy=Height/2f;
        // Paint follows the finite wave, but Start and Search keep fixed hitboxes.
        if(Utilities)PaintUtilities(ref c,Height,toolsHover.Start,toolsHover.Search,Config.Bar.Magnify&&Motion?MagnifyPeak(Config.Bar.Intensity):0,
            Ink,Accent,Inset,Focus,Pressed,System.Windows.SystemParameters.HighContrast,DpiScale);
        if(Utilities&&slots.Length!=0)c.Add(Shape.Fill,new(85,cy-11,1,22),.5f,Sub,.33f);
        int boundary=drag>=0?previewSplit:split;
        if(boundary>0&&boundary<slots.Length){
            float sep=FirstTile+boundary*pitch+7;
            c.Add(Shape.Fill,new(sep,cy-10,1,20),.5f,Sub,.36f);
        }
        PaintDepartures(ref c);
        // The current real task is authoritative. A genuinely focused Dock/card
        // may preserve only the existing verified task stamp, never an open preview.
        nint foregroundWindow=GetForegroundWindow();
        bool ownChrome=OwnsTaskChrome(foregroundWindow);
        var active=VisualTaskTarget(foregroundWindow,ownChrome,ownChrome?lastTaskFocus.Current:0,
            ownChrome?0:NormalizeAppWindow(foregroundWindow));
        for(int i=0;i<slots.Length;i++){
            if(i==drag)continue;
            var tile=slots[i];
            bool front=VisualTaskActive(tile,active,static w=>Valid(w)&&!IsIconic(w.Handle));
            float x=centers[i],size=sizes[i];
            if(size<1)continue;
            float y=tops[i]+size/2;
            bool focused=Focus==i+1;
            var lens=new Box(x-pitch/2+3,7,pitch-6,Height-14);
            PaintAppLens(ref c,lens,front,hot==i||Hover==i+1,focused,Config.Bar.Magnify,Accent,Inset);
            DrawIcon(ref c,tile,new(x-size/2,y-size/2,size,size));
            if(tile.Windows.Length>0){
                PaintAppIndicator(ref c,x,Height,tile.Windows.Length>1,front,Accent,Ink);
            }
            if(Config.Indicators&&Level(tile) is {} a&&(a.Playing||a.Muted)){
                float badge=x+size*.36f;
                Dot(ref c,badge,cy+8,7,Light?0xf8fbffu:0x132331u);
                for(int j=-1;j<=1;j++){
                    float h=a.Muted?0:j==0?4:2;
                    c.Line(badge+j*3,cy+8-h,badge+j*3,cy+8+h,a.Muted?Sub:Light?0x127660u:0x67e3c9u,1.7f);
                }
                if(a.Muted)c.Line(badge-4,cy+8,badge+4,cy+8,Sub);
            }
        }
        if(drag>=0){
            float x=SlotCenter(insert,previewSplit),size=layoutIcon;
            c.Add(Shape.Fill,new(x-pitch/2+2,5,pitch-4,Height-10),11,Accent,.17f);
            c.Add(Shape.Fill,new(x-7,Height-7,14,3),1.5f,Accent,.95f);
            DrawIcon(ref c,slots[drag],new(dragX-size/2,dragY-size/2,size,size));
        }
        if(total>capacity)for(int j=0;j<2;j++){
            int id=90+j;
            bool available=j==0?page>0:(page+1)*capacity<total;
            var button=new Box(Width-67+j*30,cy-13,26,26);
            c.Add(Shape.Fill,button,9,available&&Hover==id?Accent:Inset,available&&Hover==id?.20f:.09f);
            if(Focus==id)c.Add(Shape.Outline,button,9,Accent,.8f);
            c.Label(j==0?"‹":"›",new(button.X+8,button.Y,15,button.H),available?Ink:Sub,Font.Title);
        }
    }
    internal static nint VisualTaskTarget(nint foreground,bool ownChrome,nint verifiedPrevious,nint normalized)=>
        foreground==0?0:ownChrome?verifiedPrevious:normalized;
    internal static bool VisualTaskActive(Tile tile,nint active,Func<WindowInfo,bool> valid){
        if(active==0)return false;
        foreach(var window in tile.Windows)if(window.Handle==active&&valid(window))return true;
        return false;
    }
    internal static void PaintAppLens(ref Canvas c,Box lens,bool front,bool hovered,bool focused,bool magnify,uint accent,uint inset){
        // With magnification the wave alone provides inactive pointer feedback.
        // A persistent accent is reserved for the active task, and keyboard
        // focus is independent of hover/click/preview.
        if(front)c.Add(Shape.Fill,lens,12,accent,.18f);
        else if(hovered&&!magnify)c.Add(Shape.Fill,lens,12,inset,.12f);
        // End the focus outline before the separate running/active marker.
        if(focused)c.Add(Shape.Outline,lens with{H=Math.Max(0,lens.H-3)},12,accent,.85f);
    }
    internal static void PaintAppIndicator(ref Canvas c,float x,int height,bool group,bool front,uint accent,uint ink){
        float w=front?15:4;
        float center=group?x-3:x;
        c.Add(Shape.Fill,new(center-w/2,height-7,w,3.5f),1.75f,front?accent:ink,front?1:.83f);
        if(group)Dot(ref c,center+w/2+4.5f,height-5.25f,1.5f,front?accent:ink);
    }
    public override void Dispose(){
        middleTask.Cancel();
        Overflow.Close();
        CenterLink.Signal(CenterLink.Dismiss);
        CancelPendingTaskClick();disposed=true;DisposeCorners();ResetFloating();StopMacBar();ReleaseLauncher();EndReplacement();StopStatus();
        SystemEvents.DisplaySettingsChanged-=DisplayChanged;
        SystemEvents.UserPreferenceChanged-=PreferencesChanged;
        foreach(var h in hooks)if(h!=0)UnhookWinEvent(h);
        client.Dispose();card?.Quit();worker?.Join(1200);settings.Dispose();base.Dispose();
    }
}
