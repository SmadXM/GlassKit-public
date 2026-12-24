using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Automation;
using Microsoft.Win32;

namespace GlassKit.Clipboard;
internal sealed partial class Inspector:Window{
    [DllImport("dwmapi")]static extern int DwmSetWindowAttribute(nint h,int attr,in int value,int cb);
    readonly bool fixture;readonly SharedLook? sample;
    readonly History history=new();readonly HashSet<string> denied=new(LocalClipboard.DefaultExcluded,StringComparer.OrdinalIgnoreCase);
    readonly TextBox query=new(); readonly StackPanel rows=new();readonly ContentControl details=new();readonly TextBlock note=new();
    SharedLook? renderedLook;
    Kit k=null!;Clip? current;string info="Записи только в памяти. При закрытии окна история исчезнет.";
    volatile bool locked;
    bool auto,filterPins,subscribed,settings;uint last;HwndSource? host;nint hwnd;
    TextBlock counter=null!;Button pinFilter=null!,automatic=null!;
    internal Inspector(SharedLook? demo){
        sample=demo;fixture=demo!=null;Title=ClipboardMark.DisplayName;Width=890;Height=585;MinWidth=650;MinHeight=420;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;UseLayoutRounding=true;
        query.TextChanged+=(_,_)=>Refresh();
        query.KeyDown+=(_,e)=>{if(e.Key==Key.Escape){query.Clear();e.Handled=true;}};
        SourceInitialized+=(_,_)=>{
            hwnd=new WindowInteropHelper(this).Handle;
            if(!fixture){host=HwndSource.FromHwnd(hwnd);host?.AddHook(Message);SystemEvents.UserPreferenceChanged+=ThemeChanged;SystemEvents.SessionSwitch+=SessionChanged;}
            Frame();};
        StateChanged+=(_,_)=>Watch();
        Closed+=(_,_)=>{auto=false;Watch();host?.RemoveHook(Message);if(!fixture){SystemEvents.UserPreferenceChanged-=ThemeChanged;SystemEvents.SessionSwitch-=SessionChanged;}history.Items.Clear();};
        if(!fixture)Activated+=(_,_)=>{if(SharedLook.Load()!=renderedLook)Frame();};
        Frame();
    }
    void SessionChanged(object sender,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.ConsoleDisconnect||e.Reason==SessionSwitchReason.RemoteDisconnect)locked=true;
        else if(e.Reason==SessionSwitchReason.SessionUnlock||e.Reason==SessionSwitchReason.ConsoleConnect||e.Reason==SessionSwitchReason.RemoteConnect)locked=false;
        else return;
        Dispatcher.BeginInvoke(Watch);
    }
    void ThemeChanged(object? s,UserPreferenceChangedEventArgs e)=>Dispatcher.BeginInvoke(Frame);
    static void Unparent(FrameworkElement el){if(el.Parent is Panel p)p.Children.Remove(el);else if(el.Parent is Border b)b.Child=null;else if(el.Parent is ContentControl c)c.Content=null;}
    void Frame(){
        var look=sample??SharedLook.Load();renderedLook=look;k=new Kit(look.Theme,look.Effects,Material.Hybrid,look.Motion,style:look.Material);
        bool glass=false;if(hwnd!=0){
            int dark=k.Dark?1:0,back=k.BackdropType(GlassWindowRole.Main);
            DwmSetWindowAttribute(hwnd,20,dark,4);glass=DwmSetWindowAttribute(hwnd,38,back,4)==0&&!k.Solid;
            if(glass&&!fixture)HwndSource.FromHwnd(hwnd)!.CompositionTarget.BackgroundColor=Colors.Transparent;
        }
        foreach(var x in new FrameworkElement[]{query,rows,details,note})Unparent(x);
        Background=glass&&!fixture?Brushes.Transparent:k.Raised;
        var body=new DockPanel{Margin=new Thickness(24,16,24,16)};
        var shell=new Border{Background=fixture||glass?k.Shell:k.Raised,Child=body};
        Content=shell;FontFamily=k.Font;
        var mark=ClipboardMark.Icon(k);Icon=mark;
        var badge=new Image{Source=mark,Width=36,Height=36,HorizontalAlignment=HorizontalAlignment.Left};
        AutomationProperties.SetName(badge,ClipboardMark.DisplayName);
        var header=Row((46,badge),(0,Stack(k.Label(ClipboardMark.DisplayName,24,k.Text,600),
            k.Label("Буфер обмена",12,k.Secondary,500))),(-1,k.Button(settings?"К истории":"Параметры",()=>{settings=!settings;Frame();},"Ghost",36)));
        DockPanel.SetDock(header,Dock.Top);body.Children.Add(header);
        query.FontSize=15;query.Foreground=query.CaretBrush=k.Text;query.Background=Brushes.Transparent;query.BorderThickness=new Thickness(0);
        query.Padding=new Thickness(4);query.VerticalContentAlignment=VerticalAlignment.Center;query.ToolTip="Поиск по тексту сохранённых записей";
        AutomationProperties.SetName(query,"Поиск по истории");
        var search=Row((30,k.Icon("search",16,k.Secondary)),(0,query));
        var searchBox=new Border{Background=k.ContentPlate,BorderBrush=k.Edge,BorderThickness=new(k.Contrast?1:0),CornerRadius=new(12),Margin=new(0,16,0,16),Padding=new(6,1,6,1),Height=38,Child=search};
        {var placeholder=k.Label("Поиск по истории",13,k.Muted);placeholder.Margin=new(6,0,0,0);placeholder.IsHitTestVisible=false;Grid.SetColumn(placeholder,1);search.Children.Add(placeholder);
            var bind=new System.Windows.Data.Binding("Text.Length"){Source=query};
            var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(VisibilityProperty,Visibility.Collapsed));var trigger=new DataTrigger{Binding=bind,Value=0};trigger.Setters.Add(new Setter(VisibilityProperty,Visibility.Visible));style.Triggers.Add(trigger);placeholder.Style=style;}
        if(!settings){DockPanel.SetDock(searchBox,Dock.Top);body.Children.Add(searchBox);}
        var bottom=new StackPanel{Margin=new Thickness(0,10,0,0)};
        bottom.Children.Add(new Border{Height=1,Background=k.Edge});
        note.Foreground=k.Text;note.FontSize=13;note.TextWrapping=TextWrapping.Wrap;note.Margin=new(0,5,0,0);note.Text=info;
        automatic=k.Button(auto?"Пауза истории":"Включить автоисторию",ToggleAuto,"Ghost",32);
        var status=Row((0,k.Label("Только локально · в памяти",13,k.Text)),(-1,automatic));
        bottom.Children.Add(status);bottom.Children.Add(note);
        DockPanel.SetDock(bottom,Dock.Bottom);body.Children.Add(bottom);
        if(settings){body.Children.Add(Preferences());return;}
        var split=new Grid();split.ColumnDefinitions.Add(new(){Width=new GridLength(34,GridUnitType.Star),MinWidth=188});
        split.ColumnDefinitions.Add(new(){Width=new GridLength(1)});split.ColumnDefinitions.Add(new(){Width=new GridLength(66,GridUnitType.Star)});
        body.Children.Add(split);
        var left=new DockPanel{Margin=new(0,0,12,0)};split.Children.Add(left);
        counter=k.Label("",15,k.Text,550);pinFilter=k.Button(filterPins?"Все":"Закреплённые",()=>{filterPins=!filterPins;Frame();},"Ghost",30);
        var label=Row((0,counter),(-1,pinFilter));DockPanel.SetDock(label,Dock.Top);left.Children.Add(label);
        var capture=k.Button("Сохранить из буфера",()=>Capture(true),"Secondary",36);capture.Margin=new(0,8,0,0);DockPanel.SetDock(capture,Dock.Bottom);left.Children.Add(capture);
        left.Children.Add(k.ScrollChrome(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled}));
        var divider=new Border{Background=k.Edge};Grid.SetColumn(divider,1);split.Children.Add(divider);
        details.HorizontalContentAlignment=HorizontalAlignment.Stretch;details.VerticalContentAlignment=VerticalAlignment.Stretch;details.Margin=new(16,0,0,0);Grid.SetColumn(details,2);split.Children.Add(details);
        Refresh();
    }
    void Refresh(){
        if(k==null||settings||counter==null)return;
        var list=history.Filter(query.Text,filterPins).ToArray();
        if(current==null||!list.Contains(current))current=list.FirstOrDefault();
        rows.Children.Clear();counter.Text=(filterPins?"Закреплено":"История")+" · "+list.Length;
        foreach(var c in list){
            var meta=k.Label((c.Pinned?"На сеанс · ":"")+c.Time.ToString("HH:mm")+" · "+c.Kind,11,k.Secondary);
            var item=k.Button(c.Title,()=>{current=c;Refresh();},"Ghost",52,Stack(k.Label(c.Title,15,k.Text,c==current?600:500),meta));
            item.HorizontalContentAlignment=HorizontalAlignment.Stretch;item.Padding=new(10,4,8,4);
            if(c==current){item.Background=k.Selection;item.BorderBrush=k.Contrast?k.Edge:Brushes.Transparent;}rows.Children.Add(item);
        }
        details.Content=current is {} active?Preview(active):Stack(k.Label(history.Items.Count==0?"Пока ничего нет":"Нет совпадений",22,k.Text,600),Gap(8),Wrap(history.Items.Count==0?"Нажми «Сохранить из буфера», чтобы добавить одну запись. Автоистория необязательна.":"Измени запрос или отключи фильтр закреплений."));
    }
    TextBlock Wrap(string t){var label=k.Label(t,14,k.Secondary);label.TextWrapping=TextWrapping.Wrap;return label;}
    UIElement Preview(Clip c){
        var dock=new DockPanel();
        var header=Stack(k.Label("ПРОСМОТР · "+c.Kind.ToUpperInvariant(),11,k.Accent,650),Gap(8),k.Label(c.Title,20,k.Text,600),
            k.Label(c.Time.ToString("dd MMM · HH:mm")+"   ·   "+(c.Text!=null?c.Text.Length+" симв.":$"{c.Width} × {c.Height} пикс."),12,k.Secondary),Gap(12));
        DockPanel.SetDock(header,Dock.Top);dock.Children.Add(header);
        var actions=new WrapPanel{Margin=new(0,10,0,0)};
        void Act(string label,Action f,string kind="Ghost"){var b=k.Button(label,f,kind,32);b.Margin=new(0,0,6,3);actions.Children.Add(b);}
        Act("Скопировать",()=>Put(c),"Primary");
        Act(c.Pinned?"Открепить":"Закрепить на сеанс",()=>{c.Pinned=!c.Pinned;Status(c.Pinned?"Запись закреплена до закрытия окна.":"Закрепление снято.");Refresh();});
        Act("Удалить",()=>{history.Items.Remove(c);Status("Запись удалена из истории окна.");Refresh();},"Danger");
        if(c.Json() is {} pretty)Act("Копировать JSON",()=>Put(new Clip{Text=pretty}));
        var fields=c.Fields();
        if(fields.Length>0){
            var menu=new ContextMenu{Background=k.Raised,Foreground=k.Text};
            foreach(var field in fields){
                var item=new MenuItem{Header=field.Name.Replace("_","__"),Foreground=k.Text,Background=k.Raised};
                item.Click+=(_,_)=>Put(new Clip{Text=field.Value});menu.Items.Add(item);
            }
            var fieldsButton=k.Button("Поле JSON ▾",null,"Ghost",32);
            fieldsButton.Click+=(_,_)=>{menu.PlacementTarget=fieldsButton;menu.IsOpen=true;};actions.Children.Add(fieldsButton);
        }
        DockPanel.SetDock(actions,Dock.Bottom);dock.Children.Add(actions);
        if(c.Text==null)dock.Children.Add(new Image{Source=c.Image(),Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Left});
        else{
            var preview=new TextBox{Text=c.Json()??c.Text,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontSize=15,
                Background=k.ContentPlate,Foreground=k.Text,CaretBrush=k.Text,Padding=new(12),BorderThickness=new(0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            if(c.Json()!=null)preview.FontFamily=new("Cascadia Mono, Consolas");AutomationProperties.SetName(preview,"Содержимое записи");dock.Children.Add(preview);
        }
        return dock;
    }
    void Status(string text){info=note.Text=text;}
    void ToggleAuto(){
        if(!auto&&!fixture&&MessageBox.Show(this,"Добавлять последующие копирования, пока это окно открыто? В свёрнутом окне запись приостановлена; после закрытия история исчезнет.","Автоистория на этот сеанс",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        auto=!auto;Watch();Status(auto?"Автоистория включена на этот сеанс.":"Автоистория выключена. Доступно ручное сохранение.");Frame();
    }
    void Watch(){
        if(fixture||hwnd==0)return;
        bool enable=!locked&&auto&&IsVisible&&WindowState!=WindowState.Minimized;
        if(enable==subscribed)return;
        if(enable){last=LocalClipboard.GetClipboardSequenceNumber();subscribed=LocalClipboard.AddClipboardFormatListener(hwnd);if(!subscribed){auto=false;Status("Не удалось включить автоисторию.");}}
        else{LocalClipboard.RemoveClipboardFormatListener(hwnd);subscribed=false;}
    }
    nint Message(nint w,int m,nint a,nint b,ref bool handled){
        if(m==0x031D&&!locked&&subscribed&&auto&&WindowState!=WindowState.Minimized){
            var seq=LocalClipboard.GetClipboardSequenceNumber();if(seq!=last){last=seq;Capture(false);}
        }return 0;
    }
    void Capture(bool manual){
        if(fixture){Status("Демонстрация: системный буфер недоступен.");return;}
        if(locked)return;
        var c=LocalClipboard.Read(hwnd,denied,out var s);
        if(c!=null){var added=history.Add(c);if(added==null){s="Лимит истории: открепи запись, чтобы освободить место.";}else{if(manual){current=added;query.Clear();filterPins=false;}if(manual)Frame();else Refresh();}}
        if(manual||c!=null)Status(s);
    }
    void Put(Clip c){
        if(fixture){Status("Демонстрация: системный буфер не изменён.");return;}
        Status(LocalClipboard.Put(c)?"Скопировано. Вставь вручную через Ctrl+V.":"Буфер занят. Попробуй скопировать ещё раз.");
    }
    UIElement Preferences(){
        var panel=Stack(k.Label("Приватность и история",20,k.Text,600),Gap(8),Wrap("Содержимое не записывается на диск и не отправляется в сеть. Закрепления, исключения и выбор автоистории действуют до закрытия окна."),Gap(16),
            k.Label("Исключить приложения",15,k.Text,600),Wrap("Имена процессов через запятую, например notepad.exe. Известные менеджеры паролей и помеченные источником конфиденциальные данные пропускаются всегда."));
        var exclusions=new TextBox{Text=string.Join(", ",denied.Except(LocalClipboard.DefaultExcluded,StringComparer.OrdinalIgnoreCase)),Background=k.ContentPlate,Foreground=k.Text,CaretBrush=k.Text,Margin=new(0,8,0,8),Padding=new(6),MaxLength=1500};
        AutomationProperties.SetName(exclusions,"Исключения приложений");panel.Children.Add(exclusions);
        panel.Children.Add(k.Button("Применить исключения",()=>{
            denied.Clear();denied.UnionWith(LocalClipboard.DefaultExcluded);
            foreach(string name in exclusions.Text.Split([',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){var n=name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?name[..^4]:name;if(n.Length is >0 and <=128)denied.Add(n);}
            Status("Исключения применены на этот сеанс.");},"Secondary",34));
        panel.Children.Add(Gap(16));panel.Children.Add(k.Label("Шаблон на этот сеанс",15,k.Text,600));panel.Children.Add(Wrap("Добавь свой текст: появится закреплённая запись, но системный буфер не изменится."));
        var template=new TextBox{MaxLength=8192,AcceptsReturn=true,MinHeight=42,TextWrapping=TextWrapping.Wrap,Margin=new(0,6,0,6),Padding=new(6),Background=k.ContentPlate,Foreground=k.Text,CaretBrush=k.Text};
        AutomationProperties.SetName(template,"Текст нового шаблона");panel.Children.Add(template);
        panel.Children.Add(k.Button("Добавить шаблон",()=>{
            if(string.IsNullOrWhiteSpace(template.Text)){Status("Сначала введи текст шаблона.");return;}
            var added=history.Add(new(){Text=template.Text});if(added==null){Status("Нет места для нового шаблона.");return;}
            added.Pinned=true;current=added;query.Clear();filterPins=false;settings=false;template.Clear();Status("Шаблон закреплён в истории этого окна.");Frame();
        },"Secondary",34));
        panel.Children.Add(Gap(16));panel.Children.Add(k.Button("Очистить историю этого окна",()=>{
            if(history.Items.Count==0)return;
            if(!fixture&&MessageBox.Show(this,"Удалить все записи, включая закреплённые? Системный буфер не изменится.","Очистить историю",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            history.Items.Clear();current=null;Status("История очищена.");},"Danger",34));
        return k.ScrollChrome(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
    }
    internal void Seed(params Clip[] items){foreach(var c in items)history.Add(c);current=items.LastOrDefault();Refresh();}
}
