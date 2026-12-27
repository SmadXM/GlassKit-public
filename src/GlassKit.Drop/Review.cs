using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace GlassKit.Drop;
internal static class Review
{
    static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{
        if(root is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var x in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return x;
    }
    static void Render(FrameworkElement view,string? png=null,int width=580,int height=475,bool fixedReviewSize=false){
        view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));view.UpdateLayout();
        // Hidden per-monitor HWNDs can push an unrelated client size during
        // UpdateLayout; the explicit fixture tests the same 246-DIP bounds.
        if(fixedReviewSize){view.Measure(new Size(width,height));view.Arrange(new Rect(0,0,width,height));}
        if(png==null)return;
        // Real view over a neutral synthetic wallpaper; no screenshot or wallpaper from the user.
        var canvas=new DrawingVisual();using(var dc=canvas.RenderOpen()){var r=new Rect(0,0,width,height);
            dc.DrawRectangle(Fade("A9A3AB","859594",35),null,r);dc.DrawRectangle(new VisualBrush(view){Stretch=Stretch.Fill},null,r);}
        var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bmp.Render(canvas);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var fs=File.Create(png);encoder.Save(fs);
    }
    [DllImport("user32")] static extern int GetWindowLongW(nint h,int index);
    static RenderTargetBitmap LineBitmap(Button view){
        Render(view,null,12,80);var bmp=new RenderTargetBitmap(12,80,96,96,PixelFormats.Pbgra32);bmp.Render(view);return bmp;
    }
    static void Pump(int milliseconds){
        var frame=new System.Windows.Threading.DispatcherFrame();var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(milliseconds)};
        timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};timer.Start();System.Windows.Threading.Dispatcher.PushFrame(frame);
    }
    static bool LineAlpha(Button view){
        var bmp=LineBitmap(view);
        byte[] pixels=new byte[12*80*4];bmp.CopyPixels(pixels,48,0);
        return Enumerable.Range(0,8).All(x=>pixels[40*48+x*4+3]==1)&&
            Enumerable.Range(8,4).All(x=>pixels[40*48+x*4+3]>100);
    }
    static void EdgeScene(ShelfWindow w,string path,bool dark,bool expanded){
        var work=new Rect(0,0,600,360);var line=EdgeGeometry.Place(work,1,false);
        var lineBitmap=LineBitmap(w.LineView);
        var canvas=new DrawingVisual();using(var dc=canvas.RenderOpen()){
            dc.DrawRectangle(dark?Fade("202838","343D4B",38):Fade("C8D1DD","9FAFC0",38),null,work);
            if(expanded){var r=EdgeGeometry.Place(work,1,true,w.Model.Items.Count);
                var view=(FrameworkElement)w.Content;Render(view,null,(int)r.Width,(int)r.Height);
                dc.DrawRectangle(new VisualBrush(view){Stretch=Stretch.Fill},null,r);}
            dc.DrawImage(lineBitmap,line);
        }
        var bmp=new RenderTargetBitmap(600,360,96,96,PixelFormats.Pbgra32);bmp.Render(canvas);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var fs=File.Create(path);encoder.Save(fs);
    }
    static DataObject Files(params string[] paths){var d=new DataObject();d.SetData(DataFormats.FileDrop,paths,false);return d;}
    internal static int Run(string output){
        var dir=Path.GetFullPath(output);Directory.CreateDirectory(dir);
        var checks=new List<string>();void Check(bool ok,string name){checks.Add((ok?"PASS ":"FAIL ")+name);if(!ok)throw new InvalidOperationException(name);}
        // Unique synthetic files only; no recursive removal, touching Explorer, or reading real selections.
        string root=Directory.CreateTempSubdirectory("GlassDrop-fixture-").FullName,material=Path.Combine(root,"Материалы"),folder=Path.Combine(material,"Альбом 作品"),a=Path.Combine(material,"Эскиз ☀.txt"),b=Path.Combine(material,"Palette.txt"),renamed=Path.Combine(material,"Renamed.txt");
        string profileDir=Path.Combine(root,"profile"),data=Path.Combine(profileDir,"shelf-v1.json");var store=new ShelfProfile(data);
        var extra=Enumerable.Range(1,16).Select(i=>Path.Combine(material,i==1?"Очень длинное имя файла для проверки сокращения в компактной файловой полке Glass Drop.txt":$"Scroll {i:00}.txt")).ToArray();ShelfWindow? w=null;
        try{
            Directory.CreateDirectory(folder);File.WriteAllText(a,"one");File.WriteAllText(b,"two");
            w=new(store,new SharedLook(Theme:Theme.Light,Material:GlassStyle.Liquid));var view=(FrameworkElement)w.Content;
            void SizeView(){if(w.Edge.Enabled&&!w.Edge.Full)Render(view,null,246,(int)EdgeTransition.ShelfHeight(w.Model.Items.Count));else Render(view);}
            void Click(string name){SizeView();var btn=Tree<Button>(view).First(x=>AutomationProperties.GetName(x)==name);if(!btn.IsEnabled)throw new InvalidOperationException(name);btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            Check(!w.Remember&&!File.Exists(data),"new shelf is in RAM; no path profile created");
            var tiny=EdgeGeometry.Place(new Rect(0,0,1000,800),1,false);Check(tiny.Width is >=10 and <=14&&tiny.Height is >=72 and <=84&&tiny.Right==1000,"right-edge line has tiny hit strip flush to edge");
            Check(Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Край экрана: выключено"),"edge shelf is opt-in and defaults to off");
            Render(view,Path.Combine(dir,"Drop-Empty.png"));
            var edgeFile=Path.Combine(profileDir,"edge-v1.flag");var edgePreference=new EdgePreference(edgeFile);
            Directory.CreateDirectory(profileDir);const string unknown="OtherPreference!";File.WriteAllText(edgeFile,unknown);
            Check(!edgePreference.Load()&&!edgePreference.Save(true)&&File.ReadAllText(edgeFile)==unknown,"unknown edge marker is not replaced when enabling");
            Check(!edgePreference.Save(false)&&File.ReadAllText(edgeFile)==unknown,"unknown edge marker is not deleted when disabling");
            File.Delete(edgeFile);
            Click("Край экрана: выключено");view=(FrameworkElement)w.Content;
            Check(w.Edge.Enabled&&!w.Edge.Expanded&&!w.Remember&&edgePreference.Load()&&!File.Exists(data),
                "edge setting creates only separate display preference; path persistence remains off");
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Pearl.png"),false,false);
            var open=w.LineView;Check(open.Focusable&&open.IsEnabled&&AutomationProperties.GetName(open)=="Открыть компактную полку",
                "vertical edge line has accessible focusable activation");
            Check(LineAlpha(open),"actual WPF line has only 4 visible DIP and transparent alpha-1 hit strip");
            var hiddenLine=new EdgeLineWindow{Content=EdgeLineWindow.View(Brushes.Purple,()=>{},0)};
            try{var lineHwnd=new WindowInteropHelper(hiddenLine).EnsureHandle();Check(lineHwnd!=0&&!hiddenLine.IsVisible&&hiddenLine.AllowsTransparency&&(GetWindowLongW(lineHwnd,-20)&0x80000)!=0,"actual line HWND is layered/per-pixel transparent without showing on user desktop");}
            finally{hiddenLine.Close();}
            w.LineView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseEnterEvent});
            Check(!w.Edge.Expanded,"routed hover starts timer without click or immediate visibility change");
            Pump(430);view=(FrameworkElement)w.Content;
            Check(w.Edge.Expanded&&!w.Edge.Full&&w.Width==246&&w.Height<=266&&!w.IsVisible&&Tree<ListBox>(view).Any(),
                "actual DispatcherTimer from routed hover reveals only compact dimensions without click");
            w.LineView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseLeaveEvent});
            Pump(430);Check(!w.Edge.Expanded,"actual routed leave timer folds compact shelf");
            var sequence=new EdgeTransition();sequence.SetEnabled(true);sequence.Enter(1000);
            Check(!sequence.Advance(1349)&&!sequence.Expanded,"hover before 350 ms does not expand");
            sequence.Leave(1349);Check(!sequence.Advance(1350)&&!sequence.Expanded,"leaving early cancels pending hover");
            sequence.Enter(2650);Check(sequence.Advance(3000)&&sequence.Expanded&&!sequence.Full,"continuous hover automatically expands compact list at 350 ms, not full window");
            sequence.Leave(3100);sequence.Enter(3400);Check(!sequence.Advance(3450)&&sequence.Expanded,"re-enter during grace cancels collapse");
            sequence.Leave(3500);Check(!sequence.Advance(3849)&&sequence.Expanded&&sequence.Advance(3850)&&!sequence.Expanded,"leave collapses after 350 ms");
            sequence.Open(false);sequence.Leave(4000);
            Check(!sequence.KeyboardHeld&&sequence.Advance(4350)&&!sequence.Expanded,"ordinary pointer activation is not sticky on leave");
            sequence.Open(true);sequence.Leave(5000);
            Check(sequence.KeyboardHeld&&!sequence.Advance(6000)&&sequence.Expanded,"explicit keyboard activation holds the panel while pointer leaves");
            sequence.ReleaseKeyboard();sequence.Leave(6000);
            Check(sequence.Advance(6350)&&!sequence.Expanded,"mouse action or loss of activation releases keyboard hold and allows collapse");
            sequence.Open(false);sequence.Leave(7000);sequence.HoldKeyboard();
            Check(sequence.KeyboardHeld&&!sequence.Advance(7350)&&sequence.Expanded,"keyboard navigation in a hovered panel cancels pending collapse");
            sequence.Collapse();Check(!sequence.KeyboardHeld&&!sequence.Expanded,"manual collapse clears keyboard hold");
            Check(!w.TryExpandForDrop(Files(a,b),DragDropEffects.Move)&&
                !w.TryExpandForDrop(new DataObject(DataFormats.UnicodeText,a),DragDropEffects.Copy)&&
                !w.TryExpandForDrop(Files(@"\\unknown\share\hidden"),DragDropEffects.Copy)&&w.Model.Items.Count==0&&!w.Edge.Expanded,
                "invalid effect/text/UNC do not expand edge or consume references");
            Check(w.TryExpandForDrop(Files(a,b),DragDropEffects.Copy|DragDropEffects.Move)&&w.Edge.Expanded&&w.Model.Items.Count==0,
                "valid incoming CF_HDROP opens immediately, but does not add until actual drop");
            Check(w.CompleteIncoming(Files(a,b),DragDropEffects.Copy)==DragDropEffects.Copy&&!w.Edge.Expanded&&w.Model.Items.Count==2&&
                File.ReadAllText(a)=="one"&&File.ReadAllText(b)=="two","accepted drop into thin line swallows links and collapses immediately without changing originals");
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Pearl-Filled.png"),false,false);
            w.Model.Clear();w.Refresh();view=(FrameworkElement)w.Content;open=w.LineView;
            // Native placement uses physical screen coordinates; these are synthetic monitor geometries.
            var screen=new Rect(-1920,-200,1920,1080);var collapsed=EdgeGeometry.Place(screen,1.75,false);var expanded=EdgeGeometry.Place(screen,1.75,true);
            Check(collapsed.Right==screen.Right&&collapsed.Width==21&&expanded.Right==collapsed.Left&&expanded.Width==430.5&&expanded.Height<=266*1.75&&screen.Contains(collapsed)&&screen.Contains(expanded),
                "flush line and adjacent small shelf stay within negative-coordinate monitor at 175%");
            var narrow=new Rect(0,0,800,600);Check(narrow.Contains(EdgeGeometry.Place(narrow,2,true))&&EdgeGeometry.Place(narrow,2,true).Height<=532,
                "edge panel clips dimensions to narrow high-DPI work area");
            Check(EdgeGeometry.Covers(screen,screen,0,false)&&!EdgeGeometry.Covers(screen,screen,0xC00000,true)&&!EdgeGeometry.Covers(new Rect(-1000,0,1000,600),screen,0,false),
                "borderless fullscreen suppressed; ordinary maximized frame and partial coverage remain visible");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));view=(FrameworkElement)w.Content;
            SizeView();Check(w.Edge.Expanded&&!w.Edge.Full&&w.Edge.KeyboardHeld&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Открыть полную полку"),"keyboard/UIA line activation opens compact shelf and exposes explicit full action");
            Click("Открыть полную полку");view=(FrameworkElement)w.Content;
            Check(w.Edge.Full&&w.Width==600&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Край экрана: включено"),"only explicit full shelf route opens settings/regular size");
            Click("Свернуть к краю");view=(FrameworkElement)w.Content;
            var press=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent};
            w.LineView.RaiseEvent(press);w.LineView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));view=(FrameworkElement)w.Content;
            Check(w.Edge.Expanded&&!w.Edge.Full&&!w.Edge.KeyboardHeld&&w.Width==246,"pointer click opens only compact list without keyboard hold");
            var incoming=Files(a,b);Check(w.Receive(incoming,DragDropEffects.Copy)==DragDropEffects.Copy&&w.Model.Items.Count==2,"expanded edge shelf receives ordinary CF_HDROP");
            Check(w.HoverEffect(incoming,DragDropEffects.Copy)==DragDropEffects.None&&w.HoverEffect(Files(folder),DragDropEffects.Move)==DragDropEffects.None&&
                w.HoverEffect(new DataObject(DataFormats.UnicodeText,a),DragDropEffects.Copy)==DragDropEffects.None&&w.HoverEffect(Files(folder),DragDropEffects.Copy)==DragDropEffects.Copy,
                "expanded panel only advertises copy for a genuinely addable local item");
            // Stationary repeated hover should use one metadata observation. Actual
            // reception must still revalidate if the file disappears after hover.
            var transient=Path.Combine(material,"HoverProbe.tmp");File.WriteAllText(transient,"probe");
            var probeData=Files(transient);
            try{
                Check(w.HoverEffect(probeData,DragDropEffects.Copy)==DragDropEffects.Copy,"first safe candidate hover");
                File.Delete(transient);
                Check(w.HoverEffect(probeData,DragDropEffects.Copy)==DragDropEffects.Copy,"repeated hover uses drag-scoped cached eligibility");
                Check(w.Receive(probeData,DragDropEffects.Copy)==DragDropEffects.None&&!w.Model.Items.Any(x=>Shelf.Match.Equals(x.Path,transient)),
                    "fresh drop validation refuses missing file despite cached hover");
            }finally{if(File.Exists(transient))File.Delete(transient);}            // Exercise the nonblocking production path without a WPF demo shortcut.
            using(var gate=new ManualResetEventSlim())
            using(var entered=new ManualResetEventSlim())
            using(var finished=new ManualResetEventSlim()){
                int observations=0;
                using var probe=new IncomingCheck(finished.Set,_=>true,p=>{Interlocked.Increment(ref observations);entered.Set();gate.Wait();return Shelf.Status(p);});
                var batch=new IncomingBatch([a],1,[]);
                try{
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    Check(!probe.Hover(batch)&&clock.ElapsedMilliseconds<120&&entered.Wait(1500),"slow filesystem is off the hover caller thread");
                    clock.Restart();
                    for(int i=0;i<60;i++)probe.Hover(batch);
                    Check(observations==1&&clock.ElapsedMilliseconds<120,"60 repeated hover events use one in-flight metadata call");
                    clock.Restart();
                    Check(probe.Drop(batch)==null&&clock.ElapsedMilliseconds<500,"slow pending probe causes bounded fail-closed drop");
                }finally{gate.Set();finished.Wait(2000);}
                Check(probe.Drop(batch)?.SequenceEqual([a])==true&&observations==2,"later explicit drop freshly validates once; no delayed acceptance");
            }
            // Synthetic local symlink only; it targets our own fixture directory.
            var link=Path.Combine(root,"reparse-link");bool madeLink=false;
            try{
                try{Directory.CreateSymbolicLink(link,material);madeLink=true;}catch(Exception e) when(e is IOException or UnauthorizedAccessException or PlatformNotSupportedException){checks.Add("SKIP OS refused fixture symlink");}
                if(madeLink){
                    var linked=Files(Path.Combine(link,Path.GetFileName(a)));
                    Check(w.HoverEffect(linked,DragDropEffects.Copy)==DragDropEffects.None&&w.Receive(linked,DragDropEffects.Copy)==DragDropEffects.None&&File.ReadAllText(a)=="one",
                        "hover and fresh actual drop reject a reparse ancestor; fixture target intact");
                }
            }finally{if(madeLink)Directory.Delete(link);}
            for(int i=2;i<Shelf.Limit;i++)w.Model.Items.Add(new Entry(Path.Combine(root,"synthetic-capacity-"+i)));
            Check(w.HoverEffect(Files(folder),DragDropEffects.Copy)==DragDropEffects.None,"expanded panel refuses incoming hover at link capacity");
            w.Model.Items.RemoveRange(2,Shelf.Limit-2);
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Compact-Pearl.png"),false,true);
            var hwnd=new WindowInteropHelper(w).EnsureHandle();var source=HwndSource.FromHwnd(hwnd);
            Check(hwnd!=0&&source!=null&&!w.IsVisible,"edge shelf has actual hidden HWND without user desktop activation");
            foreach(var file in extra)File.WriteAllText(file,"fixture");
            Check(w.Receive(Files(extra),DragDropEffects.Copy)==DragDropEffects.Copy&&w.Model.Items.Count==18,"many local files remain distinct ordered references");
            view=(FrameworkElement)w.Content;SizeView();
            var longList=Tree<ListBox>(view).Single();var scroll=Tree<ScrollViewer>(longList).First();var before=scroll.VerticalOffset;
            var longName=Tree<TextBlock>((ListBoxItem)longList.Items[2]).First(x=>x.Text==Path.GetFileName(extra[0]));
            Check(longName.TextTrimming==TextTrimming.CharacterEllipsis&&longName.ActualWidth>0&&longName.ActualWidth<220,"long filename uses one trimmed text row rather than wrapping or widening");
            Check(scroll.ScrollableHeight>0,"long shelf list has a genuinely scrollable viewport");
            var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120){RoutedEvent=Mouse.MouseWheelEvent};
            scroll.RaiseEvent(wheel);view.UpdateLayout();
            w.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>view.UpdateLayout()));
            Check(wheel.Handled&&scroll.VerticalOffset>before,"routed mouse wheel scrolls actual list viewport");
            var preserved=(ListBoxItem)longList.Items[2];var selected=(ListBoxItem)longList.Items[^1];
            selected.IsSelected=true;var scrolled=scroll.VerticalOffset;
            w.Refresh();SizeView();
            Check(ReferenceEquals(preserved,longList.Items[2])&&ReferenceEquals(selected,longList.Items[^1])&&selected.IsSelected,
                "unchanged refresh retains row identity and selection");
            Check(Math.Abs(scroll.VerticalOffset-scrolled)<.5,"unchanged refresh retains wheel scroll position");
            w.Model.Pin([extra[0]]);w.Refresh();SizeView();
            Check(ReferenceEquals(preserved,longList.Items[2])&&selected.IsSelected&&Math.Abs(scroll.VerticalOffset-scrolled)<.5,
                "pin state refresh does not rebuild or reposition list");
            double wheelStart=scroll.VerticalOffset;
            var highResolution=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-30){RoutedEvent=Mouse.PreviewMouseWheelEvent};
            scroll.RaiseEvent(highResolution);Pump(180);SizeView();
            Check(highResolution.Handled&&scroll.VerticalOffset>wheelStart&&scroll.VerticalOffset-wheelStart<90,
                "quarter wheel detent advances compact shelf by a bounded partial pixel step");
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Scroll-Pearl.png"),false,true);
            ((ListBoxItem)longList.Items[^1]).IsSelected=true;var picked=w.SelectedPayload(longList);
            Check(picked!=null&&Shelf.Paths(picked).SequenceEqual([extra[^1]])&&File.ReadAllText(extra[^1])=="fixture","selected item from long shelf produces copy-only CF_HDROP; origin intact");
            w.Model.Remove(extra);w.Refresh();view=(FrameworkElement)w.Content;
            var esc=new KeyEventArgs(Keyboard.PrimaryDevice,source!,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            w.RaiseEvent(esc);view=(FrameworkElement)w.Content;
            Check(esc.Handled&&!w.Edge.Expanded&&w.Model.Items.Count==2&&File.ReadAllText(a)=="one"&&File.ReadAllText(b)=="two","routed Escape collapses and retains links and original bytes");
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Pearl-Filled.png"),false,false);
            w.Close();w=new(store,new SharedLook(Theme:Theme.Dark,Material:GlassStyle.Liquid));view=(FrameworkElement)w.Content;
            Check(w.Edge.Enabled&&!w.Edge.Expanded&&!w.Remember&&w.Model.Items.Count==0,"edge preference survives restart, RAM-only links do not");
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Twilight.png"),true,false);
            Check(LineAlpha(w.LineView),"dark theme also draws only four visible DIP");
            w.LineView.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));view=(FrameworkElement)w.Content;
            w.Receive(Files(a,b),DragDropEffects.Copy);EdgeScene(w,Path.Combine(dir,"Drop-Line-Compact-Twilight.png"),true,true);
            Click("Открыть полную полку");view=(FrameworkElement)w.Content;Click("Свернуть к краю");view=(FrameworkElement)w.Content;
            EdgeScene(w,Path.Combine(dir,"Drop-Line-Twilight-Filled.png"),true,false);
            w.RequestOpen();view=(FrameworkElement)w.Content;
            Click("Край экрана: включено");view=(FrameworkElement)w.Content;
            Check(!w.Edge.Enabled&&w.Edge.Expanded&&!File.Exists(edgeFile)&&!File.Exists(data),"disabling edge restores ordinary window without path preference");
            w.Close();w=new(store,new SharedLook(Theme:Theme.Light,Material:GlassStyle.Liquid));view=(FrameworkElement)w.Content;
            var d=Files(a,folder,b,a.ToUpperInvariant());
            Check(w.Receive(d,DragDropEffects.Move)==DragDropEffects.None&&w.Model.Items.Count==0,"a source requiring MOVE is refused");
            Check(w.Receive(d,DragDropEffects.Copy|DragDropEffects.Move)==DragDropEffects.Copy&&w.Model.Items.Select(e=>e.Path).SequenceEqual([a,folder,b]),"explicit FileDrop, Unicode file + directory, stable order and case-insensitive duplicates");
            Check(w.Receive(d,DragDropEffects.Copy)==DragDropEffects.None&&w.Model.Items.Count==3,"repeated drop does not duplicate or reorder");
            var text=new DataObject(DataFormats.UnicodeText,a);
            Check(w.Receive(text,DragDropEffects.Copy)==DragDropEffects.None&&Shelf.Local(@"\\unknown\share\file")==null&&Shelf.Local(@"\\.\device")==null&&Shelf.Local("relative")==null,"reject text and virtual/UNC/device/relative paths");
            Check(Shelf.Status(folder)==ShelfState.Folder&&Shelf.Status(a)==ShelfState.File,"regular local file / directory metadata");
            var send=w.Model.Outgoing([b,a]);Check(send!=null&&Shelf.Paths(send).SequenceEqual([a,b])&&send.GetFormats(false).SequenceEqual([DataFormats.FileDrop]),"outgoing real WPF CF_HDROP only, selection in shelf order");
            Check(Shelf.Effect(DragDropEffects.Move|DragDropEffects.Link)==DragDropEffects.None&&Shelf.Effect(DragDropEffects.All)==DragDropEffects.Copy,"safe negotiation; no MOVE or LINK");
            Render(view);var list=Tree<ListBox>(view).Single();((ListBoxItem)list.Items[0]).IsSelected=true;Click("Закрепить");
            Check(w.Model.Items[0].Pinned&&!File.Exists(data),"pin on actual row does not opt in or reorder");
            Click("Запоминать: выключено");Check(w.Remember&&File.Exists(data),"explicit persistence via actual button");
            var saved=new Shelf();Check(store.Load(saved)&&saved.Items.SequenceEqual(w.Model.Items),"profile round trip: order, paths and pin");
            File.Move(b,renamed);w.Refresh();Render(view);
            Check(Tree<TextBlock>(view).Any(x=>x.Text=="Не найден")&&w.Model.Items.Count==3,"externally moved file remains a marked missing reference");
            Check(w.Model.Outgoing([b])==null&&Shelf.Paths(w.Model.Outgoing([b,a])!).SequenceEqual([a]),"outgoing excludes absent originals");
            Render(view,Path.Combine(dir,"Drop-Pearl.png"));
            Check(w.Model.Outgoing([a])!=null&&w.Model.Items.Count==3&&File.ReadAllText(a)=="one","cancel before handing off does not consume any reference or change original");
            w.Close();w=null;
            w=new(store,new SharedLook(Theme:Theme.Dark,Material:GlassStyle.Liquid));view=(FrameworkElement)w.Content;
            Check(w.Remember&&w.Model.Items.Count==3&&w.Model.Items[0].Pinned,"enabled shelf restored after closing actual window");
            Render(view,Path.Combine(dir,"Drop-Twilight.png"));
            Click("Запоминать: включено");Check(!w.Remember&&!File.Exists(data)&&w.Model.Items.Count==3,"opting out deletes only the path profile; shelf stays in RAM");
            list=Tree<ListBox>(view).Single();((ListBoxItem)list.Items[0]).IsSelected=true;Click("Убрать с полки");Check(w.Model.Items.Count==2&&File.ReadAllText(a)=="one","removing a reference leaves the original intact");
            Click("Очистить");Check(w.Model.Items.Count==2,"clear requires confirmation");Click("Подтвердить очистку");
            Check(w.Model.Items.Count==0&&Directory.Exists(folder)&&File.ReadAllText(renamed)=="two","clearing shelf does not delete or move any original");
            w.Receive(Files(a),DragDropEffects.Copy);w.Close();Check(w.Model.Items.Count==0&&!store.Load(new Shelf()),"closing RAM-only shelf clears session and never persists");
            w=null;
            // Compact-only clear: test both actual WPF themes and normal profile persistence.
            foreach(var theme in new[]{Theme.Light,Theme.Dark}){
                var label=theme==Theme.Light?"Pearl":"Twilight";
                var seed=new Shelf();seed.Add([a,folder,renamed]);seed.Pin([a]);
                Check(store.Save(seed)&&new EdgePreference(edgeFile).Save(true),$"{label}: fixture profile persists ordered pinned and ordinary references");
                byte[] originalProfile=File.ReadAllBytes(data);
                w=new(store,new SharedLook(Theme:theme,Material:GlassStyle.Liquid));w.OpenCompact(false);
                var ownHwnd=new WindowInteropHelper(w).EnsureHandle();var ownSource=HwndSource.FromHwnd(ownHwnd)!;
                Check(ownHwnd!=0&&!w.IsVisible,"native compact review HWND stays hidden");
                view=(FrameworkElement)w.Content;
                string Image(string state)=>Path.Combine(dir,$"Drop-Compact-Clear-{label}-{state}.png");
                void Picture(string state)=>Render(view,Image(state),246,(int)EdgeTransition.ShelfHeight(w.Model.Items.Count),fixedReviewSize:true);
                Picture("Ready");
                var reset=Tree<Button>(view).FirstOrDefault(x=>AutomationProperties.GetName(x)=="Очистить полку");
                Check(reset!=null&&reset.Focusable&&reset.IsEnabled&&reset.ActualWidth==28&&reset.ActualHeight==28&&
                    reset.ToolTip is ToolTip {Content:"Очистить полку"},$"{label}: compact clear is a small, enabled, accessible icon with exact tooltip");
                bool Hit(Button button){
                    var at=button.TranslatePoint(new Point(button.ActualWidth/2,button.ActualHeight/2),view);
                    DependencyObject? item=VisualTreeHelper.HitTest(view,at)?.VisualHit;
                    checks.Add($"TRACE hit {AutomationProperties.GetName(button)} at {at}: {item?.GetType().Name ?? "none"}, view {view.ActualWidth}×{view.ActualHeight}");
                    while(item!=null&&item!=button)item=VisualTreeHelper.GetParent(item);
                    return item==button;
                }
                Check(Hit(reset!),$"{label}: real 246-DIP view hit test reaches clear button");
                Point initialClear=reset!.TranslatePoint(new Point(14,14),view);
                Click("Очистить полку");Picture("Confirm");
                Check(w.Model.Items.SequenceEqual(seed.Items)&&File.ReadAllBytes(data).SequenceEqual(originalProfile),$"{label}: first activation retains even persisted pinned references");
                var cancel=Tree<Button>(view).Single(x=>AutomationProperties.GetName(x)=="Отменить очистку");
                var confirm=Tree<Button>(view).Single(x=>AutomationProperties.GetName(x)=="Подтвердить очистку всех ссылок");
                Check(ReferenceEquals(reset,cancel)&&cancel.Focusable&&confirm.Focusable&&Hit(cancel)&&Hit(confirm)&&
                    cancel.TranslatePoint(new Point(14,14),view).X<confirm.TranslatePoint(new Point(14,14),view).X&&
                    (cancel.TranslatePoint(new Point(14,14),view)-initialClear).Length<1,$"{label}: confirmation uses two distinct small accessible hit targets, second same-location click cancels");
                Click("Отменить очистку");Check(w.Model.Items.SequenceEqual(seed.Items)&&File.ReadAllBytes(data).SequenceEqual(originalProfile),$"{label}: cancellation retains pinned refs and disk data");
                Click("Очистить полку");
                var cancelKey=new KeyEventArgs(Keyboard.PrimaryDevice,ownSource,Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                w.RaiseEvent(cancelKey);view=(FrameworkElement)w.Content;SizeView();
                Check(cancelKey.Handled&&w.Edge.Expanded&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Очистить полку")&&w.Model.Items.SequenceEqual(seed.Items),$"{label}: Escape cancels confirmation without collapsing or modifying refs");
                Click("Очистить полку");w.LineView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=UIElement.MouseLeaveEvent});Pump(430);
                Check(!w.Edge.Expanded,$"{label}: compact clear does not block normal auto-hide");
                w.OpenCompact(false);view=(FrameworkElement)w.Content;SizeView();
                Check(Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Очистить полку")&&w.Model.Items.SequenceEqual(seed.Items),$"{label}: reopening cannot carry stale clear confirmation");
                Click("Очистить полку");
                using(var lockFile=new FileStream(data,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    Click("Подтвердить очистку всех ссылок");
                    Check(w.Model.Items.SequenceEqual(seed.Items)&&File.ReadAllBytes(data).SequenceEqual(originalProfile)&&w.Remember,$"{label}: blocked persistent write retains all original references and setting");
                }
                Click("Очистить полку");Click("Подтвердить очистку всех ссылок");view=(FrameworkElement)w.Content;Picture("Empty");
                var empty=new Shelf();
                Check(w.Model.Items.Count==0&&w.Remember&&store.Load(empty)&&empty.Items.Count==0&&File.ReadAllText(a)=="one"&&File.ReadAllText(renamed)=="two"&&Directory.Exists(folder)&&
                    w.Edge.Enabled&&w.Edge.Expanded&&w.Height==EdgeTransition.ShelfHeight(0),$"{label}: confirmed clear removes all references including pinned, preserves originals/settings and shrinks to empty shelf");
                Check(Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Очистить полку"&&!x.IsEnabled)&&Tree<ListBox>(view).Single().Items.Count==0&&
                    Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Открыть полную полку"&&x.IsEnabled),$"{label}: empty compact disables clear, leaves full shelf action available");
                Click("Открыть полную полку");view=(FrameworkElement)w.Content;SizeView();
                Check(w.Edge.Full&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Очистить"&&!x.IsEnabled)&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Запоминать: включено"),$"{label}: full shelf and remember controls preserved");
                w.Close();w=null;
            }
            Check(store.Forget(),"fixture opts out before RAM-only compact reset");
            w=new(store,new SharedLook(Theme:Theme.Light,Material:GlassStyle.Liquid));w.OpenCompact(false);view=(FrameworkElement)w.Content;
            Check(w.Receive(Files(a,renamed),DragDropEffects.Copy)==DragDropEffects.Copy,"RAM-only compact accepts synthetic links");
            Click("Очистить полку");w.Receive(Files(folder),DragDropEffects.Copy);view=(FrameworkElement)w.Content;SizeView();
            Check(w.Model.Items.Count==3&&Tree<Button>(view).Any(x=>AutomationProperties.GetName(x)=="Очистить полку")&&!File.Exists(data),"new incoming reference cancels stale clear confirmation");
            Click("Очистить полку");Click("Подтвердить очистку всех ссылок");
            Check(w.Model.Items.Count==0&&!w.Remember&&!File.Exists(data)&&File.ReadAllText(a)=="one"&&File.ReadAllText(renamed)=="two"&&Directory.Exists(folder),"RAM-only compact clear creates no profile and preserves originals");
            w.Close();w=null;
            checks.Add("LIMIT: no physical Explorer drag/foreground/DPI, elevated destination or network; scenes use actual WPF off-screen views on a synthetic backdrop and a hidden shelf HWND.");
            return 0;
        }catch(Exception e){checks.Add("ERROR "+e.GetType().Name+": "+e.Message);return 1;}
        finally{
            try{w?.Close();foreach(var f in new[]{a,b,renamed,data,Path.Combine(profileDir,"edge-v1.flag")}.Concat(extra))if(File.Exists(f))File.Delete(f);
                if(Directory.Exists(folder))Directory.Delete(folder);if(Directory.Exists(material))Directory.Delete(material);if(Directory.Exists(profileDir))Directory.Delete(profileDir);Directory.Delete(root);}
            finally{File.WriteAllLines(Path.Combine(dir,"checks.txt"),checks);}
        }
    }
}