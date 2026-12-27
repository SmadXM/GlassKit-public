using System.Windows.Automation;
namespace GlassKit.Hub;

// The face reflects the Dock's last confirmed reply. Choosing the other mode
// issues a request; it never repaints the selected state ahead of the reply.
internal static class ShellModeSelector
{
    internal const string Capability=ModuleControl.ShellModeCapability;
    internal static bool Supports(Reply? reply)=>reply?.Parameters?.Contains(Capability)==true;
    internal const string LegacyHelp="Текущий режим показан для справки. Для безопасного переключения обновите Glass Dock вместе с Hub.";
    internal const string WindowsHelp="Пуск и поиск внизу. Повторный клик по активному одиночному окну сворачивает его.";
    internal const string MacHelp="Меню и статусы сверху, приложения в Dock. Клик переводит фокус; выбор окон доступен через карточку или контекстное меню.";
    internal static (string Text,bool Warning) Presentation(Reply? reply){
        if(reply?.Link?.Bar is not {} bar||reply.ShellMode is not {} state||state.RequestedMac!=bar.MacMode)
            return("Dock не подтвердил фактический режим; галочка показывает выбранный режим.",true);
        return state.Mode switch{
            ShellPresentation.Mac when state.RequestedMac=>("Фактический режим: macOS.",false),
            ShellPresentation.Windows when !state.RequestedMac=>("Фактический режим: Windows.",false),
            ShellPresentation.WindowsFallback when state.RequestedMac=>("Выбран macOS, но верхняя панель недоступна. Временно действует Windows; Dock повторит попытку автоматически.",true),
            ShellPresentation.FullscreenSuppressed=>("Панели временно скрыты в полноэкранном режиме. Выбранный режим сохранён.",false),
            _=>("Фактический режим не подтверждён.",true)
        };
    }
    internal static Grid Choices(Kit kit,bool confirmed,Action<bool> select){
        var grid=new Grid();
        AutomationProperties.SetName(grid,"Режим оболочки");
        foreach(bool mac in new[]{false,true}){
            bool current=mac==confirmed;string label=mac?"macOS":"Windows";string help=mac?MacHelp:WindowsHelp;
            var button=kit.Button((current?"✓  ":"")+label,()=>{if(!current)select(mac);},current?"Primary":"Secondary");
            AutomationProperties.SetName(button,label);AutomationProperties.SetItemStatus(button,current?"Выбран":"Не выбран");
            AutomationProperties.SetHelpText(button,help);button.ToolTip=kit.Tip(help);
            grid.ColumnDefinitions.Add(new ColumnDefinition());Grid.SetColumn(button,mac?1:0);
            button.Margin=mac?new(4,0,0,0):new(0,0,4,0);grid.Children.Add(button);
        }
        return grid;
    }
    // Read a fresh baseline rather than replaying the view's snapshot. New peers
    // also verify TargetPid before dispatch; old v1 peers ignore the extra field.
    internal static async Task<Reply> Change(int expectedPid,bool mac,Func<string,LinkOptions?,LinkOptions?,Task<Reply>> ask){
        var status=await ask("status",null,null);
        if(expectedPid<=0||status.Pid!=expectedPid||status.Link?.Bar is not {} before)
            throw new IOException("Этот экземпляр Dock больше не доступен. Настройки не изменены.");
        if(!Supports(status))throw new IOException(LegacyHelp);
        if(before.MacMode==mac)return status;
        var target=before with{MacMode=mac};
        var reply=await ask("taskbar",status.Link with{Bar=target},status.Link);
        if(reply.Pid!=expectedPid||reply.Link?.Bar is not {} actual||!SettingsTransaction.Confirmed(actual,before,target))
            throw new IOException("Dock не подтвердил переключение режима. Будет показано его текущее состояние.");
        return reply;
    }
}
