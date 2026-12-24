using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Design;
using Key=System.Windows.Input.Key;
using Button=System.Windows.Controls.Button;

namespace GlassKit.Dock.Search;

sealed partial class LauncherWindow
{
    // Explicit synthetic visual regression, uses the real production launcher
    // WPF tree offscreen. Never start, load, or query the actual coordinator.
    internal static int ReviewSearchVisual(string directory){
        Directory.CreateDirectory(directory);
        var app=new System.Windows.Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var log=new List<string>();bool all=true;
        void Check(string name,bool valid){log.Add((valid?"PASS ":"FAIL ")+name);all&=valid;}
        var sample=new[]{new Hit("apps","Калькулятор","Приложение",@"Q:\Fixture\calc.exe","\uECAA"),
            new Hit("settings","Настройки экрана","Системные параметры","display","\uE713"),
            new Hit("files","Конспект.txt","Документ",@"Q:\Fixture\notes.txt","\uE8A5"),
            new Hit("glass","Glass Control Center","Быстрые настройки","control","\uE713")};
        try{
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                string label=theme==Theme.Dark?"Twilight":"Pearl";
                var w=new LauncherWindow(_=>throw new InvalidOperationException("No launch in fixture"),false,_=>null){ShowActivated=false,ShowInTaskbar=false,Topmost=false};
                try{
                    w.kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);w.prefs=new LauncherOptions{History=false};
                    w.BuildSearchSurface();w.opened=true;w.Display([],"");
                    void Render(string state,int width=664){
                        int height=(int)Math.Ceiling(w.goal);
                        var view=w.frame;view.Measure(new Size(width,height));view.Arrange(new System.Windows.Rect(0,0,width,height));view.UpdateLayout();view.Measure(new Size(width,height));view.Arrange(new System.Windows.Rect(0,0,width,height));
                        var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){
                            var background=new LinearGradientBrush(Color.FromRgb(161,170,194),Color.FromRgb(217,180,158),28);
                            dc.DrawRectangle(background,null,new System.Windows.Rect(0,0,width+80,height+80));
                            dc.DrawRoundedRectangle(new VisualBrush(view){Stretch=Stretch.Fill},null,new System.Windows.Rect(40,40,width,height),w.frame.CornerRadius.TopLeft,w.frame.CornerRadius.TopLeft);
                        }
                        var bmp=new RenderTargetBitmap(width+80,height+80,96,96,PixelFormats.Pbgra32);bmp.Render(visual);
                        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));using var fs=File.Create(Path.Combine(directory,$"Launcher-{label}-{state}.png"));encoder.Save(fs);
                    }
                    static IEnumerable<T> Tree<T>(DependencyObject v) where T:DependencyObject{
                        if(v is T t)yield return t;
                        for(int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++)foreach(var child in Tree<T>(VisualTreeHelper.GetChild(v,i)))yield return child;
                    }
                    Render("Empty");
                    Check(label+" empty is a compact single line",w.goal==62&&w.root.Children.Count==2&&w.results.Children.Count==0&&w.placeholder.Text=="Поиск"&&
                        !Tree<TextBlock>(w.root).Any(t=>t.Text=="Поиск Windows"));
                    Check(label+" input remains keyboard-focusable with accessible full purpose",w.query.Focusable&&AutomationProperties.GetName(w.query)=="Поиск приложений, файлов и команд"&&w.query.MaxLength==512);
                    Check(label+" search emblem no longer has a filled icon chip",!Tree<Border>(w.root.Children[0] as DependencyObject??w.root).Any(b=>b.Width==42&&b.Height==42&&b.Background!=null));
                    Check(label+" one subtle glass shell, no border inside field",w.frame.CornerRadius.TopLeft>=16&&w.query.Background==Brushes.Transparent&&w.query.BorderThickness==new Thickness(0));
                    // No TextChanged provider call. Publish only synthetic fixture results.
                    w.opened=false;w.query.Text="настройки";w.UpdateQueryChrome();w.opened=true;w.Display(sample,"");Render("Results");
                    Check(label+" expanded shell is compact and all results remain in original order",w.goal<350&&w.hits.SequenceEqual(sample)&&Tree<Button>(w.results).Count(b=>sample.Any(h=>h.Title==AutomationProperties.GetName(b)))==sample.Length);
                    Check(label+" query placeholder is hidden and clear action appears on input",w.placeholder.Visibility!=Visibility.Visible&&w.clear.Visibility==Visibility.Visible);
                    // Real key handler on a hidden test HWND: no operating system input, launch or focus transfer.
                    var hwnd=new WindowInteropHelper(w).EnsureHandle();var source=HwndSource.FromHwnd(hwnd)!;
                    if(Keyboard.Modifiers==ModifierKeys.None){
                        var down=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Down){RoutedEvent=Keyboard.PreviewKeyDownEvent};w.Keys(w,down);
                        Check(label+" Down selects next actual result",down.Handled&&w.selected==1);
                        var tab=new KeyEventArgs(Keyboard.PrimaryDevice,source,0,Key.Tab){RoutedEvent=Keyboard.PreviewKeyDownEvent};w.Keys(w,tab);
                        Check(label+" Tab switches real available action without launching",tab.Handled&&w.action==1);
                    }
                    Check(label+" selected result retains visible selection and action",Tree<Button>(w.results).Any(b=>AutomationProperties.GetName(b)==sample[w.selected].Title&&ReferenceEquals(b.Background,w.kit.Selection)));
                    w.Width=380;w.Draw();Render("Narrow",380);
                    Check(label+" narrow footer keeps Esc and action hints",Tree<TextBlock>(w.results).Any(t=>t.Text=="↑↓  Выбор   Tab   ↵   Esc"));
                    w.Width=664;
                    w.Display([],"Поиск…");Render("Pending");Check(label+" empty-query-pending panel shows status without fake hits",w.hits.Length==0&&Tree<TextBlock>(w.results).Any(t=>t.Text=="Поиск…")&&w.goal==103);
                    w.Display([],"");Render("NoResults");Check(label+" no-result state is truthful and compact",w.hits.Length==0&&Tree<TextBlock>(w.results).Any(t=>t.Text=="Ничего не найдено")&&w.goal==103);
                    w.opened=false;w.query.Clear();w.UpdateQueryChrome();w.opened=true;w.Display([],"");Render("Restored");
                    Check(label+" clearing search collapses to same compact form",w.goal==62&&w.results.Children.Count==0&&w.placeholder.Visibility==Visibility.Visible);
                }finally{w.opened=false;w.Close();}
            }
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                var w=new LauncherWindow(_=>throw new InvalidOperationException("No launch in fixture"),false,_=>null);
                try{
                    w.kit=new(theme,Effects.Eco,Material.Hybrid,false,style:GlassStyle.Liquid);w.BuildSearchSurface();
                    Check($"{theme} Eco solid fallback preserves opaque shell",w.kit.Solid&&ReferenceEquals(w.frame.Background,w.kit.Raised));
                    w.kit=new(theme,Effects.Glass,Material.Hybrid,false,highContrast:true,style:GlassStyle.Liquid);w.BuildSearchSurface();
                    Check($"{theme} high contrast keeps opaque system background and border",w.kit.Contrast&&ReferenceEquals(w.frame.Background,SystemColors.WindowBrush)&&ReferenceEquals(w.frame.BorderBrush,SystemColors.WindowTextBrush));
                }finally{w.Close();}
            }
        }catch(Exception e){log.Add("ERROR "+e);all=false;}
        log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(directory,"LauncherVisualChecks.txt"),log);return all?0:6;
    }
}
