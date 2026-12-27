namespace GlassKit.Hub;
sealed partial class Hub
{
    // At most one request in flight. A drag replaces the pending target.
    (LinkOptions Link,LinkOptions Baseline,int Pid)? pendingDock;
    bool sendingDock;
    async void UpdateDock(LinkOptions link,LinkOptions baseline,int pid){
        pendingDock=(link,pendingDock is {} queued&&queued.Pid==pid?queued.Baseline:baseline,pid);
        if(sendingDock)return;
        sendingDock=true;
        try{
            while(!closed&&pendingDock.HasValue){
                await Task.Delay(45);
                if(closed)return;
                var target=pendingDock.Value;
                pendingDock=null;
                var reply=await ModuleControl.Ask("Dock","taskbar",target.Link,target.Baseline);
                if(reply.Pid==target.Pid&&reply.Link?.Bar is {} confirmed&&target.Link.Bar is {} requested&&target.Baseline.Bar?.CenterPinHotkey!=requested.CenterPinHotkey&&confirmed.CenterPinHotkey!=requested.CenterPinHotkey){
                    modules["Dock"]=modules["Dock"] with{Reply=reply};
                    throw new IOException("Сочетание для центрального Dock занято. Выберите другое в настройках.");
                }
                if(reply.Pid!=target.Pid||reply.Link?.Bar is not {} actual||target.Baseline.Bar is not {} previous||target.Link.Bar is not {} wanted||!SettingsTransaction.Confirmed(actual,previous,wanted))
                    throw new IOException("Dock не подтвердил изменение настроек.");
                modules["Dock"]=modules["Dock"] with{Reply=reply};
            }
        }catch(Exception e){
            pendingDock=null;Log(e.Message);
            if(!closed)MessageBox.Show(this,e.Message,"Glass Dock");
        }finally{
            sendingDock=false;
            if(!closed&&page==7&&System.Windows.Input.Mouse.Captured==null)RenderPage();
        }
    }
    FrameworkElement TaskbarPage(){
        var dock=modules.GetValueOrDefault("Dock");
        var link=dock?.Reply?.Link;
        var panel=Stack(T("Glass Dock заменяет панель Windows на время работы.",14,kit.Secondary),Gap(16));
        if(dock==null||link?.Bar is not {} bar||!Version.TryParse(dock.Version,out var version)||version<new Version(0,4,4)){
            if(dock?.CanControl==true&&!dock.Running)
                panel.Children.Add(kit.Button("Запустить Glass Dock",()=>Run(()=>Switch(dock)),"Primary"));
            else panel.Children.Add(T("Для настройки запустите Glass Dock 0.4.4 или новее."));
            return panel;
        }
        void Send(BarPlan next){
            var previous=bar;bar=next;
            UpdateDock(link with{Bar=next},link with{Bar=previous},dock.Pid);
        }
        if(version>=new Version(0,4,23)){
            var selector=ShellModeSelector.Choices(kit,bar.MacMode,chosen=>Run(async ()=>{
                // A just-released slider must finish its own baseline patch first.
                while(sendingDock&&!closed)await Task.Delay(20);
                if(closed)return;
                var reply=await ShellModeSelector.Change(dock.Pid,chosen,(command,target,baseline)=>
                    ModuleControl.Ask("Dock",command,target,baseline,dock.Pid));
                if(!closed&&modules.TryGetValue("Dock",out var prior)&&prior.Pid==reply.Pid)
                    modules["Dock"]=prior with{Reply=reply};
            }));
            selector.IsEnabled=ShellModeSelector.Supports(dock.Reply);
            var help=T(selector.IsEnabled?"Windows: "+ShellModeSelector.WindowsHelp+"\nmacOS: "+ShellModeSelector.MacHelp:ShellModeSelector.LegacyHelp,12,kit.Secondary);
            help.TextWrapping=TextWrapping.Wrap;
            var presentation=ShellModeSelector.Presentation(dock.Reply);
            var liveMode=T(presentation.Text,12,presentation.Warning?kit.Warning:kit.Secondary);
            liveMode.TextWrapping=TextWrapping.Wrap;
            System.Windows.Automation.AutomationProperties.SetName(liveMode,"Фактический режим: "+presentation.Text);
            panel.Children.Add(Box(Stack(T("Режим оболочки",16,null,600),Gap(8),selector,Gap(8),liveMode,Gap(5),help),16));
            panel.Children.Add(Gap(12));
        }
        if(version>=new Version(0,4,11)){
            panel.Children.Add(Box(Toggle("Резервировать пространство для панели",bar.ReserveSpace,
                value=>Send(bar with{ReserveSpace=value})),16));
            if(version>=new Version(0,4,12)){
                var autoHide=Toggle("Автоматически скрывать плавающие панели",bar.AutoHideFloating,
                    value=>Send(bar with{AutoHideFloating=value}));
                autoHide.IsEnabled=!bar.ReserveSpace;
                panel.Children.Add(Gap(8));
                panel.Children.Add(Box(autoHide,16));
                if(version>=new Version(0,4,15)){
                    var handles=Toggle("Показывать полоски скрытых панелей",bar.ShowFloatingHandles,
                        value=>Send(bar with{ShowFloatingHandles=value}));
                    handles.IsEnabled=!bar.ReserveSpace&&bar.AutoHideFloating;
                    handles.ToolTip=kit.Tip("Только у скрытых панелей. В полноэкранном режиме полоски не видны.");
                    panel.Children.Add(Gap(8));panel.Children.Add(Box(handles,16));
                    var chord=kit.GlassDropdown(["Выкл.","Ctrl + Alt + Space","Ctrl + Alt + D","Ctrl + Shift + Space"],
                        Math.Clamp(bar.CenterPinHotkey,0,3),n=>Send(bar with{CenterPinHotkey=n}));
                    chord.IsEnabled=!bar.ReserveSpace&&bar.AutoHideFloating&&!bar.KeepCenterVisible;
                    var status=T("Повторное нажатие возвращает автоскрытие. Игры и видео не перекрываются.",12,kit.Secondary);
                    status.TextWrapping=TextWrapping.Wrap;
                    try{
                        if(EventWaitHandle.TryOpenExisting(@"Local\GlassKit.Dock.CenterPin.Conflict",out var unavailable)){
                            using(unavailable)if(unavailable.WaitOne(0)){status.Text="Сочетание занято. Выберите другое, чтобы закрепление работало.";status.Foreground=kit.Warning;}
                        }
                    }catch(UnauthorizedAccessException){}
                    panel.Children.Add(Gap(8));panel.Children.Add(Box(Stack(Row((0,T("Закрепить центральный Dock",14)),(182,chord)),Gap(3),status),16));
                }
            }
            if(version>=new Version(0,4,23)){
                var keep=Toggle("Постоянно показывать центральный Dock",bar.KeepCenterVisible,value=>Send(bar with{KeepCenterVisible=value}));
                keep.ToolTip=kit.Tip("На рабочем столе и в обычных, в том числе развёрнутых, окнах. Полноэкранные игры не перекрываются.");
                var keys=Toggle("Клавиатура меню macOS",bar.MacKeyboardShortcuts,value=>Send(bar with{MacKeyboardShortcuts=value}));
                keys.IsEnabled=bar.MacMode;
                var notes=T("Ctrl + F2 — меню · Ctrl + F3 — Dock · Ctrl + F8 — статус. Только свободные сочетания.",12,kit.Secondary);
                notes.TextWrapping=TextWrapping.Wrap;
                try{
                    if(EventWaitHandle.TryOpenExisting(@"Local\GlassKit.Dock.MacMenu.Conflict",out var clash)){
                        using(clash)if(clash.WaitOne(0)){notes.Text="Некоторые сочетания уже заняты. GlassKit их не перехватывает.";notes.Foreground=kit.Warning;}
                    }
                }catch(UnauthorizedAccessException){}
                panel.Children.Add(Gap(8));panel.Children.Add(Box(Stack(keep,Gap(8),keys,Gap(3),notes),16));
            }
            if(version>=new Version(0,4,24)){
                panel.Children.Add(Gap(12));
                panel.Children.Add(CornersCard(bar.Corners??new(),plan=>Send(bar with{Corners=plan})));
            }
            panel.Children.Add(Gap(12));
        }
        Grid Scale(string title,int min,int max,int value,Action<int> change){
            var number=T(value.ToString(),14,kit.Accent,600);
            var slider=kit.Slider(title,value,x=>{
                int n=(int)Math.Round(x);
                number.Text=n.ToString();change(n);
            });
            slider.Minimum=min;slider.Maximum=max;
            return Row((190,T(title)),(0,slider),(18,Gap(1)),(35,number));
        }
        panel.Children.Add(Box(Stack(
            Scale("Высота панели",48,60,bar.Height,n=>Send(bar with{Height=n})),Gap(8),
            Scale("Размер значков",26,36,bar.Icon,n=>Send(bar with{Icon=n}))),16));
        panel.Children.Add(Gap(12));
        var level=kit.GlassDropdown(["Low","Medium","High"],bar.Intensity,n=>Send(bar with{Intensity=n}));
        level.IsEnabled=bar.Magnify;
        panel.Children.Add(Box(Stack(
            Toggle("Увеличение при наведении",bar.Magnify,v=>Send(bar with{Magnify=v})),Gap(8),
            Row((0,T("Интенсивность")),(165,level)),Gap(8),
            Toggle("Микроанимации",bar.Motion>0,v=>Send(bar with{Motion=v?100:0}))),16));
        panel.Children.Add(Gap(14));
        panel.Children.Add(Row((0,kit.Button("Вернуть настройки по умолчанию",()=>Send(new BarPlan(Mode:1)))),
            (12,Gap(1)),(0,kit.Button("Выйти и вернуть панель Windows",()=>Run(()=>Switch(dock))))));
        return panel;
    }
}
