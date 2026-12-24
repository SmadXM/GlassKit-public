namespace GlassKit.DesignGallery;

partial class Studio
{
    string[] Themes=>L("Системная|Светлая|Тёмная","System|Light|Dark");
    string[] Profiles=>L("Баланс|Экономия|Стекло","Balanced|Eco|Glass");
    string[] Materials=>L("Оптическое|Матовое|Обсидиан|Гибридное","Optical|Frosted|Obsidian|Hybrid");
    static readonly string[] Names=["Audio","Dock","Drop","Island","Clipboard","Workspace","Monitor","Connect"];
    static readonly string[] Glyphs=["audio","dock","drop","island","file","modules","performance","head"];
    readonly bool[] running=[true,true,false,true,false,false,false,false];
    public bool Small;

    Grid Hub()
    {
        void Go(int page){State=page;Refresh();}
        string[] glyphs=["home","modules","paint","keys","performance","reset","info"];
        var nav=Stack(Row((36,K.Icon("logo",28,K.Accent)),(0,K.Label("GlassKit",20,K.Text,600))),Gap(28));
        for(int i=0;i<7;i++)
        {
            int p=i;
            if(i==2 || i==5)nav.Children.Add(Gap(10));
            nav.Children.Add(K.GlassNavigation(States[4][i],glyphs[i],State==i,()=>Go(p)));
        }
        var side=new Grid();
        side.Children.Add(nav);
        var demo=K.Label(T("Демоданные","Demo data"),12,K.Secondary);
        demo.VerticalAlignment=VerticalAlignment.Bottom;
        side.Children.Add(demo);
        var main=Stack(Row((0,K.Label(States[4][State],23,K.Text,600)),(-1,K.Button(T("Оформление","Appearance"),()=>Go(2),"Ghost",32,
            Row((24,K.Icon("paint",16,K.Secondary)),(-1,K.Label(Materials[(int)Finish]+"  ·  "+Profiles[(int)Profile],13,K.Secondary)))))),
            Gap(20));
        int[] memory=[56,62,28,44,32,0,0,0];
        var active=Enumerable.Range(0,8).Where(i=>running[i]).ToArray();
        int sum=active.Sum(i=>memory[i]);
        var unit=T(" МБ"," MB");
        var details=L("Микшер приложений|Панель быстрого запуска|Временная полка файлов|Музыка и события|История буфера обмена|Расположение окон|Системные ресурсы|Подключённые устройства",
            "Application mixer|Quick launcher|Temporary file shelf|Media and events|Clipboard history|Window layouts|System resources|Connected devices");
        var statuses=L("Работает|Работает|Установлен|Обновление|Отключён|Ошибка|Не установлен|Не установлен",
            "Running|Running|Installed|Update|Disabled|Error|Not installed|Not installed");
        var colors=new[]{K.Accent,K.Success,K.Secondary,K.Warning,K.Info,K.Error};
        if(State is 0 or 4)
        {
            var meter=new Grid {Height=6};
            foreach(var i in active)
            {
                meter.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(memory[i],GridUnitType.Star)});
                var fill=new Border{CornerRadius=new CornerRadius(3),Margin=new Thickness(0,0,3,0),Background=colors[i],ToolTip=K.Tip("Glass "+Names[i])};
                Grid.SetColumn(fill,meter.Children.Count);meter.Children.Add(fill);
            }
            var value=K.Label(sum+unit,22,K.Text,600);
            var stat=K.Label(T($"Активно {active.Length} из 6",$"{active.Length} of 6 active"),16,K.Text,600);
            var summary=K.GlassCard(Stack(Row((0,Stack(stat,Gap(4),K.Label(T("Установленные модули","Installed modules"),12,K.Secondary))),
                (-1,Stack(value,K.Label(T("Память","Memory"),12,K.Secondary)))),Gap(14),meter),16);
            main.Children.Add(Stack(summary,Gap(20),Row((0,K.Label(T("Сейчас работают","Running now"),15,K.Text,600)),
                (-1,K.Button(T("Все модули","All modules"),()=>Go(1),"Ghost",28)))));
        }
        if(State is 0 or 1 or 4)
        {
            foreach(var i in State==1 ? Enumerable.Range(0,8) : active)
            {
                var title=Stack(K.Label("Glass "+Names[i],15,K.Text,600),K.Label(details[i],12,K.Secondary));
                title.VerticalAlignment=VerticalAlignment.Center;
                var state=K.Label(i==0 && !running[i] || i==1 && !running[i] ? T("Отключён","Disabled"):
                    running[i] && i!=3?statuses[0]:statuses[i],13,i==5?K.Error:i==3?K.Warning:K.Secondary);
                var toggle=K.GlassToggle(Names[i],running[i],v=>{running[i]=v;state.Text=v?statuses[0]:T("Отключён","Disabled");});
                toggle.IsEnabled=i<5;
                var settings=K.GlassIconButton("settings",T("Оформление","Appearance"),()=>Go(2));
                var icon=K.Icon(Glyphs[i],23,State==1?K.Text:colors[i]);
                var row=State==1?Row((42,icon),(0,title),(116,state),(50,toggle),(32,settings)):
                    Row((42,icon),(0,title),(88,K.Label(memory[i]+unit,14,K.Text,500)),(80,K.Label(T("0,1% ЦП","0.1% CPU"),12,K.Secondary)),(32,settings));
                row.Height=State==1?52:58;
                main.Children.Add(row);
            }
            if(State==0)main.Children.Add(Stack(Gap(18),K.Button(T("Обновления","Updates"),()=>Go(5),"Secondary",40,
                Row((30,K.Icon("reset",17,K.Accent)),(-1,K.Label(T("Доступно обновление Glass Island","Glass Island update available"),13))))));
            if(State==4)main.Children.Add(Stack(Gap(16),K.Label(T("Графический процессор  ·  Нет данных","GPU  ·  Unavailable"),13,K.Secondary)));
        }
        if(State==2)main.Children.Add(AppearancePanel());
        if(State==3)main.Children.Add(K.Label("Glass Audio          Ctrl + Alt + A"));
        if(State==5)main.Children.Add(K.GlassNotification(T("Glass Island   ·   Доступна новая версия","Glass Island   ·   New version available")));
        if(State==6)main.Children.Add(K.Label(T("GlassKit    /    Галерея    /    GLASS_02.1","GlassKit    /    Gallery    /    GLASS_02.1")));
        side.MinHeight=460;
        var divider=new Border {Width=1,Background=K.Edge};
        return K.GlassSurface(Row((184,side),(36,divider),(0,main)),Small?800:864,26,24);
    }

    FrameworkElement AppearancePanel()
    {
        FrameworkElement Choose(string name,string[] values,int index,Action<int> change) =>
            Stack(K.Label(name,12,K.Secondary),Gap(4),K.GlassDropdown(values,index,i=>{change(i);Refresh();},null,34),Gap(12));
        var controls = Stack(Choose(T("Тема","Theme"),Themes,(int)Theme,v=>Theme=(Theme)v),
            Choose(T("Акцент","Accent"),["GlassKit","Windows",T("Свой цвет","Custom")],(int)Accent,v=>Accent=(AccentMode)v),
            Choose(T("Материал","Material"),Materials,(int)Finish,v=>Finish=(Material)v),
            Choose(T("Профиль","Profile"),Profiles,(int)Profile,v=>Profile=(Effects)v),
            K.Label(T("Прозрачность","Transparency"),12,K.Secondary));
        var slider = K.Slider(T("Прозрачность","Transparency"),Opacity,v=>Opacity=(int)v);
        slider.PreviewMouseLeftButtonUp += (_,_) => slider.Dispatcher.BeginInvoke(Refresh);
        slider.KeyUp += (_,_) => Refresh();
        slider.PreviewMouseWheel += (_,_) => slider.Dispatcher.BeginInvoke(Refresh);
        controls.Children.Add(slider);
        controls.Children.Add(Row((0,K.Label(T("Анимации","Motion"),13)),(48,K.GlassToggle(T("Анимации","Motion"),Animate,v=>{Animate=v;Refresh();}))));
        var preview = new Grid { Height=Small ? 294 : 340, ClipToBounds=true };
        var outer = K.Backdrop;
        Wallpaper.Install(preview,K,Wall);
        preview.Children.Add(Fit(Audio(true)));
        K.Backdrop=outer;
        preview.SizeChanged += (_,_)=>preview.Clip=new RectangleGeometry(new Rect(preview.RenderSize),16,16);
        return Row((Small ? 172 : 224,controls),(20,Gap(0)),(0,Stack(K.Label(T("Предпросмотр","Preview"),13,K.Secondary),Gap(8),preview)));
    }

    Grid Components()
    {
        var row = Row((96,K.Button(T("Принять","Primary"),null,"Primary")),(8,Gap(0)),(108,K.Button(T("Отмена","Secondary"))),(8,Gap(0)),
            (80,K.Button(T("Назад","Ghost"),null,"Ghost")),(8,Gap(0)),(84,K.Button(T("Удалить","Danger"),null,"Danger")),(44,K.GlassIconButton("settings",T("Настройки","Settings"))));
        var anchor = K.Button(T("Окно","Popup"));
        var popup = K.GlassPopup(anchor,K.Button(T("Закрыть","Close")));
        ((Button)((Border)popup.Child).Child).Click += (_,_)=>popup.IsOpen=false;
        anchor.Click += (_,_)=>popup.IsOpen=true;
        var menu = K.Button(T("Меню","Menu"));
        menu.Click += (_,_)=>K.GlassContextMenu(menu,L("Открыть|Закрепить|Скрыть","Open|Pin|Hide"),1,_=>{},180).IsOpen=true;
        var controls = Stack(row,Gap(16),Row((0,K.GlassDropdown(Materials,(int)Finish,i=>{Finish=(Material)i;Refresh();},"paint")),
            (16,Gap(0)),(100,anchor),(12,Gap(0)),(100,menu),(52,K.GlassToggle(T("Выбор","Select"),State==1))),
            Gap(12),K.Slider(T("Уровень","Level"),State==1 ? 85 : 45,_=>{}),Gap(12),K.GlassNavigation(T("Обзор","Overview"),"home",State==1,()=>{State=1;Refresh();}),
            Gap(16),K.GlassNotification(State==3 ? T("Ошибка подключения","Connection failed") : T("Устройство подключено","Device connected"),State==3));
        controls.IsEnabled = State!=2;
        return K.GlassSurface(Stack(K.Label(T("Компоненты","Components"),18,K.Text,600),Gap(20),controls),492,22,20);
    }
}
