using System.IO;
using System.Windows.Media.Imaging;

namespace GlassKit.Clipboard;
internal static class Review{
    internal static int Run(string directory){
        Directory.CreateDirectory(directory);
        var checks=new List<string>();
        void Check(string name,bool ok){checks.Add($"{(ok?"PASS":"FAIL")}  {name}");}
        var history=new History();var a=history.Add(new(){Text="design.example/pult"})!;
        var same=history.Add(new(){Text="design.example/pult"});Check("dedupe",ReferenceEquals(a,same)&&history.Items.Count==1);
        a.Pinned=true;Check("pin filter",history.Filter("DESIGN",true).Single()==a&&history.Filter("absent",false).Count()==0);
        for(int i=0;i<60;i++)history.Add(new(){Text="synthetic-"+i});
        Check("bounded count and pinned retention",history.Items.Count==History.Limit&&history.Items.Contains(a));
        Check("oversize rejected",history.Add(new(){Text=new string('x',History.MaxChars+1)})==null);
        var json=new Clip{Text="{\"name\":\"GlassKit\",\"stage\":4}"};Check("JSON formatted",json.Json()?.Contains('\n')==true);
        Check("JSON field copy value",json.Fields().First().Value=="GlassKit");
        Check("JSON leading NBSP",new Clip{Text="\u00a0{\"ok\":true}"}.Fields().Single().Value=="true");
        var sample=new Clip{Text="Собрать прототип карточки\n\nРазделить список и просмотр. Проверить состояния фокуса и читаемость.",Pinned=true};
        foreach(var style in new[]{GlassStyle.Liquid,GlassStyle.Frosted,GlassStyle.Graphite}){
            var w=new Inspector(new SharedLook(Theme:Theme.Dark,Material:style));
            w.Seed(new Clip{Text="dotnet build -c Release"},json,new Clip{Text="https://design.example/pult"},sample);
            var view=(FrameworkElement)w.Content;
            view.Measure(new Size(890,545));view.Arrange(new Rect(0,0,890,545));view.UpdateLayout();
            Check("window and header share the Glass Clipboard mark",IconCheck.Matches(w,view));
            var target=new RenderTargetBitmap(890,545,96,96,PixelFormats.Pbgra32);target.Render(view);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(target));
            using(var f=File.Create(Path.Combine(directory,$"Clipboard-{style}.png")))png.Save(f);
            static IEnumerable<Button> Buttons(DependencyObject obj){
                if(obj is Button b)yield return b;
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++)foreach(var c in Buttons(VisualTreeHelper.GetChild(obj,i)))yield return c;
            }
            Button? Named(string title)=>Buttons(view).FirstOrDefault(b=>System.Windows.Automation.AutomationProperties.GetName(b)==title);
            if(style==GlassStyle.Liquid){
                Named("Открепить")?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));view.UpdateLayout();
                var pin=Named("Закрепить на сеанс");Check("session lifetime visible before pin",!sample.Pinned&&pin!=null);
                pin?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));view.UpdateLayout();
                Check("session pin toggled by actual button",sample.Pinned&&Named("Открепить")!=null);
            }
            w.Close();Check("synthetic render "+style,true);
        }
        File.WriteAllLines(Path.Combine(directory,"clipboard-review.txt"),checks.Prepend("Synthetic-only: no access to the Windows clipboard; no clipboard API interoperability test."));
        return checks.Any(s=>s.StartsWith("FAIL"))?1:0;
    }
}
