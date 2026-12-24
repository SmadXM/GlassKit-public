namespace GlassKit.Hub;

sealed partial class Hub
{
    FrameworkElement NotificationsPage(){
        var o=NotificationOptions.Load();
        void Save(NotificationOptions value){
            try{value.Save();RenderPage();}
            catch(Exception){MessageBox.Show(this,"Не удалось сохранить параметры уведомлений.");}
        }
        var settings=Stack(Toggle("Индикатор новых уведомлений в Dock",o.Indicator,v=>Save(o with{Indicator=v})),
            Gap(10),Toggle("Показывать календарь",o.Calendar,v=>Save(o with{Calendar=v})));
        if(o.Calendar)settings.Children.Add(Toggle("Календарь над уведомлениями",o.CalendarFirst,v=>Save(o with{CalendarFirst=v})));
        settings.Children.Add(Stack(Gap(10),Toggle("Группировать по приложениям",o.Group,v=>Save(o with{Group=v})),
            Gap(10),Toggle("Сначала новые",o.Newest,v=>Save(o with{Newest=v}))));
        return Stack(T("Glass Notifications",16),Gap(10),Box(settings,16),Gap(16),
            T("Изменения применятся при открытии панели. Баннеры показывает Windows.",13,kit.Secondary),
            Gap(14),Row((0,kit.Button("Открыть панель",()=>CenterLink.OpenNotices(),"Primary")),(8,Gap(1)),
            (0,kit.Button("Тема и анимации",()=>Navigate(2))),(8,Gap(1)),(0,kit.Button("Сбросить",()=>Save(new())))));
    }
}
