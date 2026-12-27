using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GlassKit.Drop;
internal sealed class ShelfWindow:Window
{
    readonly ShelfProfile profile;readonly SharedLook? demo,compositionReviewLook;
    readonly Rect? compositionReviewWork;
    SharedLook Look=>demo??compositionReviewLook??SharedLook.Load();
    Rect Work=>compositionReviewWork??EdgeMonitor.Primary().Work;
    internal readonly Shelf Model=new();internal bool Remember {get;private set;}
    Kit k=null!;SharedLook? rendered;ListBox list=null!,compactList=null!;
    TextBlock count=null!,hint=null!,targetTitle=null!;Border target=null!;
    Button pin=null!,remove=null!,clear=null!,save=null!,edgeToggle=null!,edgeButton=null!,compactClear=null!,compactOpen=null!;
    readonly EdgePreference edgePreference;internal readonly EdgeTransition Edge=new();readonly DispatcherTimer edgeTimer;
    FrameworkElement fullView=null!,compactView=null!;TextBlock compactCount=null!;Border compactShell=null!;
    EdgeLineWindow? line;EdgeMonitor? edgeMonitor;bool showingEdge,hiddenByFullscreen,closed,pillPointer,started,initializing;
    internal Button LineView=>edgeButton;
    readonly IncomingCheck incoming;IDataObject? dragData,activeIncoming;string[] dragPaths=[];int dragTotal;DragDropEffects activeAllowed;bool? highlighted;
    string note="Перетаскивание добавляет ссылки, а не копии.";bool confirming,compactConfirming,compactClearFailed,dragging;Point? press; nint hwnd;
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint hwnd,int a,in int v,int size);

    internal ShelfWindow(ShelfProfile profile,SharedLook? sample,SharedLook? compositionReviewLook=null,Rect? compositionReviewWork=null)
    {
        incoming=new(()=>{if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(RevisitHover));},profile.UserItem);
        this.profile=profile;demo=sample;this.compositionReviewLook=compositionReviewLook;this.compositionReviewWork=compositionReviewWork;Remember=profile.Load(Model);
        edgePreference=new(Path.Combine(Path.GetDirectoryName(profile.FileName)!,"edge-v1.flag"));Edge.SetEnabled(edgePreference.Load());
        wheelTimer.Tick+=(_,_)=>WheelFrame();
        edgeTimer=new DispatcherTimer(DispatcherPriority.Background,Dispatcher);edgeTimer.Tick+=(_,_)=>{edgeTimer.Stop();if(Edge.Advance(Environment.TickCount64))Present();ScheduleEdge();};
        Title="Glass Drop";Width=600;Height=515;MinWidth=470;MinHeight=400;WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
        AllowDrop=true;PreviewDragOver+=DragOverShelf;PreviewDragEnter+=DragOverShelf;PreviewDragLeave+=(_,_)=>{LeaveIncoming();EdgeLeave();};PreviewDrop+=HandleDrop;
        MouseEnter+=(_,_)=>EdgeEnter();MouseLeave+=(_,_)=>EdgeLeave();
        PreviewMouseDown+=(_,_)=>Edge.ReleaseKeyboard();
        Deactivated+=(_,_)=>{CancelCompactClear();Edge.ReleaseKeyboard();if(!IsMouseOver&&line?.IsMouseOver!=true)EdgeLeave();};
        SourceInitialized+=(_,_)=>{hwnd=new WindowInteropHelper(this).Handle;HwndSource.FromHwnd(hwnd)?.AddHook(WindowMessage);Draw();SyncMonitor();};
        Loaded+=(_,_)=>{if(Edge.Enabled)PositionEdge();CheckForeground();};
        if(demo==null){SystemEvents.UserPreferenceChanged+=ThemeChanged;SystemEvents.DisplaySettingsChanged+=DisplayChanged;Activated+=(_,_)=>{if(Look!=rendered)Draw();else Refresh();};}
        Closed+=(_,_)=>{closed=true;StopWheel();incoming.Dispose();dragData=activeIncoming=null;dragPaths=[];edgeTimer.Stop();edgeMonitor?.Dispose();edgeMonitor=null;CloseLine();if(hwnd!=0)HwndSource.FromHwnd(hwnd)?.RemoveHook(WindowMessage);if(demo==null){SystemEvents.UserPreferenceChanged-=ThemeChanged;SystemEvents.DisplaySettingsChanged-=DisplayChanged;}Model.Clear();};
        PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Space or Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Delete or Key.F5){Edge.HoldKeyboard();ScheduleEdge();}
            if(e.Key==Key.Escape&&compactConfirming){CancelCompactClear();e.Handled=true;}
            else if(e.Key==Key.Escape&&confirming){confirming=false;Refresh();e.Handled=true;}
            else if(e.Key==Key.Escape&&Edge.Enabled&&Edge.Expanded){CollapseEdge();e.Handled=true;}
            else if(e.Key==Key.Delete&&ActiveList.IsKeyboardFocusWithin){RemoveSelection();e.Handled=true;}
            else if(e.Key==Key.F5){Refresh();e.Handled=true;}};
        Draw();
    }
    void ThemeChanged(object? s,UserPreferenceChangedEventArgs e)=>Dispatcher.BeginInvoke(Draw);
    void DisplayChanged(object? s,EventArgs e)=>Dispatcher.BeginInvoke(new Action(()=>{if(!closed&&Edge.Enabled){Present();CheckForeground();}}));
    nint WindowMessage(nint h,int msg,nint w,nint l,ref bool handled){
        if((msg is 0x02E0 or 0x007E)&&Edge.Enabled)
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{if(!closed){PositionEdge();CheckForeground();}}));
        return 0;
    }
    void ScheduleEdge(){
        edgeTimer.Stop();
        if(!closed&&Edge.Due is long due){edgeTimer.Interval=TimeSpan.FromMilliseconds(Math.Max(1,due-Environment.TickCount64));edgeTimer.Start();}
    }
    void EdgeEnter(){if(!dragging){Edge.Enter(Environment.TickCount64);ScheduleEdge();}}
    void EdgeLeave(){if(dragging)return;Edge.Leave(Environment.TickCount64);ScheduleEdge();}
    void CollapseEdge(){Edge.Collapse();ScheduleEdge();Present();}
    internal void Start(){
        started=true;initializing=true;
        try{if(Edge.Enabled)new WindowInteropHelper(this).EnsureHandle();else Show();}
        finally{initializing=false;}
        Present();
    }
    void SyncMonitor(){
        if(demo!=null||hwnd==0)return;
        if(!Edge.Enabled){edgeMonitor?.Dispose();edgeMonitor=null;Present();return;}
        edgeMonitor??=new(Dispatcher,CheckForeground);
        if(!edgeMonitor.Available){edgeMonitor.Dispose();edgeMonitor=null;Edge.SetEnabled(false);bool reset=edgePreference.Save(false);note="Режим края недоступен: не удалось отслеживать полноэкранные окна."+(reset?"":" Параметр не сброшен; при следующем запуске повторится попытка.");Draw();return;}
        CheckForeground();Present();
    }
    void CheckForeground(){
        if(closed||demo!=null||hwnd==0||!Edge.Enabled)return;
        if(EdgeMonitor.Fullscreen()){
            if(!hiddenByFullscreen){hiddenByFullscreen=true;Edge.Collapse();ScheduleEdge();Present();}
            else{if(IsVisible)Hide();if(line?.IsVisible==true)line.Hide();}
        }else if(hiddenByFullscreen){hiddenByFullscreen=false;Present();}
    }
    void ToggleEdge(){
        bool next=!Edge.Enabled;
        if(!edgePreference.Save(next)){note="Не удалось сохранить режим края.";Draw();return;}
        Edge.SetEnabled(next);hiddenByFullscreen=false;ScheduleEdge();note=next?"Наведите на тонкую линию справа или перетащите файл.":"Обычное окно восстановлено.";
        Draw();SyncMonitor();
    }
    // Hub/Launcher or the explicit arrow in the compact shelf opens the full regular window.
    internal void RequestOpen(){
        if(closed||Edge.Enabled&&demo==null&&EdgeMonitor.Fullscreen())return;
        if(Edge.Enabled){Edge.OpenFull();ScheduleEdge();Present();}
        if(demo!=null)return;
        if(!IsVisible)Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();list.Focus();
    }
    internal void OpenCompact(bool keyboardDriven){
        if(!Edge.Enabled||closed||demo==null&&EdgeMonitor.Fullscreen())return;
        Edge.Open(keyboardDriven);ScheduleEdge();Present();
        if(demo==null&&keyboardDriven&&IsVisible){Activate();compactList.Focus();}
    }
    void CloseLine(){if(line is {} old){line=null;old.Close();}}
    void ShowLine(Rect work){
        if(line==null){
            var next=new EdgeLineWindow();line=next;
            next.PreviewDragOver+=DragOverShelf;next.PreviewDragEnter+=DragOverShelf;
            next.PreviewDragLeave+=(_,_)=>{LeaveIncoming();EdgeLeave();};next.PreviewDrop+=HandleDrop;
            next.Closed+=(_,_)=>{if(line==next){line=null;if(!closed&&!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>{if(!closed)Close();}));}};
            next.SourceInitialized+=(_,_)=>HwndSource.FromHwnd(new WindowInteropHelper(next).Handle)?.AddHook(WindowMessage);
        }
        if(!ReferenceEquals(line.Content,edgeButton))line.Content=edgeButton;
        line.Position(work);if(!line.IsVisible)line.Show();line.Position(work);
    }
    void PositionEdge(){
        if(!Edge.Enabled||Edge.Full||hwnd==0)return;
        var work=Work;
        if(line?.IsVisible==true)line.Position(work);
        if(!Edge.Expanded)return;
        var scale=EdgeMonitor.Scale(hwnd);var position=EdgeGeometry.Place(work,scale,true,Model.Items.Count);
        if(position.IsEmpty)return;
        Width=position.Width/scale;Height=position.Height/scale;EdgeMonitor.Position(hwnd,position);
    }
    void Present(){
        if(closed)return;
        bool compact=Edge.Enabled&&!Edge.Full;
        if(!compact||!Edge.Expanded||hiddenByFullscreen){CancelCompactClear();StopWheel();}
        if(compact){
            if(!showingEdge){showingEdge=true;WindowState=WindowState.Normal;MinWidth=0;MinHeight=0;WindowStartupLocation=WindowStartupLocation.Manual;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;ShowActivated=false;}
            Content=compactView;Width=EdgeTransition.ShelfWidth;Height=EdgeTransition.ShelfHeight(Model.Items.Count);
            if(hwnd!=0){int rounding=2;DwmSetWindowAttribute(hwnd,33,rounding,4);PositionEdge();}
        }else{
            BeginAnimation(OpacityProperty,null);Opacity=1;Content=fullView;
            if(showingEdge){showingEdge=false;Topmost=false;ShowInTaskbar=true;WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;ShowActivated=true;MinWidth=470;MinHeight=400;Width=600;Height=515;
                if(hwnd!=0){int rounding=0;DwmSetWindowAttribute(hwnd,33,rounding,4);double scale=EdgeMonitor.Scale(hwnd);var work=Work;
                    if(!work.IsEmpty)EdgeMonitor.Position(hwnd,new Rect(work.X+(work.Width-600*scale)/2,work.Y+(work.Height-515*scale)/2,600*scale,515*scale));}}
        }
        if(demo!=null||!started||initializing)return;
        if(Edge.Enabled&&hiddenByFullscreen){if(IsVisible)Hide();if(line?.IsVisible==true)line.Hide();return;}
        if(!compact){
            if(!Edge.Enabled)CloseLine();else if(line?.IsVisible==true)line.Hide();
            if(!IsVisible)Show();return;
        }
        if(edgeMonitor?.Available!=true){if(IsVisible)Hide();return;}
        if(EdgeMonitor.Fullscreen()){hiddenByFullscreen=true;Edge.Collapse();ScheduleEdge();if(IsVisible)Hide();if(line?.IsVisible==true)line.Hide();return;}
        ShowLine(Work);
        if(Edge.Expanded){
            if(!IsVisible){
                // Kit.Curve stops at the end and exposes its base value. Keep the
                // native HWND opaque (DWM backdrop + WPF window opacity must not
                // leave hit-testable black content); animate only the actual view.
                BeginAnimation(OpacityProperty,null);Opacity=1;
                compactView.BeginAnimation(OpacityProperty,null);compactView.Opacity=1;
                var shift=new TranslateTransform();compactView.RenderTransform=shift;
                Show();PositionEdge();
                if(k.Motion){
                    compactView.BeginAnimation(OpacityProperty,Curve(.84,1,120));
                    shift.BeginAnimation(TranslateTransform.XProperty,Curve(6,0,120));
                }
            }else PositionEdge();
        }else if(IsVisible)Hide();
    }
    ListBox ActiveList=>ReferenceEquals(Content,compactView)?compactList:list;
    string[] Selection()=>ActiveList?.SelectedItems.Cast<ListBoxItem>().Select(i=>(string)i.Tag).ToArray()??[];
    internal void Draw(){
        if(closed)return;
        StopWheel();var selected=Selection();var look=Look;rendered=look;
        k=new(look.Theme,look.Effects,Material.Hybrid,look.Motion,style:look.Material){ToggleLabels=("включено","выключено")};
        bool glass=false;
        if(hwnd!=0){
            int dark=k.Dark?1:0,back=k.BackdropType(GlassWindowRole.Main);
            DwmSetWindowAttribute(hwnd,20,dark,4);
            glass=DwmSetWindowAttribute(hwnd,38,back,4)==0&&!k.Solid;
            if(glass&&demo==null&&HwndSource.FromHwnd(hwnd)?.CompositionTarget is {} target)target.BackgroundColor=Colors.Transparent;
        }
        Background=glass&&demo==null?Brushes.Transparent:k.Raised;FontFamily=k.Font;
        var panel=new DockPanel{Margin=new(22,16,22,14)};
        fullView=new Border{Background=demo!=null||glass?k.Shell:k.Raised,Child=panel};
        var heading=Stack(k.Label("Glass Drop",26,k.Text,600),k.Label("Временная файловая полка",13,k.Text));
        Grid header;
        if(Edge.Enabled){
            var collapse=k.Button("Свернуть к краю",CollapseEdge,"Ghost",32, k.Label("−",22,k.Text,600));collapse.Width=32;collapse.ToolTip=k.Tip("Свернуть к краю");
            header=Row((42,k.Icon("drop",28,k.Accent)),(0,heading),(-1,collapse));
        }else header=Row((42,k.Icon("drop",28,k.Accent)),(0,heading));
        header.Margin=new(0,0,0,14);
        DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        targetTitle=k.Label("",17,k.Text,600);
        target=new Border{CornerRadius=new(15),BorderThickness=new(1),Padding=new(16,12,16,12),Child=Row((32,k.Icon("link",18,k.Text)),(0,Stack(targetTitle,k.Label("Файлы и папки с локального диска",13,k.Text))))};
        DockPanel.SetDock(target,Dock.Top);panel.Children.Add(target);highlighted=null;Highlight(false);
        var foot=new StackPanel{Margin=new(0,8,0,0)};
        pin=k.Button("Закрепить",()=>{Model.Pin(Selection());Changed("Метка закрепления обновлена.");},"Ghost",32);
        remove=k.Button("Убрать с полки",RemoveSelection,"Ghost",32);
        clear=k.Button("Очистить",()=>{if(confirming){Model.Clear();Changed("Полка очищена. Файлы остались на диске.");}else{confirming=true;note="Очистить все ссылки, включая закреплённые? Нажми ещё раз. Esc — отмена.";Refresh();}},"Ghost",32);
        var actions=new WrapPanel();foreach(var b in new[]{pin,remove,clear}){b.Margin=new(0,0,4,0);actions.Children.Add(b);}foot.Children.Add(actions);
        foot.Children.Add(new Border{Height=1,Background=k.Edge,Margin=new(0,6,0,6)});
        save=k.Button("Запоминать пути",ToggleRemember,"Ghost",32);save.ToolTip=k.Tip("По желанию: сохранять только пути, порядок и отметки в локальном профиле этого пользователя.");
        foot.Children.Add(Row((0,k.Label("Хранение путей",13,k.Text)),(-1,save)));
        edgeToggle=k.GlassToggle("Край экрана:",Edge.Enabled,_=>ToggleEdge());edgeToggle.Width=44;edgeToggle.ToolTip=k.Tip("Тонкая линия справа раскрывает небольшой список при наведении или перетаскивании. Не появляется поверх полноэкранных приложений.");
        foot.Children.Add(Row((0,k.Label("Компактная полка у края экрана",13,k.Text)),(-1,edgeToggle)));
        hint=k.Label("",13,k.Text);hint.TextWrapping=TextWrapping.Wrap;hint.TextTrimming=TextTrimming.None;hint.Margin=new(0,2,0,0);
        AutomationProperties.SetLiveSetting(hint,System.Windows.Automation.AutomationLiveSetting.Polite);
        foot.Children.Add(hint);DockPanel.SetDock(foot,Dock.Bottom);panel.Children.Add(foot);
        count=k.Label("",13,k.Text,600);count.Margin=new(2,12,0,6);DockPanel.SetDock(count,Dock.Top);panel.Children.Add(count);
        rows.Clear();list=MakeList(false);panel.Children.Add(list);
        compactList=MakeList(true);
        var small=new DockPanel();
        compactCount=k.Label("",12,k.Text,600);
        AutomationProperties.SetLiveSetting(compactCount,AutomationLiveSetting.Polite);
        compactClear=k.Button("Очистить полку",ToggleCompactClear,"Icon",28);compactClear.Width=28;
        compactOpen=k.Button("Открыть полную полку",OpenOrConfirmCompact,"Icon",28);compactOpen.Width=30;
        var smallHeader=Row((24,k.Icon("drop",16,k.Accent)),(0,compactCount),(-1,compactClear),(-1,compactOpen));
        smallHeader.Height=30;smallHeader.Margin=new(4,0,2,2);
        DockPanel.SetDock(smallHeader,Dock.Top);small.Children.Add(smallHeader);
        small.Children.Add(compactList);
        compactShell=new Border{CornerRadius=new(15),BorderThickness=new(1),BorderBrush=k.Edge,Background=k.Shell,Padding=new(6),Child=small};
        compactView=compactShell;
        pillPointer=false;edgeButton=EdgeLineWindow.View(k.Accent,()=>{bool keyboard=!pillPointer;pillPointer=false;OpenCompact(keyboard);},Model.Items.Count);
        edgeButton.MouseEnter+=(_,_)=>EdgeEnter();edgeButton.MouseLeave+=(_,_)=>EdgeLeave();
        edgeButton.PreviewMouseLeftButtonDown+=(_,_)=>pillPointer=true;
        edgeButton.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Space)pillPointer=false;};
        Refresh(selected);Present();
    }
    ListBox MakeList(bool compact){
        var result=new ListBox{SelectionMode=SelectionMode.Extended,Background=compact?Brushes.Transparent:k.CardFill,Foreground=k.Text,
            BorderThickness=new(k.Contrast?1:0),BorderBrush=k.Edge,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new(compact?0:4),MinHeight=25};
        result.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        result.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,compact?ScrollBarVisibility.Hidden:ScrollBarVisibility.Auto);
        ScrollViewer.SetCanContentScroll(result,true);VirtualizingPanel.SetScrollUnit(result,ScrollUnit.Pixel);
        result.PreviewMouseWheel+=(_,e)=>Wheel(result,e);
        if(!k.Contrast){result.Resources[SystemColors.HighlightBrushKey]=k.Selection;result.Resources[SystemColors.InactiveSelectionHighlightBrushKey]=k.Selection;}
        AutomationProperties.SetName(result,compact?"Компактный список файлов":"Ссылки на файлы и папки");
        if(!compact)result.SelectionChanged+=(_,_)=>{if(!reconciling)EnableActions();};
        result.PreviewMouseLeftButtonDown+=(_,e)=>{
            var item=ItemsControl.ContainerFromElement(result,e.OriginalSource as DependencyObject) as ListBoxItem;
            press=item!=null?e.GetPosition(result):null;
            if(item?.IsSelected==true&&result.SelectedItems.Count>1&&Keyboard.Modifiers==ModifierKeys.None){result.Focus();e.Handled=true;}
        };
        result.PreviewMouseLeftButtonUp+=(_,_)=>press=null;result.MouseMove+=StartDrag;return result;
    }
    readonly DispatcherTimer wheelTimer=new(){Interval=TimeSpan.FromMilliseconds(16)};
    ScrollViewer? wheelView;double wheelFrom,wheelTo;long wheelStart;
    void StopWheel(){wheelTimer.Stop();wheelView=null;}
    static ScrollViewer? ScrollOf(DependencyObject node){if(node is ScrollViewer viewer)return viewer;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)if(ScrollOf(VisualTreeHelper.GetChild(node,i)) is {} found)return found;return null;}
    void Wheel(ListBox box,MouseWheelEventArgs e){
        if(e.Handled||e.Delta==0||ScrollOf(box) is not {} viewer||viewer.ScrollableHeight<=0)return;
        int lines=SystemParameters.WheelScrollLines;if(lines==0)return;
        double pixels=lines<0?viewer.ViewportHeight:Math.Max(1,lines)*30;
        var current=viewer.VerticalOffset;double target=Math.Clamp((ReferenceEquals(wheelView,viewer)?wheelTo:current)-e.Delta*pixels/120d,0,viewer.ScrollableHeight);
        e.Handled=true;
        if(!k.Motion){StopWheel();viewer.ScrollToVerticalOffset(target);return;}
        wheelView=viewer;wheelFrom=current;wheelTo=target;wheelStart=Environment.TickCount64;wheelTimer.Start();
    }
    void WheelFrame(){
        if(wheelView is not {} viewer){StopWheel();return;}
        double t=Math.Clamp((Environment.TickCount64-wheelStart)/120d,0,1);
        viewer.ScrollToVerticalOffset(Math.Clamp(wheelFrom+(wheelTo-wheelFrom)*(1-Math.Pow(1-t,3)),0,viewer.ScrollableHeight));
        if(t>=1)StopWheel();
    }
    void Highlight(bool over){
        if(highlighted==over)return;highlighted=over;
        target.Background=over?k.Selection:k.ContentPlate;target.BorderBrush=over?k.Accent:k.Edge;
        targetTitle.Text=over?"Отпустите, чтобы добавить":"Перетащите сюда файлы";
        if(compactShell!=null){if(over)CancelCompactClear();compactShell.BorderBrush=over?k.Accent:k.Edge;compactCount.Text=over?"Отпустите файл":CompactHeading();}
    }
    IncomingBatch Batch(IDataObject data,bool fresh){
        if(fresh||!ReferenceEquals(data,dragData)){
            var raw=Shelf.Paths(data);dragTotal=raw.Length;dragPaths=raw.Take(Shelf.Limit*2).ToArray();dragData=data;
        }
        return new(dragPaths,dragTotal,Model.Items.Select(i=>i.Path).ToArray());
    }
    internal bool EligibleEdgeDrop(IDataObject data,DragDropEffects allowed)=>Shelf.Effect(allowed)==DragDropEffects.Copy&&
        Model.Items.Count<Shelf.Limit&&incoming.Hover(Batch(data,false),demo!=null||compositionReviewLook!=null);
    internal DragDropEffects HoverEffect(IDataObject data,DragDropEffects allowed)=>!dragging&&EligibleEdgeDrop(data,allowed)?DragDropEffects.Copy:DragDropEffects.None;
    internal bool TryExpandForDrop(IDataObject data,DragDropEffects allowed){
        if(!Edge.Enabled||Edge.Expanded||HoverEffect(data,allowed)!=DragDropEffects.Copy)return false;
        Edge.OpenByDrag();ScheduleEdge();Present();return true;
    }
    DragDropEffects PreviewIncoming(IDataObject data,DragDropEffects allowed){
        var effect=HoverEffect(data,allowed);
        if(Edge.Enabled&&!Edge.Expanded&&effect==DragDropEffects.Copy){Edge.OpenByDrag();ScheduleEdge();Present();}
        if(Edge.Enabled){Edge.Cancel();ScheduleEdge();}
        Highlight(effect==DragDropEffects.Copy);return effect;
    }
    void RevisitHover(){
        if(!closed&&activeIncoming is {} data&&!hiddenByFullscreen&&!dragging)
            PreviewIncoming(data,activeAllowed);
    }
    void LeaveIncoming(){activeIncoming=dragData=null;dragPaths=[];Highlight(false);}
    void DragOverShelf(object sender,DragEventArgs e){
        activeIncoming=e.Data;activeAllowed=e.AllowedEffects;
        e.Effects=PreviewIncoming(e.Data,e.AllowedEffects);e.Handled=true;
    }
    void HandleDrop(object sender,DragEventArgs e){
        LeaveIncoming();e.Handled=true;e.Effects=CompleteIncoming(e.Data,e.AllowedEffects);
    }
    internal DragDropEffects CompleteIncoming(IDataObject data,DragDropEffects allowed){
        var effect=dragging?DragDropEffects.None:Receive(data,allowed);
        if(Edge.FinishDrop(effect==DragDropEffects.Copy)){ScheduleEdge();Present();}
        return effect;
    }
    internal DragDropEffects Receive(IDataObject data,DragDropEffects allowed){
        if(Shelf.Effect(allowed)==DragDropEffects.None){note="Исходная программа предлагает только перенос. Файлы не добавлены.";Refresh();return DragDropEffects.None;}
        var current=Batch(data,true);var checkedPaths=incoming.Drop(current);dragData=null;dragPaths=[];
        if(checkedPaths==null){Changed("Не удалось быстро проверить пути. Повторите перетаскивание меньшей группы файлов.",dirty:false);return DragDropEffects.None;}
        int added=0;var seen=Model.Items.Select(e=>e.Path).ToHashSet(Shelf.Match);
        foreach(var path in checkedPaths)if(Model.Items.Count<Shelf.Limit&&profile.UserItem(path)&&seen.Add(path)){Model.Items.Add(new(path));added++;}
        Changed(added>0?$"Добавлено: {added}. Пропущено: {current.Total-added}.":$"Новых ссылок нет. Повторы, недоступные и нелокальные пути пропускаются (лимит {Shelf.Limit}).",added!=0);
        return added>0?DragDropEffects.Copy:DragDropEffects.None;
    }
    internal DataObject? SelectedPayload(ListBox origin)=>ReferenceEquals(origin,list)||ReferenceEquals(origin,compactList)?
        Model.Outgoing(origin.SelectedItems.Cast<ListBoxItem>().Select(i=>(string)i.Tag)):null;
    void StartDrag(object sender,MouseEventArgs e){
        if(dragging||sender is not ListBox origin||e.LeftButton!=MouseButtonState.Pressed||press is not {} start)return;
        var now=e.GetPosition(origin);if(Math.Abs(now.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        press=null;
        if(SelectedPayload(origin) is not {} payload){note="Нет доступных файлов для передачи.";Refresh();return;}
        dragging=true;Edge.ReleaseKeyboard();Edge.Cancel();ScheduleEdge();
        try{var effect=DragDrop.DoDragDrop(origin,payload,DragDropEffects.Copy);note=effect==DragDropEffects.Copy?"Пути переданы. Полка не перемещала оригиналы.":"Перетаскивание отменено.";}
        catch(COMException){note="Целевое окно не приняло файлы. Уровни прав приложений могут различаться.";}
        finally{dragging=false;Highlight(false);Refresh();if(!IsMouseOver)EdgeLeave();}
    }
    void Changed(string message,bool dirty=true){confirming=false;compactConfirming=compactClearFailed=false;note=message;if(dirty&&Remember&&!profile.Save(Model))note+=" Не удалось обновить сохранённую полку.";Refresh();}
    void ToggleRemember(){
        if(Remember){if(profile.Forget()){Remember=false;note="Сохранённые пути удалены. Эта полка теперь только в памяти.";}else note="Не удалось стереть профиль. Сохранение не выключено.";}
        else if(profile.Save(Model)){Remember=true;note="После закрытия сохранятся только пути и закрепления, не файлы.";}else note="Не удалось сохранить пути.";
        confirming=false;Refresh();
    }
    void RemoveSelection(){var files=Selection();Model.Remove(files);Changed($"Убрано ссылок: {files.Length}. Оригиналы не изменены.");}
    void EnableActions(){
        var selection=list.SelectedItems.Cast<ListBoxItem>().Select(i=>(string)i.Tag).ToHashSet(Shelf.Match);bool any=selection.Count!=0;
        pin.IsEnabled=remove.IsEnabled=any;string caption=any&&Model.Items.Where(e=>selection.Contains(e.Path)).All(e=>e.Pinned)?"Открепить":"Закрепить";
        CaptionIfChanged(pin,caption);clear.IsEnabled=Model.Items.Count!=0;
    }
    void Caption(Button b,string text){b.Content=k.Label(text,13,k.Text,500);AutomationProperties.SetName(b,text);}
    string CompactHeading()=>compactConfirming?"Все, включая ★?":compactClearFailed?"Ошибка очистки":Model.Items.Count==0?"Перетащите файлы":$"Glass Drop · {Model.Items.Count}";
    Viewbox ClearIcon(){
        var path=new System.Windows.Shapes.Path{Data=Geometry.Parse("M3 6H21 M9 6V3H15V6 M6 6L7 21H17L18 6 M10 10V17 M14 10V17"),
            Stroke=k.Text,StrokeThickness=1.9,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        return new Viewbox{Width=15,Height=15,Child=new Canvas{Width=24,Height=24,Children={path}}};
    }
    void UpdateCompactHeader(){
        if(compactClear==null||compactOpen==null)return;
        compactCount.Text=CompactHeading();
        compactCount.ToolTip=compactConfirming?k.Tip("Будут убраны все ссылки, включая закреплённые. Оригиналы останутся на диске."):
            compactClearFailed?k.Tip(note):null;
        compactClear.IsEnabled=Model.Items.Count!=0;
        compactClear.Content=compactConfirming?k.Icon("close",15,k.Text):ClearIcon();
        AutomationProperties.SetName(compactClear,compactConfirming?"Отменить очистку":"Очистить полку");
        compactClear.ToolTip=k.Tip(compactConfirming?"Отмена (Esc)":"Очистить полку");
        AutomationProperties.SetHelpText(compactClear,compactConfirming?"Оставить все ссылки":"Только ссылки; оригинальные файлы не удаляются.");
        compactOpen.Content=compactConfirming?k.Icon("check",16,k.Accent):k.Label("↗",17,k.Accent,600);
        AutomationProperties.SetName(compactOpen,compactConfirming?"Подтвердить очистку всех ссылок":"Открыть полную полку");
        compactOpen.ToolTip=k.Tip(compactConfirming?"Убрать все ссылки, включая закреплённые. Файлы останутся на диске.":"Открыть полную полку и настройки");
        AutomationProperties.SetHelpText(compactOpen,compactConfirming?"Подтвердить удаление ссылок, в том числе закреплённых; файлы не изменяются.":"Открыть полное окно и настройки.");
    }
    void ToggleCompactClear(){
        if(!Edge.Enabled||Edge.Full||!Edge.Expanded||Model.Items.Count==0)return;
        compactConfirming=!compactConfirming;compactClearFailed=false;UpdateCompactHeader();
    }
    void CancelCompactClear(){
        if(!compactConfirming)return;compactConfirming=false;UpdateCompactHeader();
    }
    void OpenOrConfirmCompact(){
        if(!compactConfirming){RequestOpen();return;}
        if(!Edge.Enabled||Edge.Full||!Edge.Expanded||Model.Items.Count==0){CancelCompactClear();return;}
        // If a persistent shelf cannot be saved, keep the current references in
        // memory as well, so restart cannot silently bring back a cleared list.
        if(Remember&&!profile.Save(new Shelf())){
            compactConfirming=false;compactClearFailed=true;note="Не удалось обновить сохранённую полку. Ссылки не удалены.";Refresh();return;
        }
        Model.Clear();Changed("Полка очищена. Файлы остались на диске.",dirty:false);Present();
    }
    sealed record RowPair(ListBoxItem Full,ListBoxItem Compact,Entry Entry,ShelfState State);
    readonly Dictionary<string,RowPair> rows=new(Shelf.Match);
    readonly Dictionary<string,ShelfState> metadata=new(Shelf.Match);
    bool reconciling,metadataRunning,metadataAgain;
    void CaptionIfChanged(Button button,string title){
        if(AutomationProperties.GetName(button)!=title)Caption(button,title);
    }
    void ReadMetadata(){
        if(demo!=null||compositionReviewLook!=null){ // deterministic off-screen review, fixture files only
            metadata.Clear();foreach(var entry in Model.Items)metadata[entry.Path]=Shelf.Status(entry.Path);
            return;
        }
        if(metadataRunning){metadataAgain=true;return;}
        var paths=Model.Items.Select(e=>e.Path).ToArray();
        if(paths.Length==0){metadata.Clear();return;}
        metadataRunning=true;
        _=Task.Run(()=>paths.ToDictionary(x=>x,Shelf.Status,Shelf.Match)).ContinueWith(task=>{
            if(Dispatcher.HasShutdownStarted)return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                metadataRunning=false;if(closed)return;
                if(task.IsCompletedSuccessfully&&paths.SequenceEqual(Model.Items.Select(e=>e.Path),Shelf.Match)){
                    metadata.Clear();foreach(var item in task.Result)metadata.Add(item.Key,item.Value);
                    SyncRows();
                }
                if(metadataAgain){metadataAgain=false;ReadMetadata();}
            }));
        },TaskScheduler.Default);
    }
    void StyleRow(RowPair pair,Entry entry,ShelfState state){
        string name=Path.GetFileName(entry.Path);if(name.Length==0)name=entry.Path;
        string kind=state switch{ShelfState.File=>"Файл",ShelfState.Folder=>"Папка",ShelfState.Missing=>"Не найден",ShelfState.Checking=>"Проверяется",_=>"Недоступен"};
        string icon=state==ShelfState.Folder?"folder":Shelf.Available(state)||state==ShelfState.Checking?"file":"alert";
        var end=k.Label((entry.Pinned?"★  ":"")+kind,12,Shelf.Available(state)||state==ShelfState.Checking?k.Text:k.Warning,550);
        string parent=Path.GetDirectoryName(entry.Path)??entry.Path;var leaf=Path.GetFileName(parent);
        string location=leaf.Length==0?parent:"…"+Path.DirectorySeparatorChar+leaf;
        pair.Full.Content=Row((28,k.Icon(icon,16,k.Text)),(0,Stack(k.Label(name,15,k.Text,550),k.Label(location,12,k.Text))),(-1,end));
        var compactName=k.Label(name,13,k.Text,500);compactName.TextTrimming=TextTrimming.CharacterEllipsis;
        pair.Compact.Content=Row((22,k.Icon(icon,15,Shelf.Available(state)||state==ShelfState.Checking?k.Text:k.Warning)),(0,compactName),(-1,k.Label(entry.Pinned?"★":"",11,k.Accent)));
        var accessible=name+", "+kind+(entry.Pinned?", закреплено":"");
        AutomationProperties.SetName(pair.Full,accessible);AutomationProperties.SetName(pair.Compact,accessible);
    }
    void SyncRows(string[]? desired=null){
        if(closed)return;
        var selected=(desired??Selection()).ToHashSet(Shelf.Match);
        var wanted=Model.Items.Select(entry=>entry.Path).ToHashSet(Shelf.Match);
        reconciling=true;
        try{
            foreach(var key in rows.Keys.Where(key=>!wanted.Contains(key)).ToArray()){
                var pair=rows[key];list.Items.Remove(pair.Full);compactList.Items.Remove(pair.Compact);rows.Remove(key);metadata.Remove(key);
            }
            int position=0;
            foreach(var entry in Model.Items){
                ShelfState state=metadata.TryGetValue(entry.Path,out var observed)?observed:ShelfState.Checking;
                if(!rows.TryGetValue(entry.Path,out var pair)){
                    pair=new(new ListBoxItem{Tag=entry.Path,Padding=new(6,5,8,5),ToolTip=entry.Path,HorizontalContentAlignment=HorizontalAlignment.Stretch},
                        new ListBoxItem{Tag=entry.Path,Height=30,Padding=new(4,2,4,2),ToolTip=entry.Path,HorizontalContentAlignment=HorizontalAlignment.Stretch},entry,state);
                    StyleRow(pair,entry,state);rows.Add(entry.Path,pair);
                    list.Items.Insert(position,pair.Full);compactList.Items.Insert(position,pair.Compact);
                }else if(pair.Entry!=entry||pair.State!=state){
                    StyleRow(pair,entry,state);rows[entry.Path]=pair with{Entry=entry,State=state};
                }
                // Natural shelf order: Add appends, Remove preserves order, Pin never reorders.
                pair.Full.IsSelected=selected.Contains(entry.Path);pair.Compact.IsSelected=pair.Full.IsSelected;
                position++;
            }
        }finally{reconciling=false;}
        EnableActions();
    }
    internal void Refresh(string[]? desired=null){
        ReadMetadata();SyncRows(desired);
        count.Text=$"Ссылки · {Model.Items.Count}";UpdateCompactHeader();
        AutomationProperties.SetHelpText(edgeButton,$"Glass Drop. Ссылки: {Model.Items.Count}. Наведите для раскрытия.");
        hint.Text=note;CaptionIfChanged(clear,confirming?"Подтвердить очистку":"Очистить");
        CaptionIfChanged(save,Remember?"Запоминать: включено":"Запоминать: выключено");
    }
}
