using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Design;

namespace GlassKit.Dock;

sealed partial class Settings{
    // CLI-only offscreen WPF review: synthetic pins and isolated JSON.
    // No Settings.Show, registry, user profile, actual launcher or application.
    internal static int ReviewPinOrder(string folder){
        Directory.CreateDirectory(folder);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/GlassKit.Design;component/Controls.xaml",UriKind.Relative)});
        var log=new List<string>();bool all=true;
        void Check(string name,bool valid){log.Add((valid?"PASS ":"FAIL ")+name);all&=valid;}
        Pin[] sample=[new(@"X:\Fixture\Explorer.exe","Проводник",@"X:\Fixture\Explorer.exe"),
            new(@"X:\Fixture\Note.exe","Блокнот",@"X:\Fixture\Note shortcut.lnk"),
            new(@"X:\Fixture\Terminal.exe","Терминал",@"X:\Fixture\Terminal.exe"),
            new(@"X:\Fixture\Long.exe","Длинное название приложения",@"X:\Fixture\Long.exe")];
        static IEnumerable<T> Tree<T>(DependencyObject v) where T:DependencyObject{
            if(v is T t)yield return t;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++)
                foreach(var child in Tree<T>(VisualTreeHelper.GetChild(v,i)))yield return child;
        }
        try{
            foreach(var theme in new[]{Theme.Dark,Theme.Light}){
                var kit=new Kit(theme,Effects.Glass,Material.Hybrid,false,highContrast:false,style:GlassStyle.Liquid);
                var pins=sample.ToList();var list=new StackPanel();
                var stack=new StackPanel{Margin=new Thickness(14),Children={kit.Label("Приложения",16,kit.Text,600),Kit.Gap(10),list}};
                var frame=new Border{Child=stack,Background=kit.ContentPlate,CornerRadius=new(12)};
                void Render(string tag){
                    double width=380;
                    frame.Measure(new System.Windows.Size(width,600));var size=new System.Windows.Size(width,frame.DesiredSize.Height);
                    frame.Arrange(new System.Windows.Rect(new System.Windows.Point(),size));frame.UpdateLayout();
                    var bmp=new RenderTargetBitmap((int)Math.Ceiling(size.Width*1.5),(int)Math.Ceiling(size.Height*1.5),144,144,PixelFormats.Pbgra32);
                    bmp.Render(frame);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
                    using var fs=File.Create(Path.Combine(folder,$"PinOrder-{theme}-{tag}.png"));encoder.Save(fs);
                }
                BuildPinRows(kit,pins,list);Render("Original");
                Button? Find(string id)=>Tree<Button>(list).FirstOrDefault(b=>AutomationProperties.GetAutomationId(b)==id);
                var bUp=Find("pin:1:up");var bDown=Find("pin:1:down");var aUp=Find("pin:0:up");var aDown=Find("pin:0:down");var dDown=Find("pin:3:down");
                Check($"{theme}: all pin rows have named keyboard-accessible move controls",Tree<Button>(list).Count(b=>AutomationProperties.GetAutomationId(b).EndsWith(":up")||AutomationProperties.GetAutomationId(b).EndsWith(":down"))==8);
                Check($"{theme}: boundary buttons disabled only at the ends",aUp?.IsEnabled==false&&dDown?.IsEnabled==false&&bUp?.IsEnabled==true&&bDown?.IsEnabled==true);
                if(bUp==null||bDown==null||aDown==null)continue; // expected RED: actual WPF tree has no move controls at all
                void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click(bUp);Render("Moved");
                Check($"{theme}: click moves exact existing Pin, preserving key/name/shortcut",pins.SequenceEqual(new[]{sample[1],sample[0],sample[2],sample[3]}));
                Check($"{theme}: moved row retains the actual button instance and disables Up at first position",ReferenceEquals(Find("pin:1:up"),bUp)&&!bUp.IsEnabled&&bDown.IsEnabled);
                Click(bUp);Check($"{theme}: disabled edge cannot wrap or reorder even if routed event is delivered",pins[0]==sample[1]);
                Click(bDown);Click(bDown);Click(aDown);Render("MovedAgain");
                Check($"{theme}: repeated move buttons remain tied to the same pin, not previous row slot",pins.SequenceEqual(new[]{sample[2],sample[0],sample[1],sample[3]}));
                var buttons=Tree<Button>(list).ToArray();
                var relevant=buttons.Where(b=>AutomationProperties.GetAutomationId(b).StartsWith("pin:",StringComparison.Ordinal)).ToArray();
                Check($"{theme}: unique names and tab indices across reorder",relevant.Length==12&&relevant.All(b=>b.Focusable&&b.ActualWidth>=28&&b.ActualHeight>=28&&AutomationProperties.GetName(b).Length>0)&&
                    relevant.Select(b=>AutomationProperties.GetName(b)).Distinct().Count()==12&&relevant.Select(b=>b.TabIndex).Distinct().Count()==12&&aDown.TabIndex< bDown.TabIndex);
                var original=new Options{Pins=sample};var asked=original with{Pins=pins.ToArray()};
                string path=Path.Combine(folder,$"PinOrder-{theme}-fixture.json");
                var json=JsonNode.Parse(JsonSerializer.Serialize(original))!.AsObject();json["privateFixtureUnknown"]="keep";
                File.WriteAllText(path,json.ToJsonString());
                var committed=SettingsTransaction.Update(path,original,asked,Options.Read);
                var reopened=Options.Read(File.ReadAllText(path));
                Check($"{theme}: same settings transaction and reopened JSON preserve exact order/launch identity and unknown field",
                    committed.Pins.SequenceEqual(pins)&&reopened.Pins.SequenceEqual(pins)&&JsonNode.Parse(File.ReadAllText(path))!["privateFixtureUnknown"]?.GetValue<string>()=="keep");
                var cRemove=Find("pin:2:remove");var oldARemove=Find("pin:0:remove");
                if(cRemove!=null)Click(cRemove);
                Pin[] remaining=[sample[0],sample[1],sample[3]];
                Check($"{theme}: unpin still works after reorder",pins.SequenceEqual(remaining));
                void Restore(Pin[] order){
                    pins.Clear();pins.AddRange(order);BuildPinRows(kit,pins,list);
                }
                // A cached automation client can still hold old WPF row buttons.
                // Recreate rows through a legitimate remove/add, then deliver
                // the held button's actual Click event on the disconnected tree.
                bool staleMoveSafe=true;try{Click(bDown);}catch(InvalidOperationException){staleMoveSafe=false;}catch(KeyNotFoundException){staleMoveSafe=false;}
                Check($"{theme}: detached move after Remove is inert",staleMoveSafe&&pins.SequenceEqual(remaining));
                if(!pins.SequenceEqual(remaining))Restore(remaining);
                bool staleRemoveSafe=true;
                try{if(oldARemove!=null)Click(oldARemove);}catch(InvalidOperationException){staleRemoveSafe=false;}
                Check($"{theme}: detached Remove cannot remove a surviving pin",oldARemove!=null&&staleRemoveSafe&&pins.SequenceEqual(remaining));
                if(!pins.SequenceEqual(remaining))Restore(remaining);
                var heldBeforeAdd=Find("pin:0:down");
                pins.Add(sample[2]);BuildPinRows(kit,pins,list);Render("Restored");
                Pin[] appended=[sample[0],sample[1],sample[3],sample[2]];
                Check($"{theme}: existing add/rebuild path preserves order",pins.SequenceEqual(appended));
                bool staleAddSafe=true;try{if(heldBeforeAdd!=null)Click(heldBeforeAdd);}catch(KeyNotFoundException){staleAddSafe=false;}catch(InvalidOperationException){staleAddSafe=false;}
                Check($"{theme}: detached move after Add cannot corrupt the new list or access outdated row map",heldBeforeAdd!=null&&staleAddSafe&&pins.SequenceEqual(appended));
            }
        }catch(Exception e){log.Add("FAIL "+e);all=false;}
        log.Add(all?"RESULT PASS":"RESULT FAIL");File.WriteAllLines(Path.Combine(folder,"PinOrder.txt"),log);
        return all?0:6;
    }
}
