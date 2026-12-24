namespace GlassKit.Hub;

sealed partial class Hub
{
    FrameworkElement WorkspacePage()=>WorkspacePage(WorkspaceLink.Show);
    internal FrameworkElement WorkspacePage(Func<bool> open){
        var status=T("",13,kit.Secondary);status.TextWrapping=TextWrapping.Wrap;
        var launch=kit.Button("Открыть Glass Workspace",()=>{
            status.Text=open()?"":"Не удалось открыть Glass Workspace. Распакуйте весь комплект, включая папку Workspace.";
        },"Primary",40);
        return Stack(T("Раскладки окон",20,null,625),Gap(6),
            T("Верните окна рабочей задачи на привычные места.",14,kit.Secondary),Gap(18),
            Box(Stack(T("Только выбранные окна",16,null,600),Gap(6),
                T("Сохраните группу, затем примените её, когда нужные программы уже открыты.",13,kit.Secondary)),15),
            Gap(12),launch,Gap(4),status,Gap(15),
            T("Из Glass Launcher: наберите «раскладки окон» и нажмите Enter.",13,kit.Muted));
    }
}
