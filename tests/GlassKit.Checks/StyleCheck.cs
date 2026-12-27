using GlassKit;
using GlassKit.Core;
using GlassKit.Design;
using GlassKit.Hub;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class StyleCheck
{
    static IEnumerable<Button> Buttons(DependencyObject root){
        if(root is Button b)yield return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Buttons(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static void Check(bool success,string msg){if(!success)throw new InvalidOperationException(msg);}
    internal static void Run(string folder){
        Directory.CreateDirectory(folder);
        var profile=Path.Combine(folder,"test-appearance.json");
        var oldDock=System.Text.Json.JsonSerializer.Deserialize<BarPlan>("""{"AutoHideFloating":true,"ReserveSpace":false,"Widgets":false,"Tray":true,"Icon":34}""")!;
        Check(oldDock.AutoHideFloating&&!oldDock.ShowFloatingHandles&&oldDock.CenterPinHotkey==0&&!oldDock.Widgets&&oldDock.Tray&&oldDock.Icon==34,
            "Legacy Dock settings lost or passive indicators enabled unexpectedly.");
        using(var serialized=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(oldDock))){
            Check(serialized.RootElement.TryGetProperty("MacMode",out var mac)&&mac.ValueKind==System.Text.Json.JsonValueKind.False&&
                serialized.RootElement.TryGetProperty("KeepCenterVisible",out var keep)&&keep.ValueKind==System.Text.Json.JsonValueKind.False&&
                serialized.RootElement.TryGetProperty("MacKeyboardShortcuts",out var keys)&&keys.ValueKind==System.Text.Json.JsonValueKind.False,
                "New independent shell preferences must default off for old profiles.");
        }
        var shell=System.Text.Json.JsonSerializer.Deserialize<BarPlan>("""{"AutoHideFloating":true,"MacMode":true,"KeepCenterVisible":false}""")!;
        using(var serialized=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(shell))){
            Check(serialized.RootElement.TryGetProperty("MacMode",out var mac)&&mac.GetBoolean()&&
                serialized.RootElement.TryGetProperty("KeepCenterVisible",out var keep)&&!keep.GetBoolean(),"macOS mode and keep-center must persist independently.");
        }
        using(var serialized=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(oldDock))){
            Check(serialized.RootElement.TryGetProperty("Corners",out var corners)&&
                (corners.ValueKind==System.Text.Json.JsonValueKind.Null||!corners.GetProperty("Enabled").GetBoolean()),
                "Legacy Dock must never enable hot corners.");
        }
        var cornerProfile=System.Text.Json.JsonSerializer.Deserialize<BarPlan>("""{"MacMode":false,"Corners":{"Enabled":true,"DwellMs":600,"TopLeft":{"Action":1,"Modifier":2}}}""")!;
        using(var serialized=System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(cornerProfile))){
            var corners=serialized.RootElement.GetProperty("Corners");
            Check(corners.GetProperty("Enabled").GetBoolean()&&corners.GetProperty("DwellMs").GetInt32()==600&&
                corners.GetProperty("TopLeft").GetProperty("Action").GetInt32()==1&&corners.GetProperty("TopLeft").GetProperty("Modifier").GetInt32()==2&&
                corners.GetProperty("BottomRight").GetProperty("Action").GetInt32()==0,"Independent hot corner settings must round-trip.");
        }
        var opted=oldDock with{ShowFloatingHandles=true,CenterPinHotkey=2};
        Check(System.Text.Json.JsonSerializer.Deserialize<BarPlan>(System.Text.Json.JsonSerializer.Serialize(opted))==opted,
            "Edge-indicator setting failed round trip.");
        var legacy=SharedLook.Parse("""{"Theme":2,"Effects":2,"Motion":false,"Audio":false,"Dock":true}""");
        Check(legacy==new SharedLook(Theme.Dark,Effects.Glass,false,false,true,GlassStyle.Liquid),"Legacy fields changed.");
        Check(SharedLook.Parse("""{"Theme":1,"Effects":1,"Material":74}""")==new SharedLook(Theme.Light,Effects.Eco,Material:GlassStyle.Liquid),"Unknown style discarded existing fields.");
        foreach(var style in Enum.GetValues<GlassStyle>())
        foreach(var dark in new[]{false,true}){
            var t=dark?Theme.Dark:Theme.Light;
            var eco=new Kit(t,Effects.Eco,Material.Hybrid,style:style);
            var hc=new Kit(t,Effects.Glass,Material.Hybrid,highContrast:true,style:style);
            Check(eco.Solid&&!eco.Motion&&hc.Solid&&!hc.Motion&&hc.Shell==SystemColors.WindowBrush,"Unsafe fallback.");
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Hub(legacy,look=>look.SaveTo(profile)){ShowActivated=false,ShowInTaskbar=false,Width=1100,Height=820,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.Show();
        try{
            foreach(var variant in new[]{GlassStyle.Frosted,GlassStyle.Graphite,GlassStyle.Liquid}){
                window.UpdateLayout();
                var button=Buttons(window).Single(x=>AutomationProperties.GetName(x)==variant.ToString());
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Check(SharedLook.Parse(File.ReadAllText(profile))==legacy with{Material=variant},"Wrong saved style or changed other settings.");
                // Capture actual arranged WPF controls. DWM's external backdrop and caption glyphs are not part of this visual.
                var ui=(FrameworkElement)window.Content;
                var bitmap=new RenderTargetBitmap((int)Math.Ceiling(ui.ActualWidth),(int)Math.Ceiling(ui.ActualHeight),96,96,PixelFormats.Pbgra32);
                bitmap.Render(ui);
                var pixels=new int[bitmap.PixelWidth*bitmap.PixelHeight];bitmap.CopyPixels(pixels,4*bitmap.PixelWidth,0);
                Check(pixels.Distinct().Take(50).Count()==50,"Blank window.");
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var f=File.Create(Path.Combine(folder,variant+".png"));encoder.Save(f);
            }
            string? chosen=null;
            string? received=null;bool available=true;int invokes=0;
            var surface=window.LookPage(()=>chosen,path=>{received=path;invokes++;return available;});
            window.Content=surface;window.UpdateLayout();
            var pick=Buttons(surface).Single(x=>AutomationProperties.GetName(x)=="Выбрать файл…");
            void Click()=>pick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click();Check(invokes==0,"Cancelling picker launched preview.");
            chosen=@"\\example.invalid\glass\demo.pdf";Click();Check(invokes==0,"Network path routed from Hub.");
            chosen=@"E:\Glass fixtures\тест & (draft).txt";Click();Check(invokes==1&&received==chosen,"Click did not route exact selected path.");
            var info=LookLink.Command(@"E:\GlassKit\Look\GlassKit.Look.exe",chosen,-320,481);
            Check(!info.UseShellExecute&&info.FileName.EndsWith("GlassKit.Look.exe",StringComparison.Ordinal)&&info.Arguments==""&&
                info.ArgumentList.SequenceEqual(new[]{"--preview",chosen,"--anchor","-320","481"}),"Preview used shell or lost argument boundaries.");
            available=false;Click();Check(invokes==2,"Missing co-shipped viewer case not exercised.");
            Check(!LookLink.IsLocalCandidate(@"C:\demo.txt:stream")&&!LookLink.IsLocalCandidate("https://example.invalid/video.mp4")&&
                !LookLink.IsLocalCandidate(@"\\?\C:\demo.txt")&&!LookLink.IsLocalCandidate("relative.jpg"),"Implicit or non-local path passed.");
            int dropCalls=0;var dropPage=window.DropPage(()=>++dropCalls==1);window.Content=dropPage;window.UpdateLayout();
            var dropButton=Buttons(dropPage).Single(x=>AutomationProperties.GetName(x)=="Открыть Glass Drop");
            Check(dropCalls==0,"Drop page opened before explicit click.");dropButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));dropButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            const string shelfExe=@"E:\Glass acceptance\Drop\GlassKit.Drop.exe";
            Check(dropCalls==2&&DropLink.Locate(@"E:\Glass acceptance\Hub",p=>p==shelfExe)==shelfExe&&DropLink.Locate(@"E:\Glass acceptance\Dock",p=>false)==null,"Glass Drop launcher/explicit click failed.");
            Console.WriteLine("PASS Glass Drop Hub page, explicit action, missing module and local target.");
            int workspaceCalls=0;bool workspaceReady=true;
            var groups=window.WorkspacePage(()=>{workspaceCalls++;return workspaceReady;});
            window.Content=groups;window.UpdateLayout();
            var workspaceButton=Buttons(groups).Single(x=>AutomationProperties.GetName(x)=="Открыть Glass Workspace");
            Check(workspaceCalls==0,"Workspace page launched a process before click.");
            workspaceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            workspaceReady=false;workspaceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(workspaceCalls==2,"Workspace action failed.");
            const string bundled=@"E:\Glass acceptance\Workspace\GlassKit.Workspace.exe";
            var found=WorkspaceLink.Locate(@"E:\Glass acceptance\Hub",p=>p==bundled);
            Check(found==bundled&&WorkspaceLink.Locate(@"E:\Glass acceptance\Dock",p=>false)==null,"Invalid Workspace bundle lookup.");
            var show=WorkspaceLink.Command(bundled);Check(!show.UseShellExecute&&show.FileName==bundled&&show.ArgumentList.SequenceEqual(new[]{"--show"}),"Workspace command altered.");
            Console.WriteLine("PASS Workspace page is idle until clicked; Hub button, missing module and strictly local --show route.");
            const string overviewDeps="""{"runtimeTarget":{"name":".NETCoreApp,Version=v10.0"},"libraries":{"GlassKit.Workspace/0.1.2":{"type":"project"}},"targets":{".NETCoreApp,Version=v10.0":{"GlassKit.Workspace/0.1.2":{"runtime":{"GlassKit.Workspace.dll":{}}}}}}""";
            var overviewMeta=new System.Reflection.AssemblyName("GlassKit.Workspace, Version=0.1.2.0");
            Check(OverviewLink.Metadata(overviewMeta,overviewDeps)&&
                !OverviewLink.Metadata(new System.Reflection.AssemblyName("GlassKit.Workspace, Version=0.1.1.0"),overviewDeps)&&
                !OverviewLink.Metadata(new System.Reflection.AssemblyName("GlassKit.Workspace, Version=0.2.0.0"),overviewDeps)&&
                !OverviewLink.Metadata(new System.Reflection.AssemblyName("GlassKit.Other, Version=0.1.2.0"),overviewDeps)&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("/0.1.2","/0.1.1",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"project\"","\"package\"",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("GlassKit.Workspace.dll","Unknown.dll",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"libraries\":{","\"libraries\":{\"GlassKit.Workspace/0.1.1\":{},",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"libraries\":{","\"libraries\":{},\"libraries\":{",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"runtimeTarget\":{","\"runtimeTarget\":{},\"runtimeTarget\":{",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"type\":\"project\"","\"type\":\"package\",\"type\":\"project\"",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"runtime\":{","\"runtime\":{},\"runtime\":{",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"GlassKit.Workspace.dll\":{}","\"GlassKit.Workspace.dll\":null,\"GlassKit.Workspace.dll\":{}",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,overviewDeps.Replace("\"GlassKit.Workspace/0.1.2\":{","\"GlassKit.Workspace/0.1.2\":{},\"GlassKit.Workspace/0.1.2\":{",StringComparison.Ordinal))&&
                !OverviewLink.Metadata(overviewMeta,"broken")&&!OverviewLink.Metadata(overviewMeta,new string('x',1024*1024+1)),
                "Overview metadata accepted old, unrelated, incomplete, duplicate, malformed or oversized runtime.");
            var overviewFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase){bundled,
                Path.Combine(Path.GetDirectoryName(bundled)!,"GlassKit.Workspace.dll"),Path.Combine(Path.GetDirectoryName(bundled)!,"GlassKit.Workspace.deps.json"),
                Path.Combine(Path.GetDirectoryName(bundled)!,"GlassKit.Workspace.runtimeconfig.json")};
            int metadataReads=0;bool Capability(string path){metadataReads++;return path==bundled;}
            Check(OverviewLink.Locate(@"E:\Glass acceptance\Hub",overviewFiles.Contains,Capability)==bundled&&metadataReads==1&&
                OverviewLink.Locate(@"E:\Glass acceptance\Hub",overviewFiles.Contains,_=>false)==null,"Overview exact sibling/capability mismatch.");
            foreach(var missing in overviewFiles){
                Check(OverviewLink.Locate(@"E:\Glass acceptance\Hub",p=>p!=missing&&overviewFiles.Contains(p),Capability)==null&&metadataReads==1,"Incomplete Overview runtime reached metadata reader.");
            }
            int remoteProbes=0;
            Check(OverviewLink.Locate(@"\\example.invalid\share\Hub",_=>{remoteProbes++;return true;},Capability)==null&&metadataReads==1&&remoteProbes==0,"Nonlocal Overview runtime allowed or probed.");
            var overviewCommand=OverviewLink.OverviewCommand(bundled);
            Check(!overviewCommand.UseShellExecute&&overviewCommand.FileName==bundled&&overviewCommand.WorkingDirectory==Path.GetDirectoryName(bundled)&&
                overviewCommand.ArgumentList.SequenceEqual(new[]{"--overview"})&&show.ArgumentList.SequenceEqual(new[]{"--show"}),"Overview confused with Workspace route.");
            int overviewClicks=0;bool overviewReady=false;
            bool LaunchOverview(){overviewClicks++;return true;}
            var missingOverview=window.WorkspacePage(()=>true,()=>overviewReady,LaunchOverview);
            window.Content=missingOverview;window.UpdateLayout();
            var disabledOverview=Buttons(missingOverview).Single(x=>AutomationProperties.GetName(x)=="Открыть Glass Overview");
            Check(!disabledOverview.IsEnabled&&overviewClicks==0,"Missing Overview was enabled or launched on page load.");
            disabledOverview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(overviewClicks==0,"Even a routed click bypassed missing capability.");
            overviewReady=true;var availableOverview=window.WorkspacePage(()=>true,()=>overviewReady,LaunchOverview);
            window.Content=availableOverview;window.UpdateLayout();
            var overviewButton=Buttons(availableOverview).Single(x=>AutomationProperties.GetName(x)=="Открыть Glass Overview");
            Check(overviewButton.IsEnabled&&overviewClicks==0&&Buttons(availableOverview).Count(x=>AutomationProperties.GetName(x)=="Открыть Glass Workspace")==1,"Available Overview not separate/idle.");
            overviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));overviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(overviewClicks==1,"Overview explicit click missing or double click duplicated launch.");
            overviewReady=false;overviewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(overviewClicks==1&&!overviewButton.IsEnabled,"Overview capability loss after page load was ignored.");
            Console.WriteLine("PASS Overview exact paired runtime metadata, local --overview argument, old v1 unchanged, explicit independent Hub click with missing/revoked capability and debounce.");
            FeatureModuleCheck.Run(window);
            int cornerWrites=0;CornerPlan? savedCorners=null;
            var cornerCard=window.CornersCard(new CornerPlan(),plan=>{savedCorners=plan;cornerWrites++;});
            cornerCard.Width=590;cornerCard.HorizontalAlignment=HorizontalAlignment.Left;cornerCard.VerticalAlignment=VerticalAlignment.Top;
            var cardHost=new Border{Child=cornerCard,Background=new Kit(legacy.Theme,legacy.Effects,Material.Hybrid,legacy.Motion,style:GlassStyle.Liquid).Raised,
                Width=610,Padding=new Thickness(10),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};
            window.Content=cardHost;window.UpdateLayout();
            var cornerButtons=Buttons(cornerCard).ToArray();
            Check(cornerWrites==0&&cornerButtons.Count(b=>AutomationProperties.GetName(b).StartsWith("Действие · ",StringComparison.Ordinal))==4&&
                cornerButtons.Count(b=>AutomationProperties.GetName(b).StartsWith("Клавиша · ",StringComparison.Ordinal))==4,"Corner UI missing distinct accessible selectors or wrote configuration before click.");
            var cornerToggle=cornerButtons.Single(b=>AutomationProperties.GetName(b).StartsWith("Включить горячие углы ",StringComparison.Ordinal));
            cornerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(cornerWrites==1&&savedCorners is {Enabled:true,DwellMs:500}&&!savedCorners.Watches(),"Opt-in must not invent a default binding.");
            var capture=new RenderTargetBitmap(610,(int)Math.Ceiling(cardHost.ActualHeight),96,96,PixelFormats.Pbgra32);
            capture.Render(cardHost);var cornerPng=new PngBitmapEncoder();cornerPng.Frames.Add(BitmapFrame.Create(capture));
            using(var f=File.Create(Path.Combine(folder,"Glass-Corners-Settings.png")))cornerPng.Save(f);
            cornerToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(cornerWrites==2&&savedCorners is {Enabled:false},"Corner disable did not persist.");
            Console.WriteLine("PASS actual Hub Corners card: opt-in/out, accessible independent selectors, no default action; WPF capture.");
            Console.WriteLine("PASS actual Hub Look click: cancel, UNC, exact Unicode path, separate arguments, negative monitor and missing viewer.");
        }finally{window.Close();app.Shutdown();}
        Console.WriteLine("PASS legacy settings, unknown style, six fallback pairs, three real Hub button clicks and persisted settings; 3 WPF captures");
    }
}
