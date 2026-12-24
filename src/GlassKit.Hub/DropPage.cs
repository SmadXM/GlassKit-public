namespace GlassKit.Hub;

sealed partial class Hub{
    FrameworkElement DropPage()=>DropPage(DropLink.Show);
    internal FrameworkElement DropPage(Func<bool> open){
        var status=T("",13,kit.Secondary);status.TextWrapping=TextWrapping.Wrap;
        var launch=kit.Button("Открыть Glass Drop",()=>status.Text=open()?"":"Glass Drop не найден. Распакуйте весь комплект, включая папку Drop.","Primary",40);
        return Stack(T("Файловая полка",20,null,625),Gap(6),
            T("Соберите несколько локальных файлов или папок и перетащите их вместе.",14,kit.Secondary),Gap(18),
            Box(Stack(T("Оригиналы остаются на месте",16,null,600),Gap(6),
                T("Полка запоминает пути. Удаление карточки или очистка полки не удаляет файлы.",13,kit.Secondary)),15),
            Gap(12),launch,Gap(4),status,Gap(15),T("В Glass Launcher: «файловая полка» → Enter.",13,kit.Muted));
    }
}
