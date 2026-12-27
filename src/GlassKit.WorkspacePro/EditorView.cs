using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GlassKit.Core;
using GlassKit.Core.WorkspacePro;
using GlassKit.Design;

namespace GlassKit.WorkspacePro;

internal sealed class EditorView:IDisposable
{
    readonly EditorSession model;readonly bool review;Theme theme;Kit kit=null!;
    string name="",windowsStudio="",macStudio="";
    readonly DispatcherTimer expiry=new();long renderGeneration;
    readonly Dictionary<string,string> rectangleDrafts=new(StringComparer.Ordinal);
    internal Grid Root{get;}=new(){UseLayoutRounding=true,ClipToBounds=true};
    internal bool Busy{get;private set;}
    internal EditorView(EditorSession model,Theme theme,bool privateReview){this.model=model;this.theme=theme;review=privateReview;expiry.Tick+=Expiry;LoadFields();Rebuild();}
    void Expiry(object? sender,EventArgs args){expiry.Stop();Rebuild();}
    internal void RefreshExpiry()=>Rebuild();
    public void Dispose(){expiry.Stop();expiry.Tick-=Expiry;}
    void LoadFields(){name=model.Selected?.Name??"";windowsStudio=model.Selected?.WindowsStudio??"";macStudio=model.Selected?.MacStudio??"";rectangleDrafts.Clear();}
    async void Work(Action op,bool reloadFields=false){
        if(Busy)return;Busy=true;Rebuild();
        try{if(review)op();else await Task.Run(op);}catch(Exception){model.ReportError();}
        finally{Busy=false;if(reloadFields)LoadFields();Rebuild();}
    }
    TextBlock T(string s,double size=13,Brush? ink=null,int weight=400,bool wrap=false){var t=kit.Label(s,size,ink,weight);if(wrap){t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;}return t;}
    static StackPanel Stack(params UIElement[] elements)=>Kit.Stack(elements);
    static Grid Row(params (double,UIElement)[] elements)=>Kit.Row(elements);
    static Border Gap(int n)=>Kit.Gap(n);
    Border Card(UIElement content,double pad=12)=>new(){Child=content,Padding=new(pad),CornerRadius=new(12),Background=kit.ContentPlate};
    Border Pill(string text,Brush? ink=null)=>new(){Background=kit.CardFill,CornerRadius=new(8),Padding=new(7,3,7,3),Child=T(text,11,ink??kit.Secondary,550,true),HorizontalAlignment=HorizontalAlignment.Left};
    UIElement Scroll(UIElement content)=>kit.ScrollChrome(new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    static void Place(Grid grid,UIElement child,int row,int col=0){Grid.SetRow(child,row);Grid.SetColumn(child,col);grid.Children.Add(child);}
    Button B(string label,string id,Action callback,bool enabled=true,bool primary=false,UIElement? content=null,double height=36){
        bool ready=enabled&&!Busy;long epoch=renderGeneration;Button? b=null;
        b=kit.Button(label,()=>{if(epoch!=renderGeneration||Busy||!ready||b is not {IsEnabled:true})return;callback();if(!Busy)Rebuild();},primary&&ready?"Primary":"Secondary",height,
            content??(!ready?T(label,13,kit.Muted,500,true):null));
        b.IsEnabled=ready;if(!ready){b.Foreground=kit.Muted;b.Background=kit.CardFill;}
        AutomationProperties.SetAutomationId(b,id);return b;
    }
    TextBox Input(string id,string label,string value,Action<string> changed,int max=64){
        var box=new TextBox{Text=value,MaxLength=max,MinHeight=30,FontFamily=kit.Font,FontSize=12,Background=kit.Inset,Foreground=kit.Text,BorderBrush=kit.Edge,Padding=new(6,4,6,4),IsEnabled=!Busy&&model.Edit==null};
        AutomationProperties.SetAutomationId(box,id);AutomationProperties.SetName(box,label);long epoch=renderGeneration;box.TextChanged+=(_,_)=>{if(epoch==renderGeneration&&!Busy&&box.IsEnabled&&model.Edit==null)changed(box.Text);};return box;
    }
    static string Rect(WorkspaceRect r)=>$"{r.L}, {r.T} → {r.R}, {r.B}";
    static string State(WorkspaceWindowState s)=>s switch{WorkspaceWindowState.Normal=>"Обычное",WorkspaceWindowState.Minimized=>"Свёрнуто",_=>"Развёрнуто"};
    static string? Optional(string s)=>string.IsNullOrEmpty(s)?null:s;
    void Rebuild(){
        renderGeneration++;
        expiry.Stop();if(!review&&!Busy&&model.Edit!=null&&model.RemainingMs>=0){expiry.Interval=TimeSpan.FromMilliseconds(Math.Max(1,model.RemainingMs+1));expiry.Start();}
        kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);Root.Children.Clear();Root.Background=kit.Raised;
        var shell=new Grid{Margin=new(16)};shell.RowDefinitions.Add(new(){Height=GridLength.Auto});shell.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});shell.RowDefinitions.Add(new(){Height=GridLength.Auto});Root.Children.Add(shell);
        var mark=new Border{Width=42,Height=42,Background=kit.Selection,CornerRadius=new(12),Child=T("▦",25,kit.Accent,700)};((TextBlock)mark.Child).HorizontalAlignment=HorizontalAlignment.Center;((TextBlock)mark.Child).VerticalAlignment=VerticalAlignment.Center;
        Place(shell,Row((42,mark),(10,new Border()),(0,Stack(T("Glass Workspace Pro",24,null,600),T("Локальные пространства · без перемещения окон",12,kit.Secondary))),(-1,Stack(Pill(review?"ПРИВАТНАЯ ПРОВЕРКА":"ТОЛЬКО ПРЕДПРОСМОТР",kit.Accent),Gap(2),B(kit.Dark?"Перламутр":"Сумерки","Pro.Theme",()=>theme=kit.Dark?Theme.Light:Theme.Dark)))),0);
        var body=new Grid{Margin=new(0,12,0,12)};foreach(var w in new[]{212d,10,0,10,295})body.ColumnDefinitions.Add(new(){Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
        Place(body,Sidebar(),0,0);Place(body,Main(),0,2);Place(body,Inspector(),0,4);Place(shell,body,1);Place(shell,Footer(),2);
    }
    UIElement Sidebar(){
        var s=Stack(T("Мои пространства",16,null,600),Gap(7));
        foreach(var p in model.Profiles){bool selected=p.Id==model.SelectedId;var b=B(p.Name,"Pro.Profile."+p.Id,()=>{model.Select(p.Id);LoadFields();},model.Edit==null,false,
            Stack(T(p.Name,14,null,600,true),T($"{p.Slots.Length} слотов · "+p.Id,10,kit.Secondary,400,true)),54);if(selected)b.Background=kit.Selection;b.HorizontalContentAlignment=HorizontalAlignment.Stretch;s.Children.Add(b);s.Children.Add(Gap(4));}
        if(model.Profiles.IsEmpty)s.Children.Add(T("Пока нет сохранённых пространств.",13,kit.Muted,400,true));
        s.Children.Add(Gap(10));s.Children.Add(B("Загрузить заново","Pro.Reload",()=>Work(model.Reload,true),model.Edit==null));
        s.Children.Add(Gap(14));s.Children.Add(T("Имя пространства",13,null,600));s.Children.Add(Input("Pro.Name","Название пространства",name,v=>name=v,48));
        s.Children.Add(Gap(5));s.Children.Add(T("Типизированные метки Studio",12,kit.Secondary));
        s.Children.Add(T("Windows ID",11,kit.Muted));s.Children.Add(Input("Pro.Studio.Windows","Необязательный ID Windows Studio",windowsStudio,v=>windowsStudio=v));
        s.Children.Add(T("macOS ID",11,kit.Muted));s.Children.Add(Input("Pro.Studio.Mac","Необязательный ID macOS Studio",macStudio,v=>macStudio=v));
        s.Children.Add(Gap(6));bool editable=model.CanEdit&&model.Selected!=null&&model.Edit==null;
        s.Children.Add(B("Переименовать…","Pro.Rename",()=>Work(()=>model.Rename(name)),editable));s.Children.Add(Gap(4));
        s.Children.Add(B("Дублировать без привязок…","Pro.Duplicate",()=>Work(()=>model.Duplicate(name)),editable));s.Children.Add(Gap(4));
        s.Children.Add(B("Удалить…","Pro.Delete",()=>Work(model.Delete),editable));
        s.Children.Add(Gap(12));s.Children.Add(T("Открытие профиля не перемещает окна и не запускает приложения.",12,kit.Secondary,400,true));
        return Card(Scroll(s),11);
    }
    UIElement Main(){
        var s=Stack(Row((0,T(model.Edit!=null?"Проверка записи":"Выбор и снимок окон",20,null,600)),(-1,Pill(model.Edit!=null?model.Edit.Operation.ToString():$"Выбрано {model.SelectedCount}"))),Gap(8));
        if(model.Edit is {} edit){
            s.Children.Add(T("Только изменения локального файла. Проверьте прежний и новый профиль.",13,kit.Secondary,400,true));s.Children.Add(Gap(8));
            void Evidence(string title,WorkspaceProProfile? profile){var rows=Stack(T(title,14,kit.Secondary,600),Gap(4),T(profile?.Name??"Нет",17,kit.Text,600));
                if(profile!=null){rows.Children.Add(T("ID: "+profile.Id+" · Studio Windows: "+(profile.WindowsStudio??"нет")+" · macOS: "+(profile.MacStudio??"нет"),11,kit.Secondary,400,true));
                    foreach(var slot in profile.Slots)rows.Children.Add(Card(Stack(T(slot.Id+" · "+State(slot.Saved.State),13,null,600),T("Монитор: "+slot.Saved.MonitorId+" · "+Rect(slot.Saved.Normal),12,kit.Secondary,400,true),T("Доказательство выбранного приложения: "+slot.AppProof+" · привязка: "+(slot.Token.HasValue?"сохранённый токен":"нет"),10,kit.Muted,400,true)),7));}
                s.Children.Add(Card(rows,10));s.Children.Add(Gap(8));}
            Evidence("ДО",edit.Before.Profiles.FirstOrDefault(p=>p.Id==edit.ProfileId));Evidence("ПОСЛЕ",edit.After.FirstOrDefault(p=>p.Id==edit.ProfileId));
        }else{
            s.Children.Add(T("Обновление запрашивается вручную. Выберите доступные окна; захват перепроверит каждое, но не изменит ни одного.",12,kit.Secondary,400,true));s.Children.Add(Gap(7));
            s.Children.Add(B("Обновить окна","Pro.RefreshWindows",()=>Work(model.RefreshWindows),true,true));s.Children.Add(Gap(6));
            if(model.Inventory is {} inventory){
                s.Children.Add(T(inventory.Partial?"Неполный список, без предположения о других окнах.":"Последнее наблюдение текущего рабочего стола",11,inventory.Partial?kit.Warning:kit.Secondary,400,true));
                foreach(var c in inventory.Candidates){bool chosen=model.Chosen(c.Id);
                    var row=Row((30,T(chosen?"✓":"○",17,chosen?kit.Accent:kit.Muted,600)),(0,Stack(T(c.Application,14,null,600,true),T(c.Caption,11,kit.Secondary,400,false),T(State(c.Layout.State)+" · "+Rect(c.Layout.Normal),11,kit.Muted,400,true))));
                    var b=B(c.Application,"Pro.Window."+c.Id,()=>model.Toggle(c.Id),true,false,row,62);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;if(chosen)b.Background=kit.Selection;b.ToolTip=c.Caption;s.Children.Add(b);s.Children.Add(Gap(4));}
            }else s.Children.Add(T("Нет актуального наблюдения. При открытии ничего не сканируется.",13,kit.Muted,400,true));
            s.Children.Add(Gap(8));bool selected=model.CanEdit&&model.SelectedCount>0;
            s.Children.Add(B("Подготовить профиль","Pro.PrepareNew",()=>{string n=name;string? w=Optional(windowsStudio),m=Optional(macStudio);Work(()=>model.PrepareCapture(n,false,w,m));},selected,true));
            s.Children.Add(Gap(5));s.Children.Add(B("Обновить слоты выбранного…","Pro.PrepareReplace",()=>{string n=name;string? w=Optional(windowsStudio),m=Optional(macStudio);Work(()=>model.PrepareCapture(n,true,w,m));},selected&&model.Selected!=null));
            if(model.Selected is {} p){s.Children.Add(Gap(14));s.Children.Add(T("Сохранённая геометрия",16,null,600));
                foreach(var slot in p.Slots){
                    string k=p.Id+"/"+slot.Id;rEnsure(k,slot.Saved.Normal);string val=rectangleDrafts[k];
                    var box=Input("Pro.Rect."+slot.Id,"L,T,R,B · физические пиксели",val,v=>rectangleDrafts[k]=v,96);
                    var b=B("Проверить геометрию…","Pro.RectReview."+slot.Id,()=>{var rect=ParseRect(rectangleDrafts[k])??default;Work(()=>model.ChangeRectangle(slot.Id,rect));},model.CanEdit);
                    s.Children.Add(Card(Stack(T(slot.Id+" · "+State(slot.Saved.State),13,null,600),T("L,T,R,B · только сохранённая цель",11,kit.Secondary),box,Gap(4),b),8));s.Children.Add(Gap(5));}
            }
        }
        return Card(Scroll(s));
    }
    void rEnsure(string key,WorkspaceRect r){if(!rectangleDrafts.ContainsKey(key))rectangleDrafts[key]=FormattableString.Invariant($"{r.L},{r.T},{r.R},{r.B}");}
    static WorkspaceRect? ParseRect(string input){var values=input.Split(',');if(values.Length!=4)return null;var n=new int[4];for(int i=0;i<4;i++)if(!int.TryParse(values[i],NumberStyles.Integer,CultureInfo.InvariantCulture,out n[i]))return null;var r=new WorkspaceRect(n[0],n[1],n[2],n[3]);return r.IsValid?r:null;}
    UIElement Inspector(){
        var s=Stack(T("Геометрия · только предпросмотр",16,null,600,true),Gap(5),
            T("Метка экрана действует в текущем сеансе. Аппаратная привязка ещё не проверена.",12,kit.Secondary,400,true),Gap(7));
        if(model.Displayed is {} p){s.Children.Add(T(p.Name,17,null,600,true));s.Children.Add(T($"{p.Slots.Length} слотов · привязки и запуск не применяются",12,kit.Muted,400,true));s.Children.Add(Gap(8));
            foreach(var r in model.GeometryRows){var title=T(r.Slot.Id+" · "+State(r.Slot.Saved.State),13,null,600);
                s.Children.Add(Card(Stack(title,T("Сохранено: "+Rect(r.Slot.Saved.Normal),12,kit.Secondary,400,true),Gap(4),
                      r.Target is {} to?T((r.Fallback?"Расчёт на основном: ":"Расчёт на точном экране: ")+Rect(to.Normal),12,r.Fallback?kit.Warning:kit.Success,500,true):T("Экран не подтверждён · пропуск",12,kit.Warning,400,true)),8));s.Children.Add(Gap(5));}
        }else s.Children.Add(T("Выберите сохранённое пространство или подготовьте новое.",12,kit.Muted,400,true));
        s.Children.Add(Gap(6));s.Children.Add(B(model.Fallback?"Отключить расчёт fallback":"Показать расчёт на основном","Pro.Fallback",model.ToggleFallback,model.Displayed!=null&&model.Inventory!=null));
        s.Children.Add(Gap(10));s.Children.Add(T("Нет команды «Применить». Для настоящей привязки и перемещения потребуется отдельная проверка.",12,kit.Secondary,400,true));return Card(Scroll(s),11);
    }
    UIElement Footer(){
        var status=Stack(T(Busy?"Проверка локальных данных…":model.Notice,12,model.NeedsReload?kit.Error:kit.Text,550,true),T(model.Edit!=null?(model.CanConfirm?"Подтверждение действительно 30 секунд. Только локальный файл.":"Предпросмотр истёк; отмените или создайте новый."):"Запись касается только v2-библиотеки; никакого запуска, смены режима или настроек Windows.",11,kit.Secondary,400,true));
        var controls=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        foreach(var b in new[]{B("Отмена","Pro.Cancel",model.Cancel,model.Edit!=null),B("Отменить запись","Pro.Undo",()=>Work(model.Undo,true),model.CanUndo),
            B("Сохранить профиль","Pro.Confirm",()=>Work(model.Confirm,true),model.CanConfirm,true)}){b.Margin=new(4,4,0,0);controls.Children.Add(b);}
        return Card(Stack(status,controls),10);
    }
}
