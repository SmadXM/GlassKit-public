using GlassKit.Actions;
using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassKit.ActionsModuleReview;

internal static class Program{
    const int Width=1000,Height=760;
    [STAThread] static int Main(string[] args){
        if(args.Length!=1)return 2;
        string root=Path.GetFullPath(Path.Combine("artifacts","actions-module-review"));
        string output=Path.GetFullPath(args[0]);
        if(!string.Equals(Path.GetDirectoryName(output),root,StringComparison.OrdinalIgnoreCase)||Directory.Exists(output)||File.Exists(output)||
           !Path.GetFileName(output).StartsWith("review-",StringComparison.Ordinal))return 2;
        string? existing=root;while(existing!=null&&!Directory.Exists(existing))existing=Path.GetDirectoryName(existing);
        if(existing==null)return 2;
        for(DirectoryInfo? d=new(existing);d!=null;d=d.Parent)
            if((d.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return 2;
        Directory.CreateDirectory(output);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var log=new List<string>();bool ok=true;int passed=0;
        void Require(bool good,string title){log.Add((good?"PASS ":"FAIL ")+title);if(!good)ok=false;else passed++;}
        try{
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                string prefix=theme==Theme.Dark?"Twilight":"Pearl";
                var kit=new Kit(theme,Effects.Eco,Material.Hybrid,false,style:GlassStyle.Liquid);
                if(kit.Dark!=(theme==Theme.Dark))throw new InvalidOperationException("High contrast overrides paired theme fixture");
                string privateStore=Path.Combine(output,prefix+"-private-store");Directory.CreateDirectory(privateStore);
                string file=Path.Combine(privateStore,RecipeStore.DataFileName);
                long now=100;var provider=new FakeRoutes();var store=new RecipeStore(privateStore,()=>now);
                var session=new ActionsSession(store,provider,()=>now);
                using var pane=new ActionsPane(kit,session,true);pane.Initialize();
                void Check(bool state,string text)=>Require(state,prefix+" "+text);
                void Shot(string name){
                    var raster=Capture(pane,Path.Combine(output,prefix+"-"+name+".png"));
                    Check(raster.Pixels>Width*Height/4,"real nonempty WPF frame "+name+" "+raster.Sha);
                }
                Check(session.Available&&session.Recipes.Count==0&&!File.Exists(file)&&provider.Calls.Count==0,"empty library no preseed/write or call");
                Find<TextBox>(pane,"actions:name").Text="Рабочий стол";
                Click(pane,"actions:add");Click(pane,"actions:add-kind:OpenWorkspace");Click(pane,"actions:add");
                Click(pane,"actions:add-kind:OpenMixer");Click(pane,"actions:add");
                Check(pane.Draft.Count==3&&pane.Dirty&&!Find<Button>(pane,"actions:preview-run").IsEnabled&&!File.Exists(file),"unsaved typed draft cannot execute");
                var selectedChip=Find<Button>(pane,"actions:add-kind:OpenMixer");var otherChip=Find<Button>(pane,"actions:add-kind:OpenDrop");
                Check(!Tree<ComboBox>(pane).Any()&&selectedChip.Background==kit.Selection&&otherChip.Background==kit.CardFill,"shared themed chips replace OS dropdown");
                Shot("01-Editor");
                Click(pane,"actions:preview-edit");
                Check(session.Edit is {Operation:RecipeEditOperation.Create}&&!File.Exists(file)&&provider.Calls.Count==0,"edit preview reads only");
                Shot("02-EditPreview");Click(pane,"actions:cancel");
                Check(session.Edit==null&&pane.Dirty&&!File.Exists(file),"actual Cancel keeps draft and writes nothing");
                Click(pane,"actions:preview-edit");now+=30001;pane.RefreshCountdown();
                Check(!Find<Button>(pane,"actions:confirm-edit").IsEnabled&&!File.Exists(file),"expired edit cannot save");Click(pane,"actions:cancel");
                Click(pane,"actions:preview-edit");Click(pane,"actions:confirm-edit");
                Check(File.Exists(file)&&store.Read().Recipes.Single().Steps.SequenceEqual(pane.Draft)&&pane.SelectedName=="Рабочий стол"&&!pane.Dirty&&provider.Calls.Count==0,"actual confirm persists exact typed recipe");
                Click(pane,"actions:down:0");
                Check(pane.Dirty&&pane.Draft[0].Kind==RecipeKind.OpenWorkspace&&!Find<Button>(pane,"actions:preview-run").IsEnabled,"reorder dirty draft cannot run");
                Click(pane,"actions:reset");Check(!pane.Dirty&&pane.Draft[0].Kind==RecipeKind.OpenDrop,"explicit draft reset restores persisted order");
                Find<TextBox>(pane,"actions:name").Text="Утро";
                Check(!Find<Button>(pane,"actions:preview-edit").IsEnabled&&Find<Button>(pane,"actions:rename").IsEnabled,"rename distinct from save");
                Click(pane,"actions:rename");Check(session.Edit is {Operation:RecipeEditOperation.Rename}&&store.Read().Recipes[0].Name=="Рабочий стол","rename preview no write");
                Click(pane,"actions:confirm-edit");Check(store.Read().Recipes[0].Name=="Утро"&&!pane.Dirty,"rename committed and selected");
                Click(pane,"actions:preview-run");
                Check(session.Run is {CanExecute:false}&&!Find<Button>(pane,"actions:confirm-run").IsEnabled&&provider.Calls.Count==0,"required unsupported mixer blocks first action");
                Shot("03-Blocked");Click(pane,"actions:cancel");
                Click(pane,"actions:policy:2");Click(pane,"actions:preview-edit");Click(pane,"actions:confirm-edit");
                Check(store.Read().Recipes[0].Steps[2].Failure==RecipeFailure.Skip&&!pane.Dirty,"explicit save persists policy");
                Click(pane,"actions:preview-run");
                Check(session.Run is {CanExecute:true}&&provider.Calls.Count==0,"saved recipe previews before dispatch");
                Shot("04-RunPreview");Click(pane,"actions:cancel");Check(provider.Calls.Count==0,"cancel run no call");
                Click(pane,"actions:preview-run");now+=30001;pane.RefreshCountdown();
                Check(!Find<Button>(pane,"actions:confirm-run").IsEnabled&&provider.Calls.Count==0,"expired run disables confirm");Click(pane,"actions:cancel");
                Click(pane,"actions:preview-run");Click(pane,"actions:confirm-run");
                var result=session.Result;
                Check(result is {Outcome:RecipeOutcome.CompletedWithSkips}&&provider.Calls.SequenceEqual(new[]{RecipeKind.OpenDrop,RecipeKind.OpenWorkspace})&&
                    result.Rows[0].Status==RecipeStepStatus.RequestSent&&result.Rows[2].Status==RecipeStepStatus.Skipped,"actual confirm typed fake route: requests and skip distinct");
                Shot("05-Skipped");Click(pane,"actions:back");provider.Calls.Clear();
                // The unavailable optional mixer is already Skipped in preflight.
                // Add a genuinely runnable later step to test the cascade stop.
                Click(pane,"actions:add-kind:OpenDrop");Click(pane,"actions:add");
                Click(pane,"actions:preview-edit");Click(pane,"actions:confirm-edit");
                Check(store.Read().Recipes.Single().Steps.Select(x=>x.Kind).SequenceEqual(
                    new[]{RecipeKind.OpenDrop,RecipeKind.OpenWorkspace,RecipeKind.OpenMixer,RecipeKind.OpenDrop})&&provider.Calls.Count==0,
                    "persisted fourth runnable step for partial-stop test, no dispatch");
                provider.FailWorkspace=true;
                Click(pane,"actions:preview-run");
                var partialOffer=session.Run;
                Check(partialOffer is {CanExecute:true}&&partialOffer.Rows.Count==4&&partialOffer.Rows[3].Probe.Available&&provider.Calls.Count==0,
                    "later fourth step is actually available before dispatch");
                Click(pane,"actions:confirm-run");result=session.Result;
                Check(result is {Outcome:RecipeOutcome.Partial}&&provider.Calls.SequenceEqual(new[]{RecipeKind.OpenDrop,RecipeKind.OpenWorkspace})&&
                    result.Rows.Select(x=>x.Status).SequenceEqual(new[]{RecipeStepStatus.RequestSent,RecipeStepStatus.Unconfirmed,RecipeStepStatus.Skipped,RecipeStepStatus.NotRun}),
                    "unconfirmed stops later available route; optional preflight skip stays skipped; calls="+string.Join(",",provider.Calls)+
                    "; rows="+(result==null?"none":string.Join(",",result.Rows.Select(x=>x.Status))));
                Shot("06-Partial");Click(pane,"actions:back");provider.Calls.Clear();provider.FailWorkspace=false;
                // External modification of the private fixture bytes only.
                Click(pane,"actions:preview-run");var raw=File.ReadAllBytes(file);
                File.WriteAllBytes(file,raw.Concat(new byte[]{32,10}).ToArray());Click(pane,"actions:confirm-run");
                Check(session.Result is {Outcome:RecipeOutcome.NotCurrent}&&session.NeedsRefresh&&provider.Calls.Count==0,"saved revision drift after preview blocks all route dispatch");
                Click(pane,"actions:reload");Check(session.Available&&!pane.Dirty,"explicit refresh recovers");
                raw=File.ReadAllBytes(file);File.WriteAllBytes(file,raw.Concat(new byte[]{32}).ToArray());
                Click(pane,"actions:preview-run");
                Check(session.Run==null&&session.NeedsRefresh&&provider.Calls.Count==0,"stale saved reference before preview refused");
                Click(pane,"actions:reload");Click(pane,"actions:delete");
                Check(session.Edit is {Operation:RecipeEditOperation.Delete}&&store.Read().Recipes.Count==1,"delete preview leaves saved recipe");Click(pane,"actions:cancel");
                Check(store.Read().Recipes.Count==1,"delete decline preserved");
                Click(pane,"actions:delete");Click(pane,"actions:confirm-edit");
                Check(File.Exists(file)&&store.Read().Recipes.Count==0&&!pane.Dirty&&provider.Calls.Count==0,"confirmed last delete writes valid empty v1");
                byte[] bad=[123,125];File.WriteAllBytes(file,bad);Click(pane,"actions:reload");
                Check(!session.Available&&!Find<Button>(pane,"actions:preview-edit").IsEnabled&&File.ReadAllBytes(file).AsSpan().SequenceEqual(bad),"unknown private store read-only, no silently repaired content");
            }
        }catch(Exception e){log.Add("FAIL "+e);ok=false;}
        log.Add($"TOTAL {passed} PASS; LIMIT WPF offscreen actual pane/controller and real isolated NTFS library; only synthetic typed provider, no real modules, native backdrop or actual settings.");
        log.Add(ok?"RESULT PASS":"RESULT FAIL");
        File.WriteAllLines(Path.Combine(output,"ActionsModuleChecks.txt"),log);
        return ok?0:1;
    }
    static void Layout(ActionsPane pane){pane.Width=Width;pane.Height=Height;pane.Measure(new Size(Width,Height));pane.Arrange(new Rect(0,0,Width,Height));pane.UpdateLayout();}
    static IEnumerable<T> Tree<T>(DependencyObject node) where T:DependencyObject{
        if(node is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)foreach(var child in Tree<T>(VisualTreeHelper.GetChild(node,i)))yield return child;
    }
    static T Find<T>(ActionsPane pane,string id) where T:DependencyObject{
        Layout(pane);return Tree<T>(pane).Single(x=>AutomationProperties.GetAutomationId(x)==id);
    }
    static void Click(ActionsPane pane,string id){
        var b=Find<Button>(pane,id);if(!b.IsEnabled)throw new InvalidOperationException("Unexpected disabled control "+id);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));Layout(pane);
    }
    static (int Pixels,string Sha) Capture(ActionsPane pane,string path){
        Layout(pane);var bitmap=new RenderTargetBitmap(Width,Height,96,96,PixelFormats.Pbgra32);bitmap.Render(pane);
        var pixels=new byte[Width*Height*4];bitmap.CopyPixels(pixels,Width*4,0);int visible=0;for(int i=3;i<pixels.Length;i+=4)if(pixels[i]!=0)visible++;
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))encoder.Save(stream);
        using var check=File.OpenRead(path);return(visible,Convert.ToHexString(SHA256.HashData(check)));
    }
    sealed class FakeRoutes:IRecipeRoutes{
        public readonly List<RecipeKind> Calls=[];
        public bool FailWorkspace;
        public RecipeProbe Probe(RecipeStep step)=>step.Kind switch{
            RecipeKind.OpenDrop=>RecipeProbe.Ready("Открыть Glass Drop","fixture/drop"),
            RecipeKind.OpenWorkspace=>RecipeProbe.Ready("Открыть Glass Workspace","fixture/workspace"),
            _=>RecipeProbe.Missing("Маршрут недоступен")};
        public RecipeDispatch Dispatch(RecipeStep step,string expectedProof){
            var offer=Probe(step);if(!offer.Available||offer.Proof!=expectedProof)return new(RecipeDispatchStatus.Unavailable,"Условия изменились");
            Calls.Add(step.Kind);return step.Kind==RecipeKind.OpenWorkspace&&FailWorkspace?
                new(RecipeDispatchStatus.Unconfirmed,"Тестовый запрос не подтверждён"):new(RecipeDispatchStatus.RequestSent,"Тестовый запрос открытия отправлен");
        }
    }
}
