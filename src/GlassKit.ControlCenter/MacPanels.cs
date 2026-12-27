using System.Windows.Automation;
using System.Windows.Threading;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // One surface, restrained content plates; compact connection and quick-action
    // columns follow user order. Everything else is full-width.
    StackPanel AppendMacHome(StackPanel body,Dictionary<string,UIElement> parts){
        var runs=GroupBlocks(options.Order.Where(parts.ContainsKey));
        body.Children.Add(Gap(6));
        bool Compact(string[] run)=>run[0] is "network" or "bluetooth" or "quiet" or "night";
        Border Plate(UIElement child,bool compact)=>new(){
            Background=PanelPlate,CornerRadius=new(compact?16:14),
            BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0),
            Padding=compact?new(5,3,5,3):new(10,5,10,5),Child=child};
        UIElement Build(string[] run){
            var stack=Stack();
            for(int i=0;i<run.Length;i++){
                if(i>0)stack.Children.Add(Gap(2));
                stack.Children.Add(parts[run[i]]);
            }
            return Plate(stack,Compact(run));
        }
        bool first=true;for(int i=0;i<runs.Length;i++){
            UIElement item=Build(runs[i]);
            // Grouping never reorders or resurfaces hidden controls. Narrow
            // widths intentionally remain one column rather than clipping labels.
            if(Width>=382&&Compact(runs[i])&&i+1<runs.Length&&Compact(runs[i+1])){
                var pair=Row((0,item),(8,Gap(1)),(0,Build(runs[++i])));
                AutomationProperties.SetName(pair,"Связь и быстрые действия");item=pair;
            }
            if(!first)body.Children.Add(Gap(6));first=false;
            body.Children.Add(item);
        }
        if(parts.Count==0)body.Children.Add(Entry("\uE713","Настроить блоки",Settings));
        return body;
    }

    bool macShelfSession;
    ScrollViewer? macShelfScroll;
    Border? macWidgetHost;
    double macShelfOffset;
    sealed record MacFocus(string Id,string Name);
    MacFocus? macShelfPendingFocus;
    Button MacFocusId(Button button,string stableId){
        if(MacShelf)AutomationProperties.SetAutomationId(button,stableId);
        return button;
    }
    static bool FocusMatches(Control item,MacFocus focus)=>focus.Id.Length>0?
        AutomationProperties.GetAutomationId(item)==focus.Id:
        AutomationProperties.GetName(item)==focus.Name;
    static MacFocus? GetMacFocus(Control control,IEnumerable<Control> controls){
        var focus=new MacFocus(AutomationProperties.GetAutomationId(control),AutomationProperties.GetName(control));
        // Automation names can repeat (e.g. "Закрыть уведомление"). Never
        // guess which destructive action meant the same thing after a refresh.
        if(focus.Id.Length==0&&focus.Name.Length==0)return null;
        return controls.Count(c=>FocusMatches(c,focus))==1?focus:null;
    }
    static Control? FindMacFocus(IEnumerable<Control> controls,MacFocus focus){
        var matches=controls.Where(c=>FocusMatches(c,focus)).Take(2).ToArray();
        return matches is [var match]&&match.IsEnabled&&match.IsVisible&&match.Focusable?match:null;
    }
    static Control? MacEditorEntry(IEnumerable<Control> controls){
        var enabled=controls.Where(c=>c is Button&&c.IsEnabled&&c.IsVisible&&c.Focusable).ToArray();
        return enabled.FirstOrDefault(c=>AutomationProperties.GetName(c)=="Готово")??
            enabled.FirstOrDefault(c=>AutomationProperties.GetName(c)=="Назад")??enabled.FirstOrDefault();
    }
    void FocusMacEditorEntry(){
        if(reviewMode||!opened||!IsActive)return;
        frame.UpdateLayout();MacEditorEntry(Children<Control>(frame))?.Focus();
    }
    MacFocus? CaptureMacShelfFocus(){
        if(reviewMode||!opened||!IsActive||!frame.IsKeyboardFocusWithin)return null;
        return Keyboard.FocusedElement is Control control?GetMacFocus(control,Children<Control>(frame)):null;
    }
    bool MacShelf=>macShelfSession&&inNotifications;
    void StartMacShelfWidgets(){
        macShelfOffset=0;macShelfScroll=null;macWidgetHost=null;macShelfPendingFocus=null;
        PrepareWidgetsSession();
        StartSampling();
    }
    void StopMacShelfWidgets(){
        StopWidgets();macShelfScroll=null;macWidgetHost=null;macShelfOffset=0;macShelfPendingFocus=null;
        editing=false;detail="";
    }
    StackPanel MacWidgetSection(){
        bindings.Clear();weatherSlot=null;
        var panel=Stack(Row((0,kit.Label("Виджеты",16,kit.Text,600)),(-1,
            kit.Button("Настроить виджеты",()=>{RememberControl();editing=true;detail="";StopSampling();DrawWidgets();FocusMacEditorEntry();},"Ghost",36,
                kit.Label("Изменить",12,PanelTextLink,550)))));
        if(widgetError!="")panel.Children.Add(kit.Label(widgetError,12,kit.Error));
        if(!layout.Enabled)panel.Children.Add(Entry("\uE713","Включить виджеты в Hub",WidgetSettings));
        else AppendWidgetTiles(panel);
        return panel;
    }
    bool UpdateMacWidgets(){
        if(macWidgetHost==null||macShelfScroll==null||!ReferenceEquals(frame.Child,macShelfScroll))return false;
        var focus=macWidgetHost.IsKeyboardFocusWithin?CaptureMacShelfFocus():null;
        macWidgetHost.Child=MacWidgetSection();
        if(focus!=null&&!reviewMode&&opened&&IsActive){
            frame.UpdateLayout();
            if(!frame.IsKeyboardFocusWithin)FindMacFocus(Children<Control>(frame),focus)?.Focus();
        }
        return true;
    }
    void MountMacShelf(StackPanel body){
        // Keep a pending key through adjacent refreshes if the first replacement
        // hasn't yet realised controls. The epoch/active-window guards below
        // prevent restoring focus after closing or changing to another view.
        if(frame.IsKeyboardFocusWithin)macShelfPendingFocus=CaptureMacShelfFocus();
        int session=epoch;
        if(macShelfScroll!=null&&ReferenceEquals(frame.Child,macShelfScroll))
            macShelfOffset=macShelfScroll.VerticalOffset;
        var scroller=kit.ScrollChrome(new ScrollViewer{
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            PanningMode=PanningMode.VerticalOnly,Content=body,
            Focusable=false});
        macShelfScroll=scroller;frame.Child=scroller;
        // Notification stream is still virtualised. At its edge, pass wheel
        // motion to the whole shelf so widgets remain reachable.
        scroller.AddHandler(UIElement.PreviewMouseWheelEvent,new MouseWheelEventHandler((_,e)=>{
            if(!ReferenceEquals(macShelfScroll,scroller)||e.OriginalSource is not DependencyObject origin)return;
            DependencyObject? current=origin;
            while(current!=null&&current!=scroller){
                if(current is ScrollViewer nested){
                    if((e.Delta<0&&nested.VerticalOffset>=nested.ScrollableHeight-1)||(e.Delta>0&&nested.VerticalOffset<1)){
                        scroller.ScrollToVerticalOffset(scroller.VerticalOffset-e.Delta/2d);e.Handled=true;
                    }
                    break;
                }
                current=current is Visual or System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current);
            }
        }),true);
        scroller.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(!ReferenceEquals(macShelfScroll,scroller)||!ReferenceEquals(frame.Child,scroller))return;
            scroller.ScrollToVerticalOffset(Math.Clamp(macShelfOffset,0,scroller.ScrollableHeight));
            // Scroll restoration can realise virtualised notification rows on
            // the next layout. Restore the unique, still-present action only.
            scroller.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
                if(session!=epoch||!ReferenceEquals(macShelfScroll,scroller)||!ReferenceEquals(frame.Child,scroller))return;
                var focus=macShelfPendingFocus;macShelfPendingFocus=null;
                if(focus==null||reviewMode||!opened||!IsActive||frame.IsKeyboardFocusWithin)return;
                frame.UpdateLayout();
                if(!frame.IsKeyboardFocusWithin)FindMacFocus(Children<Control>(frame),focus)?.Focus();
            }));
        }));
    }
    void DrawMacWidgetPage(bool transition=true){
        if(macShelfScroll!=null&&ReferenceEquals(frame.Child,macShelfScroll))
            macShelfOffset=macShelfScroll.VerticalOffset;
        macShelfPendingFocus=null;frame.Child=viewport;targetHeight=0;
        Fit(BuildWidgetBody(),transition&&!firstFramePending);
    }
    bool BackMacShelf(){
        if(!MacShelf||(!editing&&detail==""))return false;
        bool wasEditing=editing;editing=false;detail="";
        DrawInbox();if(wasEditing&&!reviewMode)StartSampling();
        FocusControl(parentControl??"Настроить виджеты");parentControl=null;
        return true;
    }
}
