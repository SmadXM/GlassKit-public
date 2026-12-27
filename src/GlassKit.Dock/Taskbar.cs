using System.Diagnostics;
namespace GlassKit.Dock;

sealed partial class Dock
{
    Process? guard;
    BarPlan Plan=>local.Bar with{Mode=1,Height=local.Size,Icon=local.Icon,Gap=local.Offset,Motion=local.Motion,
        CenterPinHotkey=centerPinFailed?0:local.Bar.CenterPinHotkey};
    void HandleTaskbar(Request request){
        if(request.Command=="restore"){PostQuitMessage(0);return;}
        if(request.Command!="taskbar"||request.Link?.Bar is not {} p||
            p.Height is <48 or >60||p.Icon is <26 or >36||p.Intensity is <0 or >2||
            p.Margin is <14 or >24||p.Motion is not (0 or 100)||p.CenterPinHotkey is <0 or >3||p.Corners!=p.Corners?.Checked())return;
        if(request.Baseline?.Bar is {} baseline){
            try{p=SettingsTransaction.Merge(Plan,baseline,p);}
            catch(IOException){return;}
        }
        // A failed new registration is not saved. Restore our previous chord
        // before reporting failure; Windows keeps any shortcut we do not own.
        if(!full&&!p.ReserveSpace&&p.AutoHideFloating&&!p.KeepCenterVisible&&
            (p.CenterPinHotkey!=local.Bar.CenterPinHotkey||local.Bar.KeepCenterVisible)&&
            !SetCenterPinHotkey(p.CenterPinHotkey)){
            if(!SetCenterPinHotkey(Floating&&!local.Bar.KeepCenterVisible?local.Bar.CenterPinHotkey:0))centerPinned=false;
            centerPinConflict.Set();
            return;
        }
        Apply(local with{Bar=p,Size=p.Height,Icon=p.Icon,Motion=p.Motion});
    }
    void BeginReplacement(){
        guard=Recovery.Begin(local.Bar.ReserveSpace?local.Size+local.Offset+6:0);
        guard.Exited+=(_,_)=>Ui.BeginInvoke(()=>{
            if(!disposed){centerPinned=false;SetCenterPinHotkey(0);ResetFloating();Recovery.Emergency();PostQuitMessage(0);}
        });
        guard.EnableRaisingEvents=true;
    }
    void EndReplacement(){
        if(guard==null)return;
        Recovery.Emergency();guard.Dispose();guard=null;
    }
    readonly DispatcherTimer language=new(){Interval=TimeSpan.FromMilliseconds(850)};
    readonly DispatcherTimer minute=new();
    Indicators status=Live.Read();
    int widgetWidth,trayWidth,trayMoreX;
    bool trayOverlapsFlyout,trayOverflowSensorBlocked;
    Control[] trayItems=[],trayMore=[];
    Edge? widgets,tray;
    readonly List<Thread> edgeThreads=[];
    GlassKit.Audio.Engine? fallback;
    AudioLevel? direct;
    void MonitorSound(){
        if(audio!=null||!Plan.Tray){
            var old=fallback;fallback=null;direct=null;
            if(old!=null)_=Task.Run(old.Dispose);
        }else if(fallback==null){
            fallback=new GlassKit.Audio.Engine(s=>Ui.BeginInvoke(()=>{
                if(disposed||audio!=null||fallback==null)return;
                direct=s.Master;UpdateTray();
            }),true);
        }
    }
    void StartStatus(){
        StartBadge();WatchWidgets();
        language.Tick+=(_,_)=>{
            string current=Live.Language();
            if(current!=status.Layout){status=status with{Layout=current};UpdateTray();}
        };
        minute.Tick+=(_,_)=>{
            if((trayWidth>0||MacActive)&&!liveBadge&&listener!=null)ReadBadge(false);
            StatusChanged(null,EventArgs.Empty);
        };
        SystemEvents.PowerModeChanged+=OnPower;
        SystemEvents.TimeChanged+=StatusChanged;
    }
    void OnPower(object? sender,PowerModeChangedEventArgs args)=>StatusChanged(sender,args);
    void StatusChanged(object? sender,EventArgs args)=>Ui.BeginInvoke(()=>{
        if(disposed||hiding)return;
        status=Live.Read();
        foreground=-1;Refresh();
    });
    void StopStatus(){
        StopBadge();widgetWatch?.Unregister(null);widgetChange.Dispose();
        fallback?.Dispose();fallback=null;
        weatherStop?.Cancel();weatherStop?.Dispose();
        minute.Stop();language.Stop();
        SystemEvents.PowerModeChanged-=OnPower;
        SystemEvents.TimeChanged-=StatusChanged;
        widgets?.Quit();tray?.Quit();
        foreach(var thread in edgeThreads)thread.Join(900);
    }
    int ArrangeEdges(){
        var plan=Plan;MonitorSound();
        int available=(int)(monitor.Area.Width/monitor.Scale);
        if(MacActive){widgetWidth=trayWidth=0;trayItems=trayMore=[];return available-2*plan.Margin;}
        int limit=TrayLimit(monitor.Area.Width,monitor.Scale,plan.Margin);
        widgetWidth=plan.Widgets&&limit>=80?(limit>=144?144:limit>=96&&widgetOptions.DockTemperature?96:80):0;
        (trayItems,trayWidth,trayMore)=PlanTray(plan,limit,Height);
        return available-2*(Math.Max(widgetWidth,trayWidth)+plan.Margin+14);
    }
    internal static int TrayLimit(int physicalWidth,double scale,int margin)=>((int)(physicalWidth/scale)-260)/2-margin-14;
    internal static (Control[] Items,int Width) TrayGeometry(BarPlan plan,int limit,int height){
        var (items,width,_)=PlanTray(plan,limit,height);
        return (items,width);
    }
    internal static (Control[] Items,int Width,Control[] More) PlanTray(BarPlan plan,int limit,int height){
        if(!plan.Tray||limit<74)return ([],0,[]);
        (int Id,string Name,int Width)[] order=[
            (2,"Скрытые значки Windows",34),(6,"Glass Audio",37),(5,"Glass Control Center",37),
            (3,"Выбор раскладки",48),(9,"Календарь и уведомления",91)];
        const int moreWidth=32,clockWidth=91,minPadding=6;
        int padding=10;
        var direct=new List<(int Id,string Name,int Width)>();
        var missing=new List<(int Id,string Name,int Width)>();
        if(order.Sum(i=>i.Width)+2*padding<=limit)direct.AddRange(order);
        else if(limit>=clockWidth+moreWidth+2*minPadding){
            // Preserve full clock and an explicit, focusable overflow at 135–142 DIP.
            padding=Math.Min(padding,(limit-clockWidth-moreWidth)/2);
            int remaining=limit-clockWidth-moreWidth-2*padding;
            var selected=new HashSet<int>();
            // Keep the Windows overflow affordance and the language beside the
            // calendar where they fit. Everything else has its original action
            // in a separately named GlassKit menu, never a cloned Windows tray.
            foreach(int id in new[]{2,3,6,5}){
                var item=order.First(i=>i.Id==id);
                if(item.Width<=remaining){selected.Add(id);remaining-=item.Width;}
            }
            direct.AddRange(order.Where(i=>selected.Contains(i.Id)));
            direct.Add((8,"Ещё · действия GlassKit",moreWidth));direct.Add(order[^1]);
            missing.AddRange(order.Where(i=>i.Id!=9&&!selected.Contains(i.Id)));
        }else{
            // One useful hit target, not a calendar island that strands four commands.
            // Time remains visible inside the combined affordance; the calendar is a real menu row.
            direct.Add((8,"Ещё · часы и системные действия",limit-2*padding));
            missing.AddRange(order);
        }
        int x=padding;
        var items=new List<Control>(direct.Count);
        foreach(var item in direct){
            items.Add(new(item.Id,Role.Button,item.Name,new(x,5,item.Width,height-10)));x+=item.Width;
        }
        return (items.ToArray(),x+padding,missing.Select(item=>new Control(item.Id,Role.Button,item.Name,default)).ToArray());
    }
    Edge CreateEdge(int kind){
        using var ready=new ManualResetEventSlim();
        Edge? created=null;
        var thread=new Thread(()=>{
            using var edge=new Edge(kind,(id,x,keyboardFrom)=>Ui.BeginInvoke(()=>{if(!MacActive)SystemAction(id,x,keyboardFrom);}),
                ()=>Ui.BeginInvoke(ScheduleFloatingHide));
            created=edge;ready.Set();edge.Run(hidden:true,hosted:true);
        }){IsBackground=true,Name=kind==3?"Dock · виджеты":"Dock · системная область"};
        thread.SetApartmentState(ApartmentState.STA);edgeThreads.Add(thread);thread.Start();ready.Wait();
        return created!;
    }
    int Center(int width,bool left){
        var distance=(int)Math.Round((Plan.Margin+width/2d)*monitor.Scale);
        return left!=Plan.Reverse?monitor.Area.L+distance:monitor.Area.R-distance;
    }
    void ShowEdges(){
        if(MacActive){
            trayOverlapsFlyout=trayOverflowSensorBlocked=false;widgets?.Update(null,false);tray?.Update(null,false);
            status=Live.Read();UpdateMacVisual();
            language.Start();
            var time=DateTime.Now;minute.Interval=TimeSpan.FromMilliseconds(60040-time.Second*1000-time.Millisecond);minute.Start();
            return;
        }
        UpdateWeather();
        if(widgetWidth>0){
            widgets??=CreateEdge(3);
            string? temperature=widgetOptions.DockTemperature&&forecast!=null?widgetOptions.Degrees(forecast.Temperature)+(widgetOptions.Fahrenheit?"F":"C"):null;
            var weatherItems=WeatherEdgeControls(widgetWidth,Height,temperature!=null,widgetOptions.Enabled);
            widgets.Update(new(Config,status with{Temperature=temperature,Code=widgetOptions.DockTemperature?forecast?.Code:null,Description=widgetOptions.CompactDescription},widgetWidth,
                weatherItems,
                Center(widgetWidth,true),pin.Y),Motion,!Floating||floatingShown[1]);
        }else widgets?.Update(null,false);
        if(trayWidth>0){
            tray??=CreateEdge(4);
            var now=DateTime.Now;
            status=status with{Time=now.ToShortTimeString(),Date=now.ToShortDateString(),Layout=Live.Language()};
            UpdateTray();

            language.Start();
        }else{trayOverlapsFlyout=trayOverflowSensorBlocked=false;language.Stop();tray?.Update(null,false);}
        if(trayWidth>0||weatherKey!=null){
            var clock=DateTime.Now;
            minute.Interval=TimeSpan.FromMilliseconds(60040-clock.Second*1000-clock.Millisecond);
            minute.Start();
        }else minute.Stop();
    }
    void UpdateTray(bool slide=false){
        if(hiding||full)return;
        if(MacActive){trayOverlapsFlyout=trayOverflowSensorBlocked=false;UpdateMacVisual();return;}
        if(trayWidth==0||tray==null){trayOverlapsFlyout=trayOverflowSensorBlocked=false;return;}
        // Sample currently verified Explorer bounds even after a queued HIDE/DESTROY:
        // a replacement popup could already be visible. Never trust a stale event.
        var popup=Overflow.VisibleBounds(out nint active);
        observedOverflow=active;int center=Center(trayWidth,false);
        status=status with{Unseen=unseen,Sound=audio?.Master??direct,OverflowOpen=popup!=null,FocusActive=focusActive};
        bool overlap=OverflowPlacement.Intersects(center,pin.Y,trayWidth,Height,monitor.Scale,popup);
        bool blockWake=overlap||OverflowPlacement.WakeCollides(center,trayWidth,monitor.Scale,monitor.Full,popup);
        bool ended=trayOverlapsFlyout&&!overlap,wakeChanged=blockWake!=trayOverflowSensorBlocked;
        trayOverlapsFlyout=overlap;trayOverflowSensorBlocked=blockWake;
        if(wakeChanged&&Floating)UpdateFloatingSensors(pin);
        if(ended)ScheduleFloatingHide();
        // Always render the normal strip. On intersection only our own native window
        // yields z-order; uncovered controls (including the chevron) remain interactive.
        tray.Update(new(Config,status,trayWidth,trayItems,center,pin.Y,overlap?active:0),Motion,!Floating||floatingShown[2],slide);
    }
    void HideEdges(){
        trayOverlapsFlyout=trayOverflowSensorBlocked=false;
        minute.Stop();language.Stop();
        widgets?.Update(null,!full&&Motion);tray?.Update(null,!full&&Motion);
    }
    bool OverEdges(Point p)=>macBar?.Contains(p)==true||widgets?.Contains(p)==true||tray?.Contains(p)==true;
    void ShellMenu(nint keyboardFrom=0){
        int center=pin.X+(int)((24-Width/2d)*monitor.Scale);
        PresentCard(new(new(":shell:","GlassKit",Environment.ProcessPath!),[],false),true,center,keyboardFrom:keyboardFrom);
    }
    void ShellAction(int id){
        switch(id){
            case 15:
                var hub=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../Hub/GlassKit.Hub.exe"));
                if(!File.Exists(hub))hub=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../GlassKit.Hub/bin/Release/net10.0-windows/GlassKit.Hub.exe"));
                string saved=Path.Combine(SharedLook.Root,"Hub","application.txt");
                if(!File.Exists(hub)&&File.Exists(saved)){
                    string candidate=File.ReadAllText(saved);
                    if(Path.GetFileName(candidate)=="GlassKit.Hub.exe"&&Path.IsPathFullyQualified(candidate))hub=candidate;
                }
                Launch(new(hub,"Glass Hub",hub));break;
            case 16:Preferences();break;
            case 19:PostQuitMessage(0);break;
        }
    }
    void SystemAction(int id,int x,nint keyboardFrom=0){
        if(hiding||full||Fullscreen(monitor))return;
        if(WeatherSourceAction(id,uri=>GlassKit.Design.WeatherReferences.Open(uri)))return;
        if(Floating&&id is 1 or 2 or 5 or 6 or 7 or 8 or 9)floatingPopupUntil=Environment.TickCount64+1800;
        dwell.Stop();
        settings.HideLauncher();
        if((id==3&&open==":language:")||(id==8&&open==":tray-more:")){DismissCard();return;}
        DismissCard();
        if(id==8){
            Overflow.Close();
            if(trayMore.Length>0){
                trayMoreX=x;
                PresentCard(new(new(":tray-more:","Ещё",Environment.ProcessPath!),[],false,TrayActions:trayMore),true,x,keyboardFrom:keyboardFrom);
            }
            return;
        }
        if(id is not (1 or 5 or 9))CenterLink.Signal(CenterLink.Dismiss);
        if(id!=6)CenterLink.CloseAudio();
        if(id!=2)Overflow.Close();
        switch(id){
            case 1:if(!widgetOptions.Enabled||!CenterLink.OpenWidgets()){
                CenterLink.Signal(CenterLink.Dismiss);ShellKeys.Windows('W');
            }break;
            case 2:Overflow.Toggle();break;
            case 3:ShowLanguages(x);break;
            case 5:CenterLink.Open();break;
            case 6:OpenAudio(x);break;
            case 9:if(!CenterLink.OpenNotices())ShellKeys.Windows('N');break;
        }
    }
}
