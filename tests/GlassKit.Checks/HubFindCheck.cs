using GlassKit.Core;
using GlassKit.Hub;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class HubFindCheck{
    static IEnumerable<T> Tree<T>(DependencyObject root) where T:DependencyObject{
        if(root is T value)yield return value;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Tree<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static void Check(bool test,string message){if(!test)throw new InvalidOperationException(message);}
    internal static void Run(string output){
        Directory.CreateDirectory(output);int saves=0;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var window=new Hub(new(Theme.Dark,Effects.Glass),_=>saves++){Width=1060,Height=690,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=SystemParameters.VirtualScreenLeft-2400,Top=SystemParameters.VirtualScreenTop};
        window.Show();
        try{
            TextBox Find()=>Tree<TextBox>(window).FirstOrDefault(t=>AutomationProperties.GetName(t)=="Найти настройку")??throw new InvalidOperationException("Нет поиска по настройкам Hub.");
            string[] Hits()=>Tree<Button>(window).Select(AutomationProperties.GetName).Where(n=>n.StartsWith("Перейти: ")).ToArray();
            void Query(string value){Find().Text=value;window.UpdateLayout();}
            Query("МИКРОФОН");Check(Hits().Any(x=>x.Contains("Пункт управления")),"Синоним микрофона не найден");
            Query("auto hide");Check(Hits().FirstOrDefault()?.Contains("Автоскрытие")==true,"English terms/autohide ranking");
            Query("скрытых панелей");Check(Hits().Any(x=>x.Contains("полоски",StringComparison.OrdinalIgnoreCase)),"Multiword query");
            Query("dock");Check(Hits().Length>1&&Hits().Length==Hits().Distinct().Count(),"Repeated or missing settings");
            var ui=(FrameworkElement)window.Content;var img=new RenderTargetBitmap((int)ui.ActualWidth,(int)ui.ActualHeight,96,96,PixelFormats.Pbgra32);
            img.Render(ui);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(img));using(var f=File.Create(Path.Combine(output,"HubSettingsSearch.png")))png.Save(f);
            Query("a_nonexistent_setting_67419");Check(Hits().Length==0&&Tree<TextBlock>(window).Any(t=>t.Text=="Настроек не найдено"),"Empty results");
            var k=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};Find().RaiseEvent(k);window.UpdateLayout();
            Check(k.Handled&&Find().Text=="","Escape failed to clear query in this Hub.");
            Query("перламутр");var enter=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),0,Key.Enter){RoutedEvent=Keyboard.PreviewKeyDownEvent};
            Find().RaiseEvent(enter);window.UpdateLayout();Check(enter.Handled&&Find().Text=="","Enter failed to navigate default result");
            Query("материал");var hit=Tree<Button>(window).Single(x=>AutomationProperties.GetName(x)=="Перейти: Материал панелей");
            hit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            Check(Find().Text==""&&Tree<Button>(window).Any(x=>AutomationProperties.GetName(x)=="Frosted"),"Navigation did not open real Appearance page");
            Query("буфер");var cb=Tree<Button>(window).First(x=>AutomationProperties.GetName(x)=="Перейти: История буфера на сеанс");cb.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));window.UpdateLayout();
            Check(Tree<Button>(window).Any(b=>AutomationProperties.GetName(b)=="Открыть Glass Clipboard")&&Tree<Image>(window).Any(i=>i.Source is DrawingImage),"Clipboard branding / launcher button not exposed");
            Check(saves==0,"Search changed user preference");
            Console.WriteLine("PASS Hub real search UI, 2 languages, multiword and empty, real navigation; profile untouched.");
        }finally{window.Close();app.Shutdown();}
    }
}
