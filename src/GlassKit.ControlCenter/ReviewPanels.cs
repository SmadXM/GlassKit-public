using System.IO;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // Explicit offline acceptance entry. Never starts the production singleton, hooks,
    // shell, providers, clocks, radios or audio engine. The views and controls are the real ones.
    static void ReviewPanels(string directory,Theme reviewTheme=Theme.Dark){
        Directory.CreateDirectory(directory);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Center{Width=456,ShowActivated=false,ShowInTaskbar=false,Topmost=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.reviewMode=true;
        window.kit=new(reviewTheme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);
        window.Background=window.kit.Raised;
        window.frame.Background=window.kit.Shell;window.frame.BorderBrush=window.kit.Rim;window.frame.CornerRadius=new(22);
        window.opened=true;
        try{
            window.Show();
            ReviewReadingMaterial(directory);
            window.Fit(window.HomeBody(window.SampleBlock),false);
            window.Record("ControlCenter",directory,"Пункт управления","Микшер  ›","Northern Lights");
            var windowsSliders=Children<GlassSlider>(window.frame).Where(s=>AutomationProperties.GetName(s) is "Яркость" or "Громкость").ToArray();
            bool windowsRail=windowsSliders.Length==2&&windowsSliders.All(s=>!s.Capsule&&!s.OpticalCapsule);
            File.WriteAllText(Path.Combine(directory,"visual-mode-check.txt"),windowsRail?"PASS Windows thin slider rail":"FAIL Windows thin slider rail");
            window.inWidgets=true;window.PrepareWidgetReview();window.DrawWidgets();
            window.Record("Widgets",directory,"Виджеты","Новосибирск","Система");
            var fired=new List<Transport>();var transport=window.TransportRow(new(true,true,false,false,true,true),fired.Add);
            foreach(var b in new[]{transport.Prev,transport.Play,transport.Next})if(b.IsEnabled)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(!fired.SequenceEqual(new[]{Transport.Previous,Transport.Pause,Transport.Next}))throw new InvalidOperationException("Transport mapping.");
            var missing=window.TransportRow(default,fired.Add);
            if(missing.Prev.IsEnabled||missing.Next.IsEnabled||missing.Play.IsEnabled||TryTimeline(()=>throw new IOException(),out _))throw new InvalidOperationException("Unsupported media controls or timeline.");
            window.inWidgets=false;window.inputs=new([new("fixture-a","Студийный микрофон"),new("fixture-b","USB-гарнитура")],"fixture-a");
            window.page="input";window.Render();
            window.Record("Microphone",directory,"Вход звука","Студийный микрофон","По умолчанию");
            window.page="";
            window.inNotifications=true;
            window.Width=426;window.prefs=new();
            var stamp=DateTimeOffset.Now;
            window.selected=DateTime.Today;window.month=window.selected.AddDays(1-System.Globalization.CultureInfo.CurrentCulture.Calendar.GetDayOfMonth(window.selected));
            window.reviewNotices=[
                new(1,stamp,"snip","Ножницы","Снимок сохранён","Папка снимков экрана",null),
                new(2,stamp.AddMinutes(-3),"demo","GlassKit","Макеты готовы к просмотру","Два варианта готовы",null),
                new(3,stamp.AddMinutes(-6),"demo","GlassKit","Предыдущая версия","Сообщение для проверки группы",null)];
            window.DrawInbox(true);window.UpdateLayout();
            window.Record("CalendarNotifications",directory,"Уведомления","Снимок сохранён","Макеты готовы к просмотру");
            if(!window.folded.Contains("demo"))throw new InvalidOperationException("Notification stack is not collapsed.");
            var stackButton=Children<Button>(window.frame).First(b=>AutomationProperties.GetName(b)=="GlassKit");
            stackButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            if(window.folded.Contains("demo")||!Children<TextBlock>(window.frame).Any(t=>t.Text=="Предыдущая версия"))throw new InvalidOperationException("Notification stack expansion failed.");
            window.ReviewShellActions();window.ReviewCalendarWheel(directory);
            window.inNotifications=false;window.reviewNotices=null;
            // Narrow and personalised: a hidden module must not reappear, visible keys keep their order.
            window.inWidgets=false;window.Width=320;
            window.options=new CenterOptions{Order=["volume","quiet","media","bluetooth","night","network","brightness"],Hidden=["bluetooth","media"]};
            var reduced=window.HomeBody(window.SampleBlock); window.Fit(reduced,false);window.UpdateLayout();
            var labels=Children<TextBlock>(reduced).Select(p=>p.Text).ToArray();
            if(Array.IndexOf(labels,"Звук")>=Array.IndexOf(labels,"Не беспокоить")||labels.Contains("Bluetooth")||labels.Contains("Northern Lights"))
                throw new InvalidOperationException("Hidden or reordered controls resurfaced.");
            window.ReviewOpening(directory);window.ReviewBehaviors(directory);
            try{window.ReviewMacPanels(directory);ReviewFocusPolicy(directory);window.ReviewFocusUi(directory);window.ReviewWeatherAttribution(directory);}
            catch(Exception e){File.WriteAllText(Path.Combine(directory,"mac-review-failure.txt"),e.ToString());throw;}
            if(!windowsRail)throw new InvalidOperationException("Windows sliders must use the Windows thin rail, not the Mac capsule.");
            File.WriteAllText(Path.Combine(directory,"checks.txt"),"PASS real panels, month calendar, notification stack expansion, narrow/hidden/custom order, provider-only previous/pause/next, missing timeline, capture-device list/default, remembered work area/Mixed DPI, nested Esc, compact weather/order, media-only refresh preserves slider/value, changed-only/reduced-motion notifications; Mac compact grid, order/hidden/narrow layout, combined shelf and detail Escape, stable notification focus, editor focus target; Focus local mode, expiry, restart, invalid profiles, badge scope and UI controls; no notification, microphone-stream or clipboard access.");
        }finally{window.opened=false;window.Close();app.Shutdown();}
    }
    void ReviewBehaviors(string directory){
        static void Require(bool good,string name){if(!good)throw new InvalidOperationException(name);}
        var primary=new Bounds{L=0,T=0,R=1920,B=1040};
        Require(FallbackPosition(primary,456,580,1)==(1448,444),"100% display pixel anchor");
        var left=new Bounds{L=-2560,T=-144,R=0,B=1280};
        Require(FallbackPosition(left,684,580,1.5)==(-708,676),"150% left-display pixel anchor");
        var right=new Bounds{L=1920,T=-900,R=3840,B=180};
        Require(FallbackPosition(right,570,400,1.25)==(3250,-240),"125% upper display pixel anchor");
        Require(BackTarget(false,false,"",false,false,"input")==BackStep.Home&&
            BackTarget(true,false,"weather",false,false,"")==BackStep.WidgetHome&&
            BackTarget(true,true,"",false,false,"")==BackStep.EndEdit&&
            BackTarget(false,false,"",true,true,"")==BackStep.CollapseNotice&&
            BackTarget(false,false,"",false,false,"")==BackStep.Close,"Nested Escape policy");
        inNotifications=false;inWidgets=true;frame.Child=viewport;PrepareWidgetReview();
        var original=layout.Order.ToArray();layout=layout with{Wide=layout.Wide.Except(["weather"]).ToArray()};
        DrawWidgets();UpdateLayout();
        Record("CompactWeather",directory,"Виджеты","Новосибирск");
        var weatherKey=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Прогноз погоды");
        Require(!Children<System.Windows.Controls.Primitives.UniformGrid>(weatherKey).Any(),"Compact weather must omit hourly forecast");
        weatherKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(detail=="weather"&&Children<System.Windows.Controls.Primitives.UniformGrid>(frame).Any(),"Compact tile opens detail");
        Back();Require(detail==""&&layout.Order.SequenceEqual(original)&&!layout.Wide.Contains("weather"),"Back preserves size and order");
        inWidgets=false;page="";options=new CenterOptions{Order=["volume","media"]};
        var body=HomeBody(key=>key=="media"?BuildMediaHost():SampleBlock(key));Fit(body,false);UpdateLayout();
        var slider=Children<GlassSlider>(body).First();slider.Value=41;
        var shown=mediaHost!.Content;RefreshMediaPart();UpdateLayout();
        Require(!ReferenceEquals(shown,mediaHost.Content)&&Children<GlassSlider>(body).Contains(slider)&&slider.Value==41,"Media refresh replaced untouched volume slider");
        var stamp=DateTimeOffset.Now;Notice a=new(1,stamp,"demo","Source","A","text",null);
        var b=a with{Id=2};var c=a with{Id=3};
        Require(NoticeDelta([a,b],[a,b with{Body="updated"},c]).SetEquals([2u,3u]),"Notice change detection");
        changedNotices.Clear();changedNotices.Add(a.Id);var visual=new Border();
        // Fixtures explicitly turn off motion. Mark consumed even when a row is reduced-motion.
        AnimateEntry(visual,[a.Id]);Require(!changedNotices.Contains(a.Id)&&!visual.HasAnimatedProperties,"Reduced-motion row animated");
        // Exercise the exact row animation path off-tree, regardless of host animation preferences.
        changedNotices.Add(b.Id);var same=new Border();var modified=new Border();
        AnimateEntry(same,[a.Id],true);AnimateEntry(modified,[b.Id],true);
        Require(!same.HasAnimatedProperties&&modified.HasAnimatedProperties&&!changedNotices.Contains(b.Id),"Unchanged row animated or changed row did not animate");
        var later=new Border();AnimateEntry(later,[b.Id],true);Require(!later.HasAnimatedProperties,"Same change animated twice");
    }
    static void ReviewReadingMaterial(string directory){
        static void Require(bool good,string name){if(!good)throw new InvalidOperationException(name);}
        var report=new List<string>();
        double worst=double.PositiveInfinity;
        foreach(var style in Enum.GetValues<GlassStyle>())
        foreach(bool light in new[]{true,false})
        foreach(var effect in new[]{Effects.Glass,Effects.Balanced,Effects.Eco}){
            var palette=SurfaceInk.For(style,light);
            Color Rgb(uint value)=>Color.FromRgb((byte)(value>>16),(byte)(value>>8),(byte)value);
            var rgb=Rgb(palette.Base);
            byte alpha=(byte)Math.Round(SurfaceInk.Density(style,light,effect)*255);
            var regular=Color.FromArgb(alpha,rgb.R,rgb.G,rgb.B);
            bool reading=style==GlassStyle.Liquid&&effect!=Effects.Eco;
            var inks=new[]{Rgb(palette.Text),Rgb(reading?Kit.ReadingSecondaryRgb(!light):palette.Subtle),
                Kit.ColorOf(reading?(light?"143B67":"D7E8FC"):(light?"0A56B5":"A5D1FF"))};
            byte selected=MinimumReadingCoverage(regular,inks);
            Require(selected>=alpha,"Mac reading film must not be thinner than Regular");
            foreach(var backdrop in new[]{Colors.Black,Colors.White,Kit.ColorOf("8A7B91"),Kit.ColorOf("C8B3A1"),Kit.ColorOf("68818A")}){
                var composed=ComposeReadingFilm(regular,backdrop,selected);
                foreach(var ink in inks){
                    var ratio=ModelContrast(ink,composed);worst=Math.Min(worst,ratio);
                    Require(ratio>=4.5,$"Mac reading ink {style}/{light}/{effect}: {ratio:F3}");
                }
            }
            if(selected>alpha){
                bool previousFails=new[]{Colors.Black,Colors.White}.Any(bg=>inks.Any(ink=>
                    ModelContrast(ink,ComposeReadingFilm(regular,bg,selected-1))<4.5));
                Require(previousFails,"Coverage must stop at first readable byte");
            }
            var k=new Kit(light?Theme.Light:Theme.Dark,effect,Material.Hybrid,false,style:style);
            var normalText=k.Text;var normalSecondary=k.Secondary;var link=ReadingLink(k);
            Require(ReferenceEquals(PanelBackground(k,false,true,link),k.Solid?k.Raised:k.Shell),"Windows material changed");
            Require(ReferenceEquals(PanelBackground(k,true,false,link),k.Raised),"Mac no-backdrop fallback changed");
            k.SetLiquidReadingInk(true);link=ReadingLink(k);
            if(k.Solid)Require(!k.LiquidReadingInk&&ReferenceEquals(PanelBackground(k,true,true,link),k.Raised),"Eco/accessibility fallback changed");
            else if(style!=GlassStyle.Liquid)Require(!k.LiquidReadingInk&&ReferenceEquals(PanelBackground(k,true,true,link),k.Shell),"Frosted/Graphite changed outside Liquid scope");
            else{
                Require(k.LiquidReadingInk&&ReferenceEquals(k.Text,normalText),"Only the reading secondary may change");
                Require(k.Secondary is SolidColorBrush changed&&changed.Color==Rgb(Kit.ReadingSecondaryRgb(k.Dark)),"Reading secondary mismatch");
                Require(link is SolidColorBrush readingLink&&readingLink.Color==inks[2],"Reading link mismatch");
                Require(PanelBackground(k,true,true,link) is SolidColorBrush actual&&actual.Color.A==selected,"Mac reading film does not match model");
            }
            k.SetLiquidReadingInk(false);
            Require(!k.LiquidReadingInk&&ReferenceEquals(k.Text,normalText)&&ReferenceEquals(k.Secondary,normalSecondary)&&ReferenceEquals(k.Muted,normalSecondary),"Original Windows ink not restored");
            if(reading&&effect==Effects.Glass)Require(selected<=184,"Liquid Regular reading film unexpectedly opaque");
            report.Add($"{style}/{(light?"Pearl":"Twilight")}/{effect}: regular {alpha}; reading {selected}; Windows unchanged");
        }
        var high=new Kit(Theme.Dark,Effects.Glass,Material.Hybrid,false,highContrast:true);
        high.SetLiquidReadingInk(true);
        Require(!high.LiquidReadingInk&&ReferenceEquals(PanelBackground(high,true,true,high.Accent),high.Raised)&&!high.Motion,"High Contrast fallback changed");
        report.Add($"PASS modeled minimum foreground contrast {worst:F3}:1 over deterministic RGB backgrounds; not physical DWM sampling");
        File.WriteAllLines(Path.Combine(directory,"reading-material-check.txt"),report);
    }

    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject{
        if(root is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var item in Children<T>(VisualTreeHelper.GetChild(root,i)))yield return item;
    }
    void Record(string name,string dir,params string[] required){
        UpdateLayout();var labels=Children<TextBlock>(frame).Select(t=>t.Text).ToArray();
        if(required.Any(s=>!labels.Contains(s)))throw new InvalidOperationException("Missing controls in "+name+": "+string.Join(", ",required.Where(s=>!labels.Contains(s))));
        const double scale=1.5;
        int w=(int)Math.Ceiling(frame.ActualWidth*scale),h=(int)Math.Ceiling(frame.ActualHeight*scale);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen()){
            var bounds=new Rect(0,0,frame.ActualWidth,frame.ActualHeight);
            var backdrop=Fade("8A7B91","68818A",0);backdrop.GradientStops.Add(new GradientStop(Kit.ColorOf("C8B3A1"),.5));backdrop.Freeze();
            dc.DrawRectangle(backdrop,null,bounds);
            dc.DrawRectangle(new VisualBrush(frame){Stretch=Stretch.Fill},null,bounds);
        }
        var image=new RenderTargetBitmap(w,h,96*scale,96*scale,PixelFormats.Pbgra32);
        image.Render(drawing);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using var file=File.Create(Path.Combine(dir,name+".png"));encoder.Save(file);
    }
    UIElement? SampleBlock(string key){
        static void Nop(){}
        TextBlock Percent(int n){var t=kit.Label(n+"%",13,kit.Secondary,600);t.HorizontalAlignment=HorizontalAlignment.Right;return t;}
        if(key=="network"||key=="bluetooth")return Tile(key=="network"?"\uE701":"\uE702",key=="network"?"Wi-Fi":"Bluetooth",key=="network"?"Подключено":"Включено",Nop,true);
        if(key=="quiet"||key=="night")return Quick(key=="quiet"?"Не беспокоить":"Ночной свет",key=="quiet"?"\uE708":"\uE706",key=="quiet"?"notifications":"nightlight");
        if(key=="brightness")return DisplaySection(kit.Slider("Яркость",48,_=>{}),Percent(48),Nop);
        if(key=="volume")return AudioSection(kit.Slider("Громкость",64,_=>{}),Percent(64),false,"Динамики",Nop,Nop,Nop);
        if(key=="media"){
            var art=new DrawingGroup{ClipGeometry=new RectangleGeometry(new Rect(0,0,64,64),8,8)};
            using(var g=art.Open()){
                g.DrawRectangle(Fade("ECA887","B66D71",47),null,new Rect(0,0,64,64));
                for(int i=0;i<4;i++){double r=53-i*9;g.DrawEllipse(Ink(new[]{"E6B7A0","B47D82","6E657F","33465E"}[i]),null,new Point(49,62),r,r);}
            }
            return PlayerSection(new DrawingImage(art),"Northern Lights","Glass Radio",IconButton("Назад","\uE892",Nop),
                IconButton("Пауза","\uE769",Nop),IconButton("Вперёд","\uE893",Nop),null,kit.Slider("Позиция",36,_=>{}),81,228);
        }
        return null;
    }
}