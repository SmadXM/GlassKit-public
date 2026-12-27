using System.Windows.Automation;
using System.Windows.Threading;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    FocusOptions focusOptions=FocusOptions.Off;
    readonly DispatcherTimer focusUiExpiry=new();
    static string FocusDurationName(FocusMode mode)=>mode switch{
        FocusMode.Minutes15=>"На 15 минут",FocusMode.Hour1=>"На 1 час",
        FocusMode.UntilOff=>"До отключения вручную",_=>"Выключить"};
    string FocusHint(DateTimeOffset now)=>!focusOptions.IsActive(now)?"Выкл.":
        focusOptions.ExpiresUtc is {} end?$"До {end.ToLocalTime():t}":"До отключения";
    Button FocusTile(){
        var now=DateTimeOffset.UtcNow;
        var tile=Tile("\uE708","Фокус",FocusHint(now),()=>Go("focus"),focusOptions.IsActive(now));
        const string scope="Приостанавливает только индикатор GlassKit. Не прерывает уведомления Windows.";
        tile.ToolTip=kit.Tip(scope);
        AutomationProperties.SetName(tile,"Фокус GlassKit");
        AutomationProperties.SetHelpText(tile,FocusHint(now)+". "+scope);
        return tile;
    }
    void FocusBody(StackPanel body){
        var now=DateTimeOffset.UtcNow;
        var status=kit.Label(focusOptions.IsActive(now)?"Активен · "+FocusHint(now):"Режим выключен",15,focusOptions.IsActive(now)?kit.Accent:kit.Secondary,600);
        body.Children.Add(status);body.Children.Add(Gap(6));
        var explanation=kit.Label("Фокус скрывает только значок новых уведомлений GlassKit. Входящие и звуки Windows сохраняются; полку по-прежнему можно открыть.",13,kit.Secondary);
        explanation.TextWrapping=TextWrapping.Wrap;body.Children.Add(explanation);body.Children.Add(Gap(8));
        var choices=Stack();
        foreach(var mode in Enum.GetValues<FocusMode>()){
            bool selected=focusOptions.IsActive(now)?focusOptions.Mode==mode:mode==FocusMode.Off;
            choices.Children.Add(Entry(mode==FocusMode.Off?"\uE711":"\uE708",FocusDurationName(mode),()=>SetFocus(mode),null,selected));
        }
        body.Children.Add(kit.GlassCard(choices,4));body.Children.Add(Gap(10));
        body.Children.Add(Quick("Не беспокоить Windows","\uE708","notifications"));
        var os=kit.Label("Настройки системного режима открываются отдельно.",12,kit.Secondary);
        os.TextWrapping=TextWrapping.Wrap;body.Children.Add(os);
    }
    void SetFocus(FocusMode mode){
        var next=FocusOptions.Create(mode,DateTimeOffset.UtcNow);
        // Review fixtures exercise the real UI callback, but never write user
        // settings or signal the installed Dock.
        if(!reviewMode)try{next.Save(SharedLook.Root);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException){
            focusOptions=FocusOptions.Load(SharedLook.Root,DateTimeOffset.UtcNow);
            CenterLink.Signal(CenterLink.Badge);ArmFocusUi();
            Error("Профиль Фокус не изменён. Проверьте доступ к настройкам или версию GlassKit.");FocusControl(FocusDurationName(mode));return;
        }
        focusOptions=next;warning="";
        if(!reviewMode){CenterLink.Signal(CenterLink.Badge);ArmFocusUi();}
        Render();FocusControl(FocusDurationName(mode));
    }
    void BeginFocusUi(){
        focusOptions=FocusOptions.Load(SharedLook.Root,DateTimeOffset.UtcNow);
        focusUiExpiry.Tick-=FocusUiExpired;focusUiExpiry.Tick+=FocusUiExpired;ArmFocusUi();
    }
    void EndFocusUi(){focusUiExpiry.Stop();focusUiExpiry.Tick-=FocusUiExpired;}
    void ArmFocusUi(){
        focusUiExpiry.Stop();
        if(focusOptions.ExpiryDelay(DateTimeOffset.UtcNow) is TimeSpan delay){focusUiExpiry.Interval=delay;focusUiExpiry.Start();}
    }
    void FocusUiExpired(object? sender,EventArgs args){
        focusUiExpiry.Stop();
        if(!opened||inWidgets||inNotifications)return;
        var next=FocusOptions.Load(SharedLook.Root,DateTimeOffset.UtcNow);
        bool changed=next!=focusOptions;focusOptions=next;ArmFocusUi();
        if(!changed)return;
        if(page=="")Refresh("quiet");
        else if(page=="focus"){
            string? name=frame.IsKeyboardFocusWithin&&Keyboard.FocusedElement is DependencyObject old?
                AutomationProperties.GetName(old):null;
            Refresh();FocusControl(name);
        }
    }
}
