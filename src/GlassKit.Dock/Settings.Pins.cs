using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using GlassKit.Design;
using static GlassKit.Design.Kit;

namespace GlassKit.Dock;

sealed partial class Settings{
    // Keep the same WPF row/button objects when only their order changes. This
    // preserves keyboard/UIA selection, rather than recreating the whole list.
    internal static void BuildPinRows(Kit kit,List<Pin> pins,StackPanel list){
        list.Children.Clear();
        var rows=new Grid();
        list.Children.Add(rows);
        var entries=new Dictionary<string,(Grid Row,Button Up,Button Down,Button Remove)>(StringComparer.OrdinalIgnoreCase);
        void SyncOrder(){
            for(int i=0;i<pins.Count;i++){
                var pin=pins[i];var row=entries[pin.Key];
                Grid.SetRow(row.Row,i);
                row.Up.IsEnabled=i>0;row.Down.IsEnabled=i+1<pins.Count;
                string item=$"«{pin.Name}» ({i+1} из {pins.Count})";
                void Name(Button control,string title,int index){
                    AutomationProperties.SetName(control,title);
                    control.ToolTip=kit.Tip(title);
                    control.TabIndex=i*3+index;
                }
                Name(row.Up,"Переместить "+item+" вверх",0);
                Name(row.Down,"Переместить "+item+" вниз",1);
                Name(row.Remove,"Открепить "+item,2);
            }
        }
        // An automation client can retain a detached WPF button after Add/Remove.
        bool CurrentRows()=>list.Children.Count==1&&ReferenceEquals(list.Children[0],rows);
        void Move(string key,int delta,Button invoked){
            if(!CurrentRows())return;
            int index=pins.FindIndex(p=>p.Key.Equals(key,StringComparison.OrdinalIgnoreCase)),next=index+delta;
            if(index<0||next<0||next>=pins.Count)return;
            bool hadFocus=invoked.IsKeyboardFocusWithin;
            (pins[index],pins[next])=(pins[next],pins[index]);
            SyncOrder();
            if(hadFocus&&!invoked.IsEnabled){
                var row=entries[key];
                (row.Up.IsEnabled?row.Up:row.Down.IsEnabled?row.Down:row.Remove).Focus();
            }
        }
        int token=0;
        foreach(var pin in pins){
            Button? up=null,down=null;
            up=kit.Button("↑",()=>Move(pin.Key,-1,up!),height:32);
            down=kit.Button("↓",()=>Move(pin.Key,1,down!),height:32);
            var remove=kit.Button("Открепить",()=>{if(CurrentRows()&&pins.Remove(pin))BuildPinRows(kit,pins,list);},height:32);
            AutomationProperties.SetAutomationId(up,$"pin:{token}:up");
            AutomationProperties.SetAutomationId(down,$"pin:{token}:down");
            AutomationProperties.SetAutomationId(remove,$"pin:{token++}:remove");
            var actions=Row((34,up),(4,Gap(0)),(34,down),(6,Gap(0)),(104,remove));
            var label=kit.Label(pin.Name);label.Margin=new Thickness(0,0,8,0);
            label.ToolTip=kit.Tip(pin.Name);
            var row=Row((0,label),(182,actions));
            row.Margin=new Thickness(0,0,0,5);
            rows.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});rows.Children.Add(row);
            entries.Add(pin.Key,(row,up,down,remove));
        }
        SyncOrder();
    }
}
