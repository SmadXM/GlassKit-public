using System.Windows.Automation;
using System.Windows.Input;

namespace GlassKit.Hub;
sealed partial class Hub
{
    bool? centerMacSelection;
    FrameworkElement CenterPage()=>CenterPageFor(SharedLook.Root,
        centerMacSelection??(modules.GetValueOrDefault("Dock")?.Reply?.ShellMode?.EffectiveMac==true),
        mac=>centerMacSelection=mac,CenterLink.Open);

    // Explicit editor target, not a shell-mode switch. Keep all edits out of the system provider path.
    internal FrameworkElement CenterPageFor(string root,bool initialMac,Action<bool> select,Action open){
        bool mac=initialMac,saving=false;
        var body=Stack();
        long revision=0;
        // A Hub navigation detaches this editor. Previously obtained UIA actions must not outlive it.
        body.Unloaded+=(_,_)=>revision++;
        string error="";
        string[] labels=["Сеть","Bluetooth","Фокус GlassKit / Не беспокоить Windows","Ночной свет","Яркость","Системный звук","Медиаплеер"];
        var controls=new Dictionary<string,Control>();
        TControl Tag<TControl>(TControl control,string key) where TControl:Control {
            AutomationProperties.SetAutomationId(control,key);controls[key]=control;return control;
        }
        void Draw(string? restore=null){
            long drawRevision=++revision;bool drawMac=mac;
            bool IsCurrent()=>drawRevision==revision&&drawMac==mac;
            bool CanEdit()=>IsCurrent()&&!saving;
            controls.Clear();body.Children.Clear();
            var options=CenterOptions.Load(root,drawMac);
            async void Save(CenterOptions next,string key){
                if(!CanEdit())return;
                bool restoreFocus=body.IsKeyboardFocusWithin;saving=true;body.IsEnabled=false;error="";
                try{await Task.Run(()=>next.Save(root,drawMac,options));}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){
                    error="Не удалось сохранить раскладку. "+e.Message;
                }finally{body.IsEnabled=true;saving=false;if(IsCurrent())Draw(restoreFocus?key:null);}
            }
            Button Mode(bool target){
                bool selected=target==drawMac;string label=target?"macOS":"Windows";string key="CenterLayout."+label;
                var b=Tag(kit.Button((selected?"✓  ":"")+label,()=>{
                    if(!CanEdit()||drawMac==target)return;
                    bool restoreFocus=body.IsKeyboardFocusWithin;mac=target;select(mac);error="";Draw(restoreFocus?key:null);
                },selected?"Primary":"Secondary",34),key);
                AutomationProperties.SetName(b,"Раскладка "+label);
                AutomationProperties.SetItemStatus(b,selected?"Выбрана":"Не выбрана");
                AutomationProperties.SetHelpText(b,"Редактировать порядок и видимость блоков. Режим оболочки не меняется.");
                return b;
            }
            body.Children.Add(T("Раскладка панели",16,null,600));
            body.Children.Add(Gap(6));body.Children.Add(Row((0,Mode(false)),(8,Gap(1)),(0,Mode(true))));
            body.Children.Add(Gap(7));
            body.Children.Add(T("У каждого режима свой порядок и набор блоков. Выбор здесь не переключает оболочку.",12,kit.Secondary));
            if(error!=""){body.Children.Add(Gap(7));body.Children.Add(T(error,13,kit.Error));}
            var list=Stack();
            foreach(string key in options.Order){
                int index=Array.IndexOf(options.Order,key);string label=labels[Array.IndexOf(CenterOptions.Blocks,key)];
                void Move(int delta){
                    if(!CanEdit()||index+delta<0||index+delta>=options.Order.Length)return;
                    var order=options.Order.ToArray();
                    (order[index],order[index+delta])=(order[index+delta],order[index]);Save(options with{Order=order},"CenterLayout.Show."+key);
                }
                var up=Tag(kit.Button("Выше: "+label,()=>Move(-1),"Icon",32,Glyph("\uE70E",kit.Secondary,13)),"CenterLayout.Up."+key);
                var down=Tag(kit.Button("Ниже: "+label,()=>Move(1),"Icon",32,Glyph("\uE70D",kit.Secondary,13)),"CenterLayout.Down."+key);
                up.IsEnabled=index>0;down.IsEnabled=index<options.Order.Length-1;
                var toggle=Toggle(label,options.Has(key),on=>
                    Save(options with{Hidden=on?options.Hidden.Except([key]).ToArray():options.Hidden.Append(key).Distinct().ToArray()},"CenterLayout.Show."+key));
                if(toggle.Children.OfType<Control>().FirstOrDefault() is {} control)Tag(control,"CenterLayout.Show."+key);
                list.Children.Add(Row((34,up),(34,down),(10,Gap(1)),(0,toggle)));list.Children.Add(Gap(5));
            }
            body.Children.Add(Gap(12));body.Children.Add(Box(list,14));body.Children.Add(Gap(12));
            var reset=Tag(kit.Button("Сбросить эту раскладку",()=>Save(new(),"CenterLayout.Reset")),"CenterLayout.Reset");
            body.Children.Add(Row((0,kit.Button("Открыть текущую панель",()=>{if(CanEdit())open();},"Primary")),(10,Gap(1)),
                (0,kit.Button("Тема и эффекты",()=>{if(CanEdit())Navigate(2);})),(10,Gap(1)),(0,reset)));
            if(restore!=null&&controls.TryGetValue(restore,out var back)&&back.IsEnabled&&back.IsVisible)back.Focus();
        }
        Draw();return body;
    }
}
