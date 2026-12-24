namespace GlassKit.Hub;

sealed partial class Hub
{
    FrameworkElement ClipboardPage(){
        var status=T("",13,kit.Secondary);
        var open=kit.Button("Открыть Glass Clipboard",()=>{
            if(!ClipboardLink.Show()){status.Text="Не найден модуль Glass Clipboard. Откройте Hub из полного распакованного комплекта.";status.TextWrapping=TextWrapping.Wrap;}
        },"Primary",40);
        return Stack(Row((48,Mark("Clipboard",36)),(0,T("Локальная история буфера",20,null,620))),Gap(7),
            T("Поиск по тексту, закрепление и просмотр выбранной записи.",14,kit.Secondary),Gap(18),
            Box(Stack(T("История выключена при первом запуске",16,null,600),Gap(6),
                T("Открытие окна само по себе не читает буфер. Включение, пауза и исключения находятся внутри Glass Clipboard.",13,kit.Secondary)),15),
            Gap(14),open,Gap(5),status);
    }
}
