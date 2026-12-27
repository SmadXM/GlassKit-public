namespace GlassKit.Hub;

sealed partial class Hub
{
    FrameworkElement WorkspacePage()=>WorkspacePage(WorkspaceLink.Show,OverviewLink.Available,OverviewLink.Show);
    internal FrameworkElement WorkspacePage(Func<bool> open,Func<bool>? overviewAvailable=null,Func<bool>? overviewOpen=null){
        var status=T("",13,kit.Secondary);status.TextWrapping=TextWrapping.Wrap;
        var launch=kit.Button("Открыть Glass Workspace",()=>{
            status.Text=open()?"":"Не удалось открыть Glass Workspace. Распакуйте весь комплект, включая папку Workspace.";
        },"Primary",40);
        var body=Stack(T("Раскладки окон",20,null,625),Gap(6),
            T("Верните окна рабочей задачи на привычные места.",14,kit.Secondary),Gap(18),
            Box(Stack(T("Только выбранные окна",16,null,600),Gap(6),
                T("Сохраните группу, затем примените её, когда нужные программы уже открыты.",13,kit.Secondary)),15),
            Gap(12),launch,Gap(4),status,Gap(15),
            T("Из Glass Launcher: наберите «раскладки окон» и нажмите Enter.",13,kit.Muted));
        if(overviewAvailable==null||overviewOpen==null)return body;
        bool ready=overviewAvailable();
        var overviewStatus=T(ready?"":"Нужен комплект GlassKit с поддержкой Overview.",13,kit.Secondary);
        overviewStatus.TextWrapping=TextWrapping.Wrap;
        Button? overviewButton=null;long lastStart=0;
        overviewButton=kit.Button("Открыть Glass Overview",()=>{
            if(!overviewAvailable()){
                overviewStatus.Text="Нужен комплект GlassKit с поддержкой Overview.";
                if(overviewButton!=null)overviewButton.IsEnabled=false;
                return;
            }
            // Avoid launching a second transient process from a double click. Overview also owns its separate single instance.
            if(lastStart!=0&&Stopwatch.GetElapsedTime(lastStart).TotalMilliseconds<400)return;
            if(overviewOpen()){
                lastStart=Stopwatch.GetTimestamp();overviewStatus.Text="Запуск обзора запрошен.";
            }else overviewStatus.Text="Не удалось запустить Glass Overview. Проверьте полный комплект приложения.";
        },"Secondary",40);
        overviewButton.IsEnabled=ready;
        body.Children.Add(Gap(18));
        body.Children.Add(Box(Stack(T("Обзор открытых окон",16,null,600),Gap(6),
            T("Выберите одно из окон текущего рабочего стола. Обзор не перемещает окна и не сохраняет раскладку.",13,kit.Secondary),
            Gap(12),overviewButton,Gap(4),overviewStatus),15));
        return body;
    }
}
