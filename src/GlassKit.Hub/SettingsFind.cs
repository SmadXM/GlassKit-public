using System.Windows.Automation;
using System.Windows.Input;
using InputKey=System.Windows.Input.Key;

namespace GlassKit.Hub;

sealed partial class Hub{
    // Static index of our own settings only: no files, app inventory, clipboard or query history.
    sealed record SettingHit(int Page,string Name,string Anchor,string Words);
    static readonly SettingHit[] index=[
        new(2,"Материал панелей","Материал","внешний вид стекло оформление прозрачность liquid frosted graphite glass material"),
        new(2,"Тема и эффекты","Тема","цвет темная светлая темная системная перламутр сумерки eco balanced theme effects"),
        new(2,"Анимации интерфейса","Анимации интерфейса","движение эффекты motion"),
        new(7,"Автоскрытие Dock","Автоматически скрывать плавающие панели","auto hide autohide скрыть док плавающие панели"),
        new(7,"Полоски скрытых панелей","Показывать полоски скрытых панелей","dock док скрытые панели отметка край индикатор handles"),
        new(7,"Закрепить центральный Dock","Закрепить центральный Dock","док клавиша сочетание горячие клавиши pin hotkey"),
        new(7,"Режим оболочки: Windows или macOS","Режим оболочки","макос виндовс верхняя строка меню menu bar режим macos windows"),
        new(7,"Клавиатура меню macOS","Клавиатура меню macOS","клавиатура ctrl f2 f3 f8 меню status dock"),
        new(7,"Постоянно показывать центральный Dock","Постоянно показывать центральный Dock","док постоянно всегда видимый центральная панель"),
        new(7,"Glass Corners · горячие углы","Glass Corners","горячие углы угол hot corners capture ножницы рабочий стол task view"),
        new(7,"Размер значков Dock","Размер значков","док высота панель размер magnify icon"),
        new(7,"Увеличение значков Dock","Увеличение при наведении","док наведение масштаб magnify zoom"),
        new(7,"Резервировать пространство","Резервировать пространство для панели","dock док экран рабочая область reserve"),
        new(3,"Интеграция Glass Audio с Dock","Интеграция Glass Audio с Dock","звук карточка громкость колесо сессии индикатор аудио integrations"),
        new(8,"Пункт управления: звук и устройства","Системный звук","control center быстрые настройки микрофон microphone звук громкость вывод вход группа блоков"),
        new(8,"Быстрые настройки: порядок блоков","Порядок и видимость блоков","bluetooth wifi сеть яркость медиаплеер control center"),
        new(9,"Календарь в уведомлениях","Показывать календарь","уведомления календарь дата месяц calendar"),
        new(9,"Группы уведомлений","Группировать по приложениям","уведомления группировать оповещения notifications"),
        new(9,"Индикатор уведомлений Dock","Индикатор новых уведомлений в Dock","уведомления новые значок badge"),
        new(10,"Размер виджета погоды","Компактная погода","размер маленький широкий виджет compact weather"),
        new(10,"Город и единицы погоды","Город","виджеты город погода координаты прогноз температура weather"),
        new(10,"Видимые виджеты","Процессор","телеметрия процессор видеокарта сеть накопители батарея cpu gpu ram"),
        new(11,"Горячая клавиша поиска","Сочетание клавиш","поиск запуск launcher shortcut hotkey"),
        new(11,"Источники поиска","Источники поиска","файлы приложения поиск launcher providers"),
        new(11,"История запусков","История запусков","поиск запуск launcher history"),
        new(12,"История буфера на сеанс","Локальная история буфера","буфер обмена clipboard автоистория исключения закрепления"),
        new(13,"Быстрый просмотр файлов","Быстрый просмотр файлов","файл pdf preview look просмотр"),
        new(15,"Файловая полка","Файловая полка","файлы папки glass drop shelf перемещение файлов полка"),
        new(14,"Раскладки окон","Раскладки окон","группы окон workspace пространства окна"),
        new(16,"Glass Studio · профили","Редактор профилей","studio профили раскладка порядок виджеты редактор"),
        new(17,"Glass Actions · сценарии","Локальные сценарии","actions рецепты сценарии действия макрос подтверждение"),
        new(18,"Glass Workspace Pro · раскладки v2","Библиотека раскладок v2","workspace pro редактор раскладки окна профиль набор"),
        new(5,"Запуск при входе в Windows","Запуск при входе в Windows","автозапуск startup login вход загрузка"),
        new(5,"Папка управляемых установок","Управляемые установки","расположение установки диск путь"),
        new(4,"Локальные обновления","Установка из ZIP","обновление версия пакет zip откат")];
    static string Norm(string s)=>s.Trim().ToLowerInvariant().Replace('ё','е');
    static IEnumerable<SettingHit> FindHits(string q){
        var tokens=Norm(q).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(tokens.Length==0)return [];
        return index.Where(v=>tokens.All(t=>Norm(v.Name+" "+v.Anchor+" "+v.Words).Contains(t,StringComparison.Ordinal)))
            .OrderBy(v=>Norm(v.Name).StartsWith(Norm(q),StringComparison.Ordinal)?0:Norm(v.Name).Contains(Norm(q),StringComparison.Ordinal)?1:2)
            .Take(16);
    }
    TextBox? searchInput;
    string query="";
    bool HasQuery=>!string.IsNullOrWhiteSpace(query);
    FrameworkElement Finder(){
        var field=new TextBox{Text=query,MaxLength=120,Height=34,FontSize=14,FontFamily=kit.Font,Foreground=kit.Text,
          Background=Brushes.Transparent,BorderThickness=new(0),CaretBrush=kit.Text,VerticalContentAlignment=VerticalAlignment.Center,Padding=new(6,0,4,0)};
        AutomationProperties.SetName(field,"Найти настройку");field.ToolTip=kit.Tip("Найти настройку  ·  Ctrl+F");
        var area=new Grid();var hint=T("Найти настройку",13,kit.Muted);hint.Margin=new(6,0,0,0);hint.IsHitTestVisible=false;
        area.Children.Add(field);area.Children.Add(hint);hint.Visibility=field.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        searchInput=field;
        field.TextChanged+=(_,_)=>{query=field.Text;hint.Visibility=field.Text.Length==0?Visibility.Visible:Visibility.Collapsed;viewport.ScrollToTop();RenderPage();};
        field.PreviewKeyDown+=(_,e)=>{
            if(e.Key is not (InputKey.Down or InputKey.Enter)||!HasQuery)return;
            var first=FindHits(query).FirstOrDefault();if(first==null)return;
            e.Handled=true;
            if(e.Key==InputKey.Enter)OpenSetting(first);
            else{var b=Walk<Button>(viewport).FirstOrDefault(v=>AutomationProperties.GetName(v)=="Перейти: "+first.Name);b?.Focus();}
        };
        return new Border{Child=Row((24,kit.Icon("search",16,kit.Muted)),(0,area)),Background=kit.Inset,
            BorderBrush=kit.Contrast?kit.Text:kit.Edge,BorderThickness=new(1),CornerRadius=new(8),Padding=new(6,0,2,0),Margin=new(0,0,0,12)};
    }
    void FindKeys(object sender,KeyEventArgs e){
        if(e.Key==InputKey.F&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;searchInput?.Focus();searchInput?.SelectAll();}
        else if(e.Key==InputKey.Escape&&HasQuery&&searchInput!=null){e.Handled=true;searchInput.Clear();searchInput.Focus();}
    }
    static IEnumerable<T> Walk<T>(DependencyObject root) where T:DependencyObject{
        if(root is T item)yield return item;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var c in Walk<T>(VisualTreeHelper.GetChild(root,i)))yield return c;
    }
    void OpenSetting(SettingHit hit){
        Navigate(hit.Page);
        // A missing conditional control (e.g. Dock is stopped) leaves its actual explanation visible instead.
        var body=viewport.Content as FrameworkElement;if(body==null)return;
        body.UpdateLayout();
        var anchor=Walk<FrameworkElement>(body).FirstOrDefault(v=>v is TextBlock t&&t.Text==hit.Anchor||AutomationProperties.GetName(v)==hit.Anchor);
        (anchor??body).BringIntoView();
        if(anchor is Control c&&c.Focusable)c.Focus();
        else{var target=anchor??body;target.Focusable=true;KeyboardNavigation.SetIsTabStop(target,false);target.Focus();}
    }
    void Results(){
        var hits=FindHits(query).ToArray();
        var list=Stack(T("Параметры GlassKit",13,kit.Secondary),Gap(4),T("Результаты поиска",26,null,600),Gap(8),
            T(hits.Length==0?"Настроек не найдено":$"Найдено: {hits.Length}",14,kit.Secondary),Gap(16));list.Margin=new(30,26,30,26);
        foreach(var hit in hits){
            var b=kit.Button("Перейти: "+hit.Name,()=>OpenSetting(hit),"Ghost",52,Row((30,kit.Icon(symbols[hit.Page],18,kit.Accent)),
                (0,Stack(T(hit.Name,15,null,550),T(pages[hit.Page],12,kit.Secondary))),(18,T("›",16,kit.Muted))));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new(10,0,10,0);list.Children.Add(b);
        }
        if(hits.Length==0)list.Children.Add(T("Попробуйте название функции, например «погода» или «автоскрытие».",14,kit.Secondary));
        viewport.Content=list;
    }
}
