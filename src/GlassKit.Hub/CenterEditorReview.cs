using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlassKit.Hub;
sealed partial class Hub
{
    // Use real Hub controls without showing a window, connecting to the Dock or using SharedLook.Root.
    static int ReviewCenterEditor(string directory){
        Directory.CreateDirectory(directory);
        var root=Path.Combine(directory,"editor-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var rows=new List<string>();
        void Check(string name,bool value)=>rows.Add((value?"PASS ":"FAIL ")+name);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var sync=SynchronizationContext.Current;SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        static IEnumerable<Control> Controls(DependencyObject root){
            if(root is Control c)yield return c;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in Controls(VisualTreeHelper.GetChild(root,i)))yield return child;
        }
        try{
            foreach(var theme in new[]{Theme.Light,Theme.Dark}){
                string set=Path.Combine(root,theme.ToString());Directory.CreateDirectory(set);int opens=0;bool selected=false;
                var h=new Hub(new(Theme:theme,Motion:false),_=>{}){kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid)};
                var page=h.CenterPageFor(set,false,m=>selected=m,()=>opens++);
                var frame=new Border{Child=page,Padding=new(20),Background=h.kit.Raised,Width=628};
                void Arrange(){frame.Measure(new Size(628,double.PositiveInfinity));frame.Arrange(new Rect(0,0,628,frame.DesiredSize.Height));frame.UpdateLayout();}
                void Pump(){
                    var idle=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>idle.Continue=false));Dispatcher.PushFrame(idle);
                    var stop=Stopwatch.StartNew();
                    while(!page.IsEnabled&&stop.ElapsedMilliseconds<2500){
                        var loop=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>loop.Continue=false));
                        Dispatcher.PushFrame(loop);Thread.Sleep(2);
                    }
                    if(!page.IsEnabled)throw new TimeoutException("Profile editor save did not complete.");
                    Arrange();
                }
                Control Find(string id)=>Controls(frame).Single(c=>AutomationProperties.GetAutomationId(c)=="CenterLayout."+id);
                void Click(string id){((Button)Find(id)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
                void SaveImage(string name){
                    var bmp=new RenderTargetBitmap(628,(int)Math.Ceiling(frame.ActualHeight),96,96,PixelFormats.Pbgra32);
                    bmp.Render(frame);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using var fs=File.Create(Path.Combine(directory,name+".png"));png.Save(fs);
                }
                Arrange();Check(theme+" initial mode explicitly announced as Windows",AutomationProperties.GetItemStatus(Find("Windows"))=="Выбрана");
                Click("macOS");Check(theme+" selecting macOS edit mode invokes no shell/IPC/settings write",selected&&opens==0&&Directory.GetFiles(set).Length==0);
                Check(theme+" editor describes mode, keyboard focus target stable",AutomationProperties.GetHelpText(Find("macOS")).Contains("не меняется")&&Find("macOS").Focusable);
                Click("Up.volume");
                Check(theme+" real move applies only to macOS",Array.IndexOf(CenterOptions.Load(set,true).Order,"volume")==4&&Array.IndexOf(CenterOptions.Load(set,false).Order,"volume")==5);
                var toggle=(Button)Find("Show.media");var peer=UIElementAutomationPeer.CreatePeerForElement(toggle);
                ((IInvokeProvider)peer!.GetPattern(PatternInterface.Invoke)!).Invoke();Pump();
                Check(theme+" real UIA toggle hides only Mac player",!CenterOptions.Load(set,true).Has("media")&&CenterOptions.Load(set,false).Has("media"));
                SaveImage(theme+"MacEditor");Click("Windows");Check(theme+" switch rebinds visible controls to Windows",AutomationProperties.GetName(Find("Show.media")).EndsWith(h.kit.ToggleLabels.On,StringComparison.Ordinal));
                Click("Reset");Check(theme+" Windows reset never resets Mac",!CenterOptions.Load(set,true).Has("media"));
                Click("macOS");Click("Reset");Check(theme+" macOS reset restores seven ordered controls",CenterOptions.Load(set,true).Order.SequenceEqual(CenterOptions.Blocks)&&CenterOptions.Load(set,true).Hidden.Length==0);
                // Retained UIA peers may outlive their WPF row. A detached action must not
                // write the newly selected mode, even when both layouts had the same baseline.
                string profileFile=Path.Combine(set,"control-center-layouts-v2.json");
                Click("Windows");
                var stale=(Button)Find("Down.network");
                var stalePeer=UIElementAutomationPeer.CreatePeerForElement(stale);
                var staleInvoke=(IInvokeProvider)stalePeer!.GetPattern(PatternInterface.Invoke)!;
                Click("macOS");byte[] before=File.ReadAllBytes(profileFile);
                try{staleInvoke.Invoke();}catch(ElementNotEnabledException){}catch(ElementNotAvailableException){}
                Pump();
                Check(theme+" detached Windows UIA peer cannot edit Mac layout",File.ReadAllBytes(profileFile).SequenceEqual(before));
                Click("Reset");before=File.ReadAllBytes(profileFile);
                stale.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(theme+" detached Windows routed action cannot edit Mac layout",File.ReadAllBytes(profileFile).SequenceEqual(before));
                Click("Reset");Click("Windows");Click("Reset");

                // Same-mode redraws must invalidate old controls too, not just cross-mode controls.
                var oldToggle=(Button)Find("Show.media");
                Click("Up.volume");
                before=File.ReadAllBytes(profileFile);
                oldToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
                Check(theme+" detached same-mode action cannot overwrite new profile",File.ReadAllBytes(profileFile).SequenceEqual(before));
                h.Close();
            }
        }catch(Exception e){rows.Add("FAIL unexpected: "+e);}
        finally{SynchronizationContext.SetSynchronizationContext(sync);app.Shutdown();}
        File.WriteAllLines(Path.Combine(directory,"editor.txt"),rows);return rows.All(s=>s.StartsWith("PASS "))?0:1;
    }
}
