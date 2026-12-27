using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using GlassKit.Core;
using GlassKit.Core.Studio;
using GlassKit.Design;

namespace GlassKit.Studio;

internal sealed class StudioEditorView
{
    readonly StudioEditorSession model;
    readonly IReadOnlyList<DisplayHint> displays;
    readonly bool reviewFixture;
    readonly Func<StudioObservedReadResult>? observe;
    StudioObservedReadResult? observed;
    bool observedMode;
    Theme theme;
    Kit kit=null!;
    string? error;
    bool showApplicability;
    long renderGeneration;
    internal Grid Root{get;}=new(){UseLayoutRounding=true,ClipToBounds=true};
    static readonly Dictionary<string,string> Labels=new(StringComparer.Ordinal){
        ["network"]="Wi-Fi",["bluetooth"]="Bluetooth",["quiet"]="Фокус",["night"]="Ночной свет",["brightness"]="Дисплей",
        ["volume"]="Звук",["media"]="Медиаплеер",["weather"]="Погода",["cpu"]="CPU",["gpu"]="GPU",["ram"]="ОЗУ",
        ["vram"]="VRAM",["net"]="Сеть",["disk"]="Диск",["battery"]="Заряд"};
    static string Name(string id)=>Labels.GetValueOrDefault(id,id);
    bool CanEditHere=>model.CanEdit&&!showApplicability;
    internal StudioEditorView(StudioEditorSession model,Theme theme,IReadOnlyList<DisplayHint>? hints=null,bool fixture=true,Func<StudioObservedReadResult>? observe=null){
        this.model=model;this.theme=theme;displays=hints??[];reviewFixture=fixture;this.observe=observe;Rebuild();
    }
    TextBlock T(string s,double size=13,Brush? color=null,int weight=400,bool wrap=false){
        var t=kit.Label(s,size,color,weight);
        if(wrap){t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;}return t;
    }
    Border Card(UIElement content,int padding=10,Brush? bg=null,double radius=12)=>new(){
        Child=content,Background=bg??kit.ContentPlate,Padding=new(padding),CornerRadius=new(radius),
        BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0)};
    static StackPanel Stack(params UIElement[] items)=>Kit.Stack(items);
    static Border Gap(int n)=>Kit.Gap(n);
    static Grid Row(params (double,UIElement)[] items)=>Kit.Row(items);
    static void Place(Grid grid,UIElement child,int row,int column=0){
        Grid.SetRow(child,row);Grid.SetColumn(child,column);grid.Children.Add(child);
    }
    Button B(string label,string id,Action callback,bool enabled=true,string kind="Secondary",double h=32,UIElement? content=null){
        long epoch=renderGeneration;Button? b=null;
        b=kit.Button(label,()=>{
            if(epoch!=renderGeneration||b is not {IsEnabled:true})return;
            error=null;
            try{callback();}catch(ArgumentException e){error=e.Message;}
            catch(InvalidOperationException){error="Операция недоступна. Проверьте текущий черновик.";}
            Rebuild();
        },kind,h,content);
        b.IsEnabled=enabled;AutomationProperties.SetAutomationId(b,id);return b;
    }
    Button GlyphButton(string label,string id,Action callback,bool enabled,string glyph,double width,Brush ink,int size=12,int weight=400){
        var text=T(glyph,size,ink,weight);text.TextTrimming=TextTrimming.None;
        text.HorizontalAlignment=HorizontalAlignment.Center;
        var b=B(label,id,callback,enabled,"Icon",27,text);
        b.Width=width;b.ToolTip=label;return b;
    }
    Button SaveButton(){
        bool ready=model.ReviewReady&&!showApplicability;
        var b=B("Сохранить профиль","Studio.Save",()=>model.Save(DateTimeOffset.UtcNow),ready,ready?"Primary":"Secondary",33,
            ready?null:T("Сохранить профиль",14,kit.Muted,500));
        if(!ready){b.Foreground=kit.Muted;b.Background=kit.CardFill;}
        return b;
    }
    TextBox Input(string id,string label,string text=""){
        var b=new TextBox{Text=text,MaxLength=64,MinHeight=29,FontFamily=kit.Font,FontSize=12,IsEnabled=CanEditHere,IsReadOnly=!CanEditHere,
            Background=kit.Inset,Foreground=kit.Text,BorderBrush=kit.Edge,Padding=new(6,4,6,4)};
        AutomationProperties.SetAutomationId(b,id);AutomationProperties.SetName(b,label);return b;
    }
    UIElement Scroll(UIElement content)=>kit.ScrollChrome(new ScrollViewer{Content=content,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
    void Rebuild(){
        renderGeneration++;
        kit=new(theme,Effects.Glass,Material.Hybrid,false,style:GlassStyle.Liquid);
        Root.Children.Clear();Root.Background=kit.Raised;
        var shell=new Grid{Margin=new Thickness(16)};
        shell.RowDefinitions.Add(new(){Height=GridLength.Auto});
        shell.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        shell.RowDefinitions.Add(new(){Height=GridLength.Auto});
        Root.Children.Add(shell);
        Place(shell,Header(),0);
        var body=new Grid{Margin=new(0,12,0,12)};
        foreach(var w in new[]{210d,10,0,10,285})body.ColumnDefinitions.Add(new(){Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
        Place(body,Sidebar(),0,0);Place(body,MainPane(),0,2);Place(body,Properties(),0,4);
        Place(shell,body,1);Place(shell,Footer(),2);
    }
    UIElement Header(){
        var mark=new Border{Width=42,Height=42,Background=kit.Selection,CornerRadius=new(12),
            Child=T("S",24,kit.Accent,700)};((TextBlock)mark.Child).HorizontalAlignment=HorizontalAlignment.Center;
        var title=Row((42,mark),(10,new Border()),(0,Stack(T("GlassKit Studio",24,null,600),
            T("Локальная библиотека раскладок · без изменения оболочки",12,kit.Secondary))));
        var themeButton=B(kit.Dark?"Перламутр":"Сумерки","Studio.Theme",()=>theme=kit.Dark?Theme.Light:Theme.Dark,true,"Ghost");
        return Row((0,title),(-1,Stack(T(reviewFixture?"ТЕСТОВОЕ ХРАНИЛИЩЕ":"ЛОКАЛЬНЫЕ ПРОФИЛИ",11,kit.Accent,600),themeButton)));
    }
    UIElement Sidebar(){
        var s=Stack(T("Профили",16,null,600),Gap(7));
        foreach(var p in model.Draft.Profiles.Values.OrderBy(x=>x.Id,StringComparer.Ordinal)){
            bool selected=p.Id==model.SelectedProfile;
            var button=B(p.Name,"Studio.Profile."+p.Id,()=>model.Select(p.Id),true,selected?"Secondary":"Ghost",46,
                Row((0,Stack(T(p.Name,13,null,600),T(p.Id,11,kit.Secondary))),(-1,T(selected?"✓":"",13,kit.Accent,600))));
            if(selected)button.Background=kit.Selection;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;s.Children.Add(button);s.Children.Add(Gap(4));
        }
        var id=Input("Studio.NewId","Уникальный ID профиля");
        var name=Input("Studio.NewName","Название нового профиля");
        var rename=Input("Studio.RenameName","Новое название",model.Draft.Profiles[model.SelectedProfile].Name);
        s.Children.Add(Gap(9));s.Children.Add(T("Новый профиль",13,null,600));
        s.Children.Add(T("ID (a–z, 0–9)",11,kit.Secondary));s.Children.Add(id);
        s.Children.Add(T("Название",11,kit.Secondary));s.Children.Add(name);s.Children.Add(Gap(3));
        s.Children.Add(B("Создать","Studio.Create",()=>model.Create(id.Text,name.Text),CanEditHere));
        s.Children.Add(Gap(9));s.Children.Add(T("Текущий профиль",13,null,600));
        s.Children.Add(rename);s.Children.Add(Gap(3));
        s.Children.Add(B("Переименовать","Studio.Rename",()=>model.Rename(rename.Text),CanEditHere));
        s.Children.Add(Gap(3));
        s.Children.Add(B("Удалить в черновике","Studio.Delete",model.Delete,CanEditHere&&model.SelectedProfile!=StudioState.DefaultId,"Ghost"));
        s.Children.Add(Gap(12));s.Children.Add(T("Экраны · только справка",14,null,600));
        if(displays.Count==0)s.Children.Add(T(reviewFixture?"Тест без опроса оборудования.":"Список экранов недоступен.",11,kit.Secondary,400,true));
        else foreach(var d in displays)s.Children.Add(Card(Stack(T(d.Label,12,null,600),T($"{d.Width} × {d.Height} · текущий сеанс",11,kit.Secondary)),6,kit.CardFill,8));
        s.Children.Add(T("Системные имена экранов не являются постоянными ID. Автопривязка отключена.",11,kit.Muted,400,true));
        return Card(Scroll(s),11);
    }
    UIElement MainPane(){
        if(showApplicability)return ApplicabilityPane();
        var p=model.Draft.Profiles[model.SelectedProfile];var layout=model.Layout;
        var s=Stack(Row((0,T(p.Name,19,null,600)),(-1,T(model.Mode==StudioMode.MacOS?"macOS":"Windows",13,kit.Accent,600))),
            T("Схема выбранной раскладки, не снимок рабочего стола",11,kit.Secondary,400,true),Gap(5),
            Row((0,B("Сопоставление (пример)","Studio.Applicability.Open",OpenSample,true,"Secondary",30)),(5,new Border()),
                (0,B("Сравнить с текущими настройками","Studio.Observed.Open",OpenObserved,observe!=null,"Secondary",30,T("Сравнить с текущими настройками",12,kit.Text,500,true)))),Gap(7),Desktop(layout),Gap(9));
        s.Children.Add(T("Ручные метки экранов",14,null,600));
        s.Children.Add(T("Сохранённые предпочтения. Оборудование не проверено; применение недоступно.",11,kit.Warning,400,true));
        var input=Input("Studio.MonitorId","Ручной ID экрана");
        s.Children.Add(input);s.Children.Add(Gap(3));
        s.Children.Add(Row((0,B("Привязать метку","Studio.Assign",()=>model.Assign(input.Text),CanEditHere)),
            (5,new Border()),(0,B("Удалить метку","Studio.Unassign",()=>model.Unassign(input.Text),CanEditHere,"Ghost"))));
        foreach(var entry in model.Draft.Assignments.OrderBy(a=>a.Key,StringComparer.Ordinal)){
            s.Children.Add(Card(Row((0,Stack(T(entry.Key+" → "+model.Draft.Profiles[entry.Value].Name,12,null,500,true),
                T("Не проверено · резервный профиль по умолчанию",10,kit.Muted,400,true))),
                (-1,B("×","Studio.RemoveAssignment."+entry.Key,()=>model.Unassign(entry.Key),CanEditHere,"Ghost",26))),6,kit.CardFill,7));
        }
        s.Children.Add(Gap(9));
        s.Children.Add(Row((0,T(model.ReviewReady?"Подтверждаемые изменения":"Изменения черновика",15,null,600)),
            (-1,T($"{model.Changes.Changes.Length} полей",11,kit.Secondary))));
        foreach(var c in model.Changes.Changes)s.Children.Add(ChangeCard(c));
        if(!model.Dirty)s.Children.Add(T("Изменений нет.",11,kit.Muted));
        if(model.ReviewReady)s.Children.Add(T("Следующая кнопка «Сохранить профиль» изменит только локальный файл Studio.",11,kit.Success,500,true));
        return Card(Scroll(s),12);
    }
    // Deliberately fixed sample: no settings reader, environment path, IPC or
    // observed live state. Even standard Studio launch shows the same example.
    static StudioSettingsSnapshot SampleSnapshot()=>new(
        new StudioCenterSnapshot(2,new(1,StudioLayout.CenterIds,[]),new(1,StudioLayout.CenterIds,[])),
        StudioWidgetSnapshot.FromWidgetOptions(new WidgetOptions()));
    void OpenSample(){showApplicability=true;observedMode=false;observed=null;}
    void OpenObserved(){
        showApplicability=true;observedMode=true;observed=null;
        try{observed=observe?.Invoke()??new(StudioObservedStatus.Unavailable,StudioObservedSource.None,null);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException)
        {observed=new(StudioObservedStatus.IoFailure,StudioObservedSource.None,null);}
    }
    void CloseApplicability(){showApplicability=false;observedMode=false;observed=null;}
    UIElement ApplicabilityPane(){
        var profile=model.Draft.Profiles[model.SelectedProfile];
        if(observedMode&&observed is not {Status:StudioObservedStatus.Available,Observed:{}})return UnavailableObserved();
        var preview=observedMode?StudioApplicabilityAdapter.PreviewObserved(observed!.Observed!,model.Draft,profile.Id):
            StudioApplicabilityAdapter.Preview(SampleSnapshot(),model.Draft,profile.Id);
        var source=T(observedMode?(reviewFixture?"ТЕСТОВЫЕ ФАЙЛЫ · наблюдаемый снимок, не пользовательские настройки":"СНИМОК ДВУХ ФАЙЛОВ · по явному запросу"):"ТЕСТОВЫЙ СНИМОК · текущие настройки не считывались",11,kit.Accent,600,true);
        AutomationProperties.SetAutomationId(source,"Studio.Applicability.Source");
        var blocked=preview.Rows.Count(r=>r.Status==StudioProjectionStatus.BlockedSharedField);
        var changed=preview.Rows.Count(r=>r.Status==StudioProjectionStatus.WouldChange);
        var same=preview.Rows.Length-blocked-changed;
        var summary=Stack(T(profile.Name,18,null,600,true),source,Gap(4),
            T(observedMode?"Только сохранённые раскладки · не состояние модулей · "+observed!.Observed!.CapturedAtUtc.ToString("HH:mm:ss")+" UTC":"Сопоставление примерных схем · без применения",12,kit.Secondary,400,true));
        var top=Stack(Row((0,T("Применимость профиля",16,null,600)),(-1,B("← Черновик","Studio.Applicability.Close",CloseApplicability,true,"Ghost",30))),
            Gap(6),Card(summary,8,kit.CardFill),Gap(7),
            Row((0,StatusTile("Совпадает",same,kit.Success)),(6,new Border()),
                (0,StatusTile("Изменилось бы",changed,kit.Accent)),(6,new Border()),
                (0,StatusTile("Несовместимо",blocked,blocked>0?kit.Warning:kit.Secondary))),Gap(9));
        if(observedMode){top.Children.Add(B("Повторить чтение","Studio.Observed.Refresh",OpenObserved,observe!=null,"Secondary",29));top.Children.Add(Gap(6));}
        top.Children.Add(T(blocked>0?"Общая раскладка не может выразить все выбранные поля: виджеты сохраняются для двух режимов вместе.":
            "Поля представимы в известных схемах. Это не означает, что они применены.",12,blocked>0?kit.Warning:kit.Success,500,true));
        top.Children.Add(Gap(6));
        foreach(var group in preview.Rows.GroupBy(r=>r.Target).OrderBy(g=>blocked>0&&g.Key==StudioProjectionTarget.WidgetsGlobal?0:1)){
            string title=group.Key switch{StudioProjectionTarget.CenterWindows=>"Пункт управления · Windows",
                StudioProjectionTarget.CenterMacOS=>"Пункт управления · macOS",_=>"Виджеты · общие для двух режимов"};
            top.Children.Add(T(title,14,null,600,true));top.Children.Add(Gap(4));
            foreach(var row in group){top.Children.Add(ApplicabilityRow(row,observedMode));top.Children.Add(Gap(3));}
            top.Children.Add(Gap(6));
        }
        top.Children.Add(T("Что остаётся за пределами примера",14,null,600,true));
        foreach(var notice in preview.Caveats){
            string text=notice.Kind switch{
                StudioProjectionCaveat.ManualMonitorAssignment=>$"Ручные метки ({notice.Count}) не связаны с проверенным оборудованием.",
                StudioProjectionCaveat.WidgetsDisabled=>"В снимке модуль виджетов отключён; раскладка его не включает.",
                StudioProjectionCaveat.GlobalShellMode=>"Глобальный режим Windows/macOS не переключается.",
                StudioProjectionCaveat.WidgetProviderSettings=>"Погода, единицы, источники данных и включение виджетов вне раскладки.",
                StudioProjectionCaveat.DockAndAppearance=>"Dock, размеры, темы, уведомления, горячие клавиши и автозапуск не меняются.",
                _=>"Никаких операций Windows, Bluetooth, звука, ночного света или оборудования."};
            top.Children.Add(T("• "+text,11,kit.Secondary,400,true));
        }
        return Card(Scroll(top),12);
    }
    UIElement UnavailableObserved(){
        var result=observed;string file=result?.Source switch{StudioObservedSource.CenterV2=>"Пункт управления v2",StudioObservedSource.WidgetsV1=>"Виджеты v1",_=>"Два файла раскладки"};
        string reason=result?.Status switch{StudioObservedStatus.Malformed=>"Файл повреждён или версия/поля не поддерживаются.",
            StudioObservedStatus.ChangedDuringRead=>"Файл изменился во время чтения.",StudioObservedStatus.UnsafePath=>"Небезопасный путь к файлу.",
            StudioObservedStatus.IoFailure=>"Не удалось прочитать файл (доступ или занятость).",_=>"Файл недоступен или отсутствует."};
        var notice=T(file+" · "+reason,14,kit.Warning,600,true);AutomationProperties.SetAutomationId(notice,"Studio.Observed.Unavailable");
        var body=Stack(Row((0,T("Сравнение с текущими настройками",16,null,600,true)),(-1,B("← Черновик","Studio.Applicability.Close",CloseApplicability,true,"Ghost",30))),
            Gap(10),T(reviewFixture?"ТЕСТОВЫЕ ФАЙЛЫ · только чтение":"Явный запрос · только чтение двух файлов",11,kit.Accent,600,true),Gap(6),
            Card(Stack(notice,Gap(5),T("Сравнение недоступно. Пример или значения по умолчанию не подставляются; ни один файл не изменён.",12,kit.Secondary,400,true)),9,kit.CardFill),Gap(8),
            B("Повторить чтение","Studio.Observed.Refresh",OpenObserved,observe!=null,"Secondary",32));
        return Card(Scroll(body),12);
    }
    UIElement StatusTile(string label,int count,Brush ink)=>Card(Stack(T(count.ToString(),19,ink,600),T(label,10,kit.Secondary,400,true)),7,kit.CardFill,8);
    UIElement ApplicabilityRow(StudioApplicabilityRow row,bool isObserved){
        string name=row.Field switch{StudioProjectionField.Order=>"Порядок",StudioProjectionField.Hidden=>"Скрытые элементы",_=>"Широкие виджеты"};
        string status=row.Status switch{StudioProjectionStatus.AlreadyMatches=>"Совпадает",StudioProjectionStatus.WouldChange=>"Изменилось бы",_=>"Несовместимо"};
        var ink=row.Status switch{StudioProjectionStatus.AlreadyMatches=>kit.Success,StudioProjectionStatus.WouldChange=>kit.Accent,_=>kit.Warning};
        string prefix="Studio.Applicability.Row."+row.Target+"."+row.Field+".";
        var badge=T(status,11,ink,600,true);AutomationProperties.SetAutomationId(badge,prefix+"Status");
        var body=Stack(Row((0,T(name,12,null,600,true)),(-1,badge)));
        void Line(string id,string label,IEnumerable<string> values){
            var t=T(label+": "+(values.Any()?string.Join(" · ",values.Select(Name)):"нет"),11,kit.Secondary,400,true);
            AutomationProperties.SetAutomationId(t,prefix+id);body.Children.Add(t);
        }
        Line("Current",isObserved?"В файле":"В примере",row.Current);
        if(!row.WindowsRequested.IsDefault)Line("Windows","Запрошено Windows",row.WindowsRequested);
        if(!row.MacOSRequested.IsDefault)Line("MacOS","Запрошено macOS",row.MacOSRequested);
        if(row.RepresentableValue.IsDefault){
            var t=T("Общий вариант не выбран: в текущей схеме поле одно для обоих режимов.",11,kit.Warning,600,true);
            AutomationProperties.SetAutomationId(t,prefix+"Representable");body.Children.Add(t);
        }else Line("Representable","Представимое значение",row.RepresentableValue);
        return Card(body,7,kit.CardFill,8);
    }
    UIElement ChangeCard(StudioChange c){
        var content=Stack(T(Field(c.Key.Field)+" · "+c.Key.Id,12,null,600,true));
        if(c.Key.Field==StudioField.Profile){
            // Profile creation/deletion is one atomic planner field, but review
            // must disclose every typed value committed or removed in both modes.
            if(c.Before?.Profile is {} before)content.Children.Add(ProfileEvidence(before,"Before","Удаляемый профиль"));
            if(c.After?.Profile is {} after)content.Children.Add(ProfileEvidence(after,"After","Добавляемый профиль"));
        }else content.Children.Add(T((c.Key.Mode?.ToString()??"Профиль")+" · "+Value(c.Before)+" → "+Value(c.After),11,kit.Secondary,400,true));
        return Card(content,7,kit.CardFill,8);
    }
    UIElement ProfileEvidence(StudioProfile p,string phase,string title){
        var s=Stack(Gap(4),T(title+": "+p.Name+" · ID: "+p.Id,12,kit.Text,500,true));
        foreach(var mode in Enum.GetValues<StudioMode>()){
            var l=p.For(mode);string prefix="Studio.Change.Profile."+p.Id+"."+phase+"."+mode+".";
            s.Children.Add(Gap(4));s.Children.Add(T(mode==StudioMode.MacOS?"macOS":"Windows",11,kit.Accent,600));
            void Line(string field,string label,IEnumerable<string> ids){
                var t=T(label+": "+(ids.Any()?string.Join(" · ",ids.Select(Name)):"нет"),11,kit.Secondary,400,true);
                AutomationProperties.SetAutomationId(t,prefix+field);s.Children.Add(t);
            }
            Line("CenterOrder","Порядок управления",l.CenterOrder);Line("CenterHidden","Скрыто управление",l.CenterHidden);
            Line("WidgetOrder","Порядок виджетов",l.WidgetOrder);Line("WidgetHidden","Скрытые виджеты",l.WidgetHidden);
            Line("WidgetWide","Широкие виджеты",l.WidgetWide);
        }
        return s;
    }
    static string Field(StudioField f)=>f switch{
        StudioField.Profile=>"Профиль",StudioField.Name=>"Название",StudioField.Assignment=>"Метка экрана",
        StudioField.CenterOrder=>"Порядок управления",StudioField.CenterHidden=>"Скрытые элементы управления",
        StudioField.WidgetOrder=>"Порядок виджетов",StudioField.WidgetHidden=>"Скрытые виджеты",StudioField.WidgetWide=>"Широкие виджеты",_=>"Изменение"};
    static string Value(StudioValue? value)=>value is null?"—":value.Profile is {} p?p.Name:
        value.Text??(value.Items.IsDefaultOrEmpty?"нет":string.Join(" · ",value.Items.Select(Name)));
    UIElement Desktop(StudioLayout layout){
        var grid=new Grid{Height=158,ClipToBounds=true,Background=new LinearGradientBrush(
            kit.Dark?Kit.ColorOf("38414B"):Kit.ColorOf("B8C6D9"),kit.Dark?Kit.ColorOf("6D6678"):Kit.ColorOf("C5B7C7"),23)};
        grid.RowDefinitions.Add(new(){Height=new GridLength(20)});grid.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        grid.RowDefinitions.Add(new(){Height=new GridLength(26)});
        if(layout.Mode==StudioMode.MacOS)Place(grid,new Border{Background=kit.Shell,Padding=new(4,1,4,1),
            Child=Row((0,T("GlassKit    Studio",10,kit.Text,500)),(-1,T("Пункт управления",9,kit.Text)))},0);
        var middle=new Grid{Margin=new(6,5,6,5)};
        middle.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});middle.ColumnDefinitions.Add(new(){Width=new GridLength(6)});
        middle.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var tools=new WrapPanel();
        foreach(var key in layout.VisibleCenter)tools.Children.Add(new Border{Background=kit.Selection,CornerRadius=new(5),
            Padding=new(4,3,4,3),Margin=new(0,0,3,3),Child=T(Name(key),10)});
        var widgets=new WrapPanel();
        foreach(var key in layout.VisibleWidgets)widgets.Children.Add(new Border{Background=kit.CardFill,CornerRadius=new(5),
            Padding=new(layout.WidgetWide.Contains(key)?8:4,3,4,3),Margin=new(0,0,3,3),Child=T(Name(key),10)});
        Place(middle,Card(Stack(T("Управление",10,null,600),Gap(3),tools),6,kit.Raised,8),0,0);
        Place(middle,Card(Stack(T("Виджеты",10,null,600),Gap(3),widgets),6,kit.Raised,8),0,2);
        Place(grid,middle,1);
        var dock=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
        foreach(var symbol in new[]{"П","D","W","S"})dock.Children.Add(new Border{Background=kit.Selection,CornerRadius=new(4),
            Width=18,Height=18,Margin=new(2,0,2,0),Child=new TextBlock{Text=symbol,FontFamily=kit.Font,FontSize=10,
                Foreground=kit.Text,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
        Place(grid,new Border{Background=kit.Shell,CornerRadius=new(layout.Mode==StudioMode.MacOS?10:4),Child=dock,
            Padding=new(6,3,6,3),HorizontalAlignment=layout.Mode==StudioMode.MacOS?HorizontalAlignment.Center:HorizontalAlignment.Stretch},2);
        return new Border{Child=grid,CornerRadius=new(8),BorderBrush=kit.Edge,BorderThickness=new(1)};
    }
    UIElement Properties(){
        var l=model.Layout;
        var win=B("Windows","Studio.Mode.Windows",()=>model.SetMode(StudioMode.Windows));
        var mac=B("macOS","Studio.Mode.MacOS",()=>model.SetMode(StudioMode.MacOS));
        (model.Mode==StudioMode.MacOS?mac:win).Background=kit.Selection;
        var s=Stack(T("Редактор раскладки",16,null,600),Gap(6),Row((0,win),(4,new Border()),(0,mac)),
            Gap(8),T("Пункт управления",14,null,600),T("Видимость и порядок",11,kit.Secondary));
        void Add(IEnumerable<string> order,IEnumerable<string> hidden,string prefix,Action<string> toggle,Action<string,int> move,bool widgets){
            var list=order.ToArray();
            for(int i=0;i<list.Length;i++){
                string key=list[i];bool visible=!hidden.Contains(key);
                var tick=GlyphButton((visible?"Скрыть ":"Показать ")+Name(key),"Studio."+prefix+".Toggle."+key,()=>toggle(key),CanEditHere,
                    visible?"✓":"○",24,visible?kit.Accent:kit.Muted,12,600);
                var up=GlyphButton("Выше "+Name(key),"Studio."+prefix+".Up."+key,()=>move(key,-1),CanEditHere&&i>0,"↑",22,kit.Text);
                var down=GlyphButton("Ниже "+Name(key),"Studio."+prefix+".Down."+key,()=>move(key,1),CanEditHere&&i+1<list.Length,"↓",22,kit.Text);
                Grid row=widgets?Row((24,tick),(0,T(Name(key),12,visible?kit.Text:kit.Muted)),
                    (44,GlyphButton("Ширина "+Name(key),"Studio.Widget.Wide."+key,()=>model.ToggleWide(key),CanEditHere,l.WidgetWide.Contains(key)?"Шир.":"Узк.",44,kit.Accent,10)),
                    (22,up),(22,down)):
                    Row((24,tick),(0,T(Name(key),12,visible?kit.Text:kit.Muted)),(22,up),(22,down));
                s.Children.Add(Card(row,1,kit.CardFill,7));s.Children.Add(Gap(2));
            }
        }
        Add(l.CenterOrder,l.CenterHidden,"Center",model.ToggleCenter,model.MoveCenter,false);
        s.Children.Add(Gap(8));s.Children.Add(T("Виджеты",14,null,600));s.Children.Add(T("Видимость, порядок и ширина",11,kit.Secondary));
        Add(l.WidgetOrder,l.WidgetHidden,"Widget",model.ToggleWidget,model.MoveWidget,true);
        return Card(Scroll(s),10);
    }
    UIElement Footer(){
        var status=Stack(T(showApplicability?(observedMode?"Сравнение только для чтения · вернитесь к черновику для записи профиля.":"Тестовый пример · вернитесь к черновику для записи профиля."):error??model.Status,12,showApplicability?kit.Accent:error!=null||model.Blocked||model.Conflict?kit.Error:model.ReviewReady?kit.Success:kit.Text,600,true),
            T("Никакие системные настройки не применяются.",11,kit.Secondary,400,true));
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        foreach(var b in new[]{
            B(model.Dirty?"Сбросить и загрузить":"Загрузить заново","Studio.Reload",model.Reload,!showApplicability,"Ghost",33),
            B("Сбросить","Studio.Reset",model.Discard,CanEditHere&&model.Dirty,"Ghost",33),
            B("Отменить запись","Studio.Undo",()=>model.Undo(DateTimeOffset.UtcNow),model.CanUndo&&!showApplicability,"Secondary",33),
            B("Проверить","Studio.Review",model.Review,CanEditHere&&model.Dirty&&!model.ReviewReady,"Secondary",33),
            SaveButton()}){
            b.Margin=new(3,3,0,0);actions.Children.Add(b);
        }
        return Card(Stack(status,actions),9,kit.ContentPlate,11);
    }
}
