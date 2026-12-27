using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Core;
using GlassKit.Core.WorkspacePro;
using GlassKit.Design;
using GlassKit.WorkspacePro;

// Actual WPF controls + real P1 store, only injected fake capture. Normal
// Program and real Windows adapter are NOT compiled into this reviewer.
static class Program{
    static int checks;
    static void Check(bool yes,string label){if(!yes)throw new InvalidOperationException(label);Console.WriteLine("PASS "+label);checks++;}
    [STAThread] static int Main(string[] args){
        if(args.Length!=1)return 2;
        string allowed=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"artifacts","workspacepro-editor-review")),output=Path.GetFullPath(args[0]);
        if(!string.Equals(Path.GetDirectoryName(output),allowed,StringComparison.OrdinalIgnoreCase)||!Path.GetFileName(output).StartsWith("review-",StringComparison.Ordinal)||File.Exists(output)||Directory.Exists(output))return 2;
        for(DirectoryInfo? d=new(allowed);d!=null;d=d.Parent)if(d.Exists&&(d.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return 2;
        Directory.CreateDirectory(output);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        foreach(var theme in new[]{Theme.Light,Theme.Dark}){
            string prefix=theme==Theme.Light?"Pearl":"Twilight";string folder=Path.Combine(output,prefix+"-store");long now=100;var store=new WorkspaceProStore(folder,()=>now);
            var capture=new FakeCapture();var session=new EditorSession(store,capture,()=>"profile-demo",()=>now);using var view=new EditorView(session,theme,true);
            Check(session.Profiles.Length==0&&capture.Refreshes==0&&!Directory.Exists(folder),"empty actual library opens without any capture or file");
            Click(view,"Pro.RefreshWindows");Check(capture.Refreshes==1&&session.Inventory?.Candidates.Length==2&&!Directory.Exists(folder),"explicit fake metadata inventory, no save");
            Click(view,"Pro.Window.a");Click(view,"Pro.Window.b");Text(view,"Pro.Name","Разработка");
            capture.Stale=true;Click(view,"Pro.PrepareNew");Check(session.Edit==null&&!Directory.Exists(folder),"stale selected identity prevents whole-profile review");
            capture.Stale=false;Click(view,"Pro.RefreshWindows");Click(view,"Pro.Window.a");Click(view,"Pro.Window.b");Text(view,"Pro.Name","Разработка");Click(view,"Pro.PrepareNew");
            Check(session.Edit is {Operation:WorkspaceEditOperation.Create}&&session.Edit.After.Single().Slots.All(s=>s.Token==null&&s.LaunchProof==null)&&!Directory.Exists(folder),"typed capture creates reviewed v2 draft, no token/grant/write");
            var staleConfirm=Find<Button>(view,"Pro.Confirm");Shot(view,output,prefix+"-CaptureReview");now+=30001;view.RefreshExpiry();Check(!Find<Button>(view,"Pro.Confirm").IsEnabled&&!Directory.Exists(folder),"expired preview visibly disables save");Find<Button>(view,"Pro.Confirm").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(session.Edit!=null&&!Directory.Exists(folder),"disabled routed confirm cannot consume or save");Click(view,"Pro.Cancel");Check(session.Edit==null&&!Directory.Exists(folder),"cancel review leaves storage untouched");
            Click(view,"Pro.RefreshWindows");Click(view,"Pro.Window.a");Click(view,"Pro.Window.b");Text(view,"Pro.Name","Разработка");var staleName=Find<TextBox>(view,"Pro.Name");Click(view,"Pro.PrepareNew");staleName.Text="DETACHED";staleConfirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(session.Edit!=null&&!Directory.Exists(folder),"detached confirm cannot approve newer review");Click(view,"Pro.Confirm");
            var disk=store.Read();Check(disk.Profiles.Single().Name=="Разработка"&&disk.Profiles.Single().Slots.Length==2&&session.SelectedId=="profile-demo","actual explicit confirm persisted typed profile");
            Check(!File.ReadAllText(store.FilePath).Contains("TEST CAPTION",StringComparison.Ordinal)&&!File.ReadAllText(store.FilePath).Contains("hwnd",StringComparison.OrdinalIgnoreCase),"transient captions/window handles absent from disk");
            Click(view,"Pro.RefreshWindows");Check(session.GeometryRows.Length==2&&session.GeometryRows.All(x=>x.Target!=null)&&session.GeometryRows.All(x=>!x.Fallback),"read-only target projection on exact current fixture monitor");
            capture.DifferentMonitor=true;Click(view,"Pro.RefreshWindows");Check(session.GeometryRows.All(x=>x.Target==null),"unstable monitor identity never auto maps");
            Click(view,"Pro.Fallback");Check(session.GeometryRows.All(x=>x.Target!=null&&x.Fallback),"explicit fallback projects only geometry, no execution");Shot(view,output,prefix+"-FallbackPreview");
            Text(view,"Pro.Name","Вечер");Click(view,"Pro.Rename");Check(store.Read().Profiles.Single().Name=="Разработка"&&session.Edit?.Operation==WorkspaceEditOperation.Rename,"rename review read only");Click(view,"Pro.Confirm");
            Check(store.Read().Profiles.Single().Name=="Вечер","rename exact existing ID persisted");Click(view,"Pro.Undo");Check(store.Read().Profiles.Single().Name=="Разработка","owned revision Undo through actual control");
            Click(view,"Pro.Delete");Click(view,"Pro.Cancel");Check(store.Read().Profiles.Length==1,"delete cancelled");Click(view,"Pro.Delete");Click(view,"Pro.Confirm");Check(store.Read().Profiles.IsEmpty,"explicit delete removes selected v2 profile only");
        }
        app.Shutdown();Console.WriteLine($"RESULT {checks} PASS_PRIVATE_EDITOR_ONLY");return 0;
    }
    static void Layout(EditorView v){var s=new Size(1140,760);v.Root.Measure(s);v.Root.Arrange(new Rect(s));v.Root.UpdateLayout();}
    static IEnumerable<T> Desc<T>(DependencyObject source)where T:DependencyObject{if(source is T item)yield return item;for(int i=0;i<VisualTreeHelper.GetChildrenCount(source);i++)foreach(var n in Desc<T>(VisualTreeHelper.GetChild(source,i)))yield return n;}
    static T Find<T>(EditorView v,string id)where T:DependencyObject{Layout(v);return Desc<T>(v.Root).Single(x=>AutomationProperties.GetAutomationId(x)==id);}
    static void Click(EditorView v,string id){var b=Find<Button>(v,id);if(!b.IsEnabled)throw new InvalidOperationException("disabled "+id);b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Layout(v);}
    static void Text(EditorView v,string id,string text)=>Find<TextBox>(v,id).Text=text;
    static void Shot(EditorView v,string output,string filename){Layout(v);var bitmap=new RenderTargetBitmap(1710,1140,144,144,PixelFormats.Pbgra32);bitmap.Render(v.Root);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));using var f=new FileStream(Path.Combine(output,filename+".png"),FileMode.CreateNew,FileAccess.Write);enc.Save(f);Check(f.Length>5000,"actual WPF frame "+filename);}
    sealed class FakeCapture:IReadOnlyCaptureSource{
        public int Refreshes;public bool Stale,DifferentMonitor;CaptureInventory? active;
        public CaptureInventory Refresh(){Refreshes++;var m=new WorkspaceMonitor(DifferentMonitor?"other":"primary",new(0,0,3440,1400),true);var a=new CaptureCandidate("a","TEST Editor","TEST CAPTION A",new(m.Id,m.Work,new(100,50,1600,1300),WorkspaceWindowState.Normal));var b=new CaptureCandidate("b","TEST Terminal","TEST CAPTION B",new(m.Id,m.Work,new(1650,50,3300,1300),WorkspaceWindowState.Normal));return active=new(Guid.NewGuid(),[a,b],[m],false,"Synthetic observer only");}
        public CaptureResult Capture(CaptureInventory inventory,IReadOnlyList<string> selected,string id,string name,string? windowsStudio,string? macStudio){if(Stale||!ReferenceEquals(active,inventory))return new(null,"Stale readback");active=null;var slots=selected.Select((key,i)=>new WorkspaceSlot("slot-"+(i+1),new string(i==0?'A':'B',64),null,inventory.Candidates.Single(c=>c.Id==key).Layout)).ToImmutableArray();return new(new(id,name,slots,windowsStudio,macStudio),"Synthetic exact readback");}
    }
}
