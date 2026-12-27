using GlassKit.Design;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace GlassKit.Workspace;

/// <summary>Explicit normal-window overview. It never saves profiles, takes a screenshot, or changes the desktop.</summary>
internal sealed class OverviewWindow:Window
{
    readonly Windows windows;
    readonly Kit kit;
    readonly Live? original;
    readonly nint originalHandle;
    readonly Screen? originalScreen;
    readonly IOverviewThumbnailApi native;
    readonly OverviewIcons? icons;
    readonly OverviewFixtureServices? fixture;
    readonly Func<Live,bool> focusWindow;
    readonly Func<nint> foreground;
    readonly UniformGrid grid;
    readonly ScrollViewer scroll;
    readonly TextBlock status,count;
    readonly CheckBox previews;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly List<Card> cards=[];
    readonly List<Live> entries=[];
    bool activated,closing,queued,selecting;
    int epoch,displayedCount,selectionGeneration;
    volatile bool fixtureBackgroundCompletion;
    bool fixtureDispatcherCompletion;
    nint handle;

    sealed class Card(Live window,OverviewPresentation.CardFace face,OverviewThumbnail relation)
    {
        internal readonly Live Window=window;
        internal readonly OverviewPresentation.CardFace Face=face;
        internal Button Button=>Face.Button;
        internal Border Preview=>Face.Preview;
        internal readonly OverviewThumbnail Relation=relation;
        internal readonly OverviewPressGate Press=new();
    }

    internal static int Run()
    {
        nint previous=Windows.GetForegroundWindow();
        if(Windows.FullscreenForOverview(previous))return 3;
        using var one=new SingleInstance("overview");
        if(!one.First)return 0;
        using var windows=new Windows();
        var app=Program.App();
        var look=SharedLook.Load();
        // Intentional static MVP; no preview zoom or geometry animation, including reduced-motion/Eco.
        var kit=new Kit(look.Theme,look.Effects,Material.Hybrid,false,style:look.Material);
        var win=new OverviewWindow(windows,kit,previous);
        var signal=one.Listen(()=>{
            if(!win.Dispatcher.HasShutdownStarted)win.Dispatcher.BeginInvoke(()=>{
                if(win.IsActive&&!win.closing)win.Refresh();
            });
        });
        win.Closed+=(_,_)=>app.Shutdown();
        try{return app.Run(win);}
        finally{signal.Unregister(null);win.Release();win.icons?.Dispose();}
    }

    OverviewWindow(Windows windows,Kit kit,nint previous,OverviewFixtureServices? fixture=null)
    {
        if(fixture!=null&&!windows.FixtureOnly)throw new InvalidOperationException("Overview fixture requires an explicit HWND allowlist.");
        this.windows=windows;this.kit=kit;this.fixture=fixture;originalHandle=previous;
        native=fixture?.Thumbnails??new OverviewNative();icons=fixture==null?new OverviewIcons(windows,Dispatcher):null;
        focusWindow=fixture!=null?fixture.Focus:windows.Focus;
        foreground=fixture!=null?fixture.Foreground:Windows.GetForegroundWindow;
        original=windows.Read(previous);originalScreen=Windows.ScreenFor(previous);
        Title=fixture==null?"Glass Overview":"Glass Overview · TEST FIXTURE";ShowInTaskbar=false;WindowStartupLocation=WindowStartupLocation.Manual;
        if(fixture!=null)ShowActivated=false;
        Width=1200;Height=740;MinWidth=400;MinHeight=300;UseLayoutRounding=true;
        FontFamily=kit.Font;Background=kit.Raised;Foreground=kit.Text;

        var frame=OverviewPresentation.Build(kit,()=>Refresh(),()=>Dismiss(true));
        Content=frame.Root;grid=frame.Grid;scroll=frame.Scroll;status=frame.Status;count=frame.Count;previews=frame.Previews;
        previews.Checked+=(_,_)=>QueuePreviews();
        previews.Unchecked+=(_,_)=>Release();
        scroll.SizeChanged+=(_,_)=>ArrangeCards();
        scroll.ScrollChanged+=(_,e)=>{if(e.VerticalChange!=0||e.HorizontalChange!=0)epoch++;ArrangeCards();};

        SourceInitialized+=(_,_)=>{
            handle=new WindowInteropHelper(this).Handle;
            if(fixture==null)OverviewNative.Center(handle,originalHandle,originalScreen);
            if(HwndSource.FromHwnd(handle) is {} source)source.AddHook(Message);
        };
        Loaded+=(_,_)=>Refresh();
        Activated+=(_,_)=>{if(fixture==null){activated=true;timer.Start();}QueuePreviews();};
        Deactivated+=(_,_)=>{if(fixture==null&&activated&&!closing)Dismiss(false);};
        Closing+=(_,_)=>{closing=true;InvalidateSelection();timer.Stop();Release();icons?.Dispose();};
        timer.Tick+=(_,_)=>Refresh();
        PreviewKeyDown+=OnKey;
    }

    nint Message(nint hwnd,int message,nint w,nint l,ref bool handled)
    {
        if(message is 0x02e0 or 0x0005) // WM_DPICHANGED or WM_SIZE
        {
            epoch++;QueuePreviews();
        }
        return 0;
    }

    void ArrangeCards()
    {
        double available=scroll.ViewportWidth>0?scroll.ViewportWidth:scroll.ActualWidth;
        if(OverviewPresentation.ApplyMetrics(grid,cards.Select(c=>c.Face),OverviewPolicy.Metrics(available,cards.Count)))epoch++;
        QueuePreviews();
    }

    void Refresh()
    {
        if(closing||selecting||(fixture==null&&entries.Count>0&&Mouse.LeftButton==MouseButtonState.Pressed))return;
        var all=windows.List();
        var now=all.Take(OverviewPolicy.MaxWindows).ToList();
        bool changed=entries.Count!=now.Count||entries.Zip(now).Any(x=>
            !Windows.Same(x.First,x.Second)||x.First.Caption!=x.Second.Caption||x.First.Layout.State!=x.Second.Layout.State);
        displayedCount=now.Count;
        count.Text=all.Count>displayedCount?$"Показано {displayedCount} из {all.Count}":$"Окон: {displayedCount}";
        if(!changed&&grid.Children.Count>0){QueuePreviews();return;}
        var current=cards.FirstOrDefault(c=>c.Button.IsKeyboardFocusWithin)?.Window;
        bool first=grid.Children.Count==0;
        Release();icons?.ResetWaiting();cards.Clear();entries.Clear();entries.AddRange(now);grid.Children.Clear();epoch++;
        foreach(var window in now)AddCard(window);
        if(cards.Count==0)
        {
            grid.Children.Add(kit.Label("Нет доступных окон на этом рабочем столе.",14,kit.Secondary));
            status.Text="Перейдите в нужное окно Windows и откройте обзор снова.";
        }
        else
        {
            status.Text="Выберите окно. Стрелки • Enter • Esc";
            var target=current is not null?cards.FirstOrDefault(c=>Windows.Same(current,c.Window)):null;
            if(target!=null||first&&IsActive)
            {
                var preferred=target??cards[0];
                Navigate(preferred);
            }
        }
        ArrangeCards();
    }

    void AddCard(Live window)
    {
        var face=OverviewPresentation.Card(kit,window.App,window.Caption,window.Layout.State==2);
        var button=face.Button;
        var card=new Card(window,face,new OverviewThumbnail(native));
        button.PreviewMouseLeftButtonDown+=(_,_)=>card.Press.Begin(epoch);
        button.PreviewMouseLeftButtonUp+=(_,e)=>{
            if(card.Press.RejectUp(epoch)){e.Handled=true;button.ReleaseMouseCapture();}
        };
        button.LostMouseCapture+=(_,_)=>card.Press.LostCapture(Mouse.LeftButton==MouseButtonState.Pressed);
        button.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Enter or Key.Space)card.Press.ResetForKeyboard();};
        button.Click+=(_,_)=>{
            if(card.Press.Consume(epoch))Select(card);
        };
        cards.Add(card);grid.Children.Add(button);
        icons?.Request(window,image=>{if(!closing&&cards.Contains(card))OverviewPresentation.SetIcon(face,image);});
    }

    void QueuePreviews()
    {
        if(queued||closing||!IsLoaded)return;
        queued=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>{queued=false;RenderPreviews();}));
    }
    OverviewRect ViewportRect()
    {
        var viewport=scroll.Template?.FindName("PART_ScrollContentPresenter",scroll) as FrameworkElement;
        return viewport==null?default:OverviewNative.ClientRect(handle,viewport);
    }
    void RenderPreviews()
    {
        if(closing||fixture==null&&!IsActive||previews.IsChecked!=true||handle==0){Release();return;}
        var bounds=ViewportRect();
        foreach(var card in cards)
        {
            var rect=OverviewNative.ClientRect(handle,card.Preview);
            if(!OverviewPolicy.Visible(rect,bounds)){card.Relation.Clear();continue;}
            var actual=windows.Read(card.Window.H);
            bool eligible=actual!=null&&Windows.Same(card.Window,actual)&&actual.Layout.State!=2&&
                !OverviewNative.KnownProtected(card.Window.H);
            if(card.Relation.Present(handle,card.Window.H,rect,eligible))
            {
                var still=windows.Read(card.Window.H);
                if(still==null||!Windows.Same(card.Window,still)||still.Layout.State==2||OverviewNative.KnownProtected(card.Window.H))
                    card.Relation.Clear();
            }
        }
    }
    void Release(){foreach(var card in cards)card.Relation.Clear();}

    void Navigate(Card card)
    {
        if(fixture!=null)fixture.Navigate(card.Window.H);
        else card.Button.Focus();
    }
    void OnKey(object sender,KeyEventArgs e)
    {
        int index=cards.FindIndex(c=>c.Button.IsKeyboardFocusWithin);
        if(HandleKey(e.Key,index))e.Handled=true;
    }
    bool HandleKey(Key key,int index)
    {
        if(key==Key.Escape){Dismiss(true);return true;}
        if(index<0||index>=cards.Count)return false;
        if(key==Key.Enter){Select(cards[index]);return true;}
        int dx=key==Key.Left?-1:key==Key.Right?1:0,dy=key==Key.Up?-1:key==Key.Down?1:0;
        if(dx==0&&dy==0)return false;
        int next=OverviewPolicy.Next(cards.Count,index,grid.Columns,dx,dy);
        if(next>=0)Navigate(cards[next]);
        return true;
    }
    void InvalidateSelection(){selectionGeneration++;selecting=false;}
    void Select(Card card)
    {
        Dispatcher.VerifyAccess();
        if(closing||selecting||!cards.Contains(card))return;
        selecting=true;int generation=++selectionGeneration;
        bool accepted=false;
        try{
            var current=windows.Read(card.Window.H);
            accepted=current!=null&&Windows.Same(card.Window,current)&&focusWindow(card.Window);
            if(!accepted)status.Text="Windows не передала фокус или окно уже недоступно.";
        }catch(Exception){status.Text="Переключение недоступно.";}
        finally{if(!accepted&&generation==selectionGeneration)selecting=false;}
        // Observe once, never repeat SetForegroundWindow or initiate another target.
        if(accepted&&!closing&&generation==selectionGeneration)_=CompleteSelectionAsync(card,generation);
    }
    async Task CompleteSelectionAsync(Card card,int generation)
    {
        // The controlled private fixture proved its direct entry has no WPF SynchronizationContext.
        // Never rely on captured context; all UI/model reads and Close are returned to the owner.
        await Task.Delay(80).ConfigureAwait(false);
        if(fixture!=null)fixtureBackgroundCompletion=!Dispatcher.CheckAccess();
        if(Dispatcher.HasShutdownStarted||Dispatcher.HasShutdownFinished)return;
        try{
            await Dispatcher.InvokeAsync(()=>CompleteSelectionOnUi(card,generation),DispatcherPriority.Normal).Task.ConfigureAwait(false);
        }catch(OperationCanceledException){/* owner is closing or dispatcher operation aborted */}
        catch(InvalidOperationException) when(Dispatcher.HasShutdownStarted||Dispatcher.HasShutdownFinished){}
    }
    void CompleteSelectionOnUi(Card card,int generation)
    {
        Dispatcher.VerifyAccess();
        if(fixture!=null)fixtureDispatcherCompletion=true;
        if(closing||generation!=selectionGeneration||!selecting)return;
        try{
            if(!cards.Contains(card)){status.Text="Окно уже недоступно.";return;}
            var current=windows.Read(card.Window.H);
            if(foreground()==card.Window.H&&current!=null&&Windows.Same(card.Window,current))Dismiss(false);
            else status.Text="Переключение не подтверждено Windows.";
        }catch(Exception){if(!closing)status.Text="Переключение недоступно.";}
        finally{if(generation==selectionGeneration)selecting=false;}
    }
    void Dismiss(bool restore)
    {
        Dispatcher.VerifyAccess();
        if(closing)return;closing=true;InvalidateSelection();timer.Stop();Release();icons?.Dispose();
        if(restore&&original is {} old)
        {
            bool ours=handle!=0&&foreground()==handle;
            bool valid=ours&&windows.Read(old.H) is {} current&&Windows.Same(old,current);
            if(OverviewPolicy.MayRestore(ours,valid))focusWindow(old); // never force third-party focus
        }
        Close();
    }

    // Only the explicit --overview-review private-desktop path may use these hooks.
    internal static OverviewWindow CreateFixture(Windows windows,Kit kit,nint previous,OverviewFixtureServices services)=>
        new(windows,kit,previous,services);
    void ReviewGuard(){if(fixture==null||!windows.FixtureOnly)throw new InvalidOperationException("Not a private Overview fixture.");}
    internal nint FixtureHandle{get{ReviewGuard();return handle;}}
    internal bool FixtureClosed{get{ReviewGuard();return closing;}}
    internal bool FixtureCompletionMarshalled{get{ReviewGuard();return fixtureBackgroundCompletion&&fixtureDispatcherCompletion;}}
    internal int FixtureColumns{get{ReviewGuard();return grid.Columns;}}
    internal OverviewFixtureCard[] FixtureCards()
    {
        ReviewGuard();var v=ViewportRect();
        return cards.Select(card=>{
            var p=OverviewNative.ClientRect(handle,card.Preview);
            return new OverviewFixtureCard(card.Window.H,card.Window.Caption,OverviewNative.ClientRect(handle,card.Button),p,
                OverviewPolicy.Visible(p,v),card.Relation.Active,card.Window.Layout.State==2,
                card.Button.IsEnabled&&card.Button.IsHitTestVisible);
        }).ToArray();
    }
    internal OverviewFixtureDipLayout FixtureDipLayout()
    {
        ReviewGuard();var root=(FrameworkElement)Content;
        System.Windows.Rect RectOf(FrameworkElement element)=>new(element.TranslatePoint(new System.Windows.Point(0,0),root),new System.Windows.Size(element.ActualWidth,element.ActualHeight));
        return new(root.ActualWidth,root.ActualHeight,grid.Columns,cards.Select(c=>new OverviewFixtureDipCard(RectOf(c.Button),RectOf(c.Preview))).ToArray());
    }
    internal void FixtureRefresh(){ReviewGuard();Refresh();}
    internal void FixtureRender(){ReviewGuard();RenderPreviews();}
    internal void FixturePreviews(bool enabled){ReviewGuard();previews.IsChecked=enabled;RenderPreviews();}
    internal bool FixtureKey(Key key,int index){ReviewGuard();return HandleKey(key,index);}
    internal bool FixtureLateClickAfterLayoutChange(int index)
    {
        ReviewGuard();if(index<0||index>=cards.Count)return false;var card=cards[index];
        card.Press.Begin(epoch);epoch++;bool rejected=card.Press.RejectUp(epoch);
        // Exercises the production routed Button.Click guard on a known fixture card; no input API or global pointer.
        card.Button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,card.Button));return rejected;
    }
    internal FrameworkElement FixtureTree()
    {
        ReviewGuard();status.Text="TEST FIXTURE · WPF visual tree only; live DWM content not captured";
        return (FrameworkElement)Content;
    }
}

internal sealed record OverviewFixtureServices(IOverviewThumbnailApi Thumbnails,Func<Live,bool> Focus,Func<nint> Foreground,Action<nint> Navigate);
internal sealed record OverviewFixtureCard(nint H,string Caption,OverviewRect Bounds,OverviewRect Preview,
    bool FullyVisible,bool ThumbnailActive,bool Minimized,bool Clickable);
internal sealed record OverviewFixtureDipCard(System.Windows.Rect Bounds,System.Windows.Rect Preview);
internal sealed record OverviewFixtureDipLayout(double Width,double Height,int Columns,OverviewFixtureDipCard[] Cards);
