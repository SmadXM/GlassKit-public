using System.Globalization;
using System.Windows.Automation;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Appointments;
using Windows.System;

namespace GlassKit.ControlCenter;

// The OS identity and local day are the entire boundary: no notification text, URI, document,
// toast arguments, event store, product search, or guessed executable enters this interface.
internal interface ICenterShellActions
{
    Task<bool> OpenExact(string aumid,Func<bool> current);
    Task<bool> Calendar(DateTimeOffset from,TimeSpan span);
    Task<bool> NotificationSettings();
}
internal sealed class WindowsCenterActions : ICenterShellActions
{
    public async Task<bool> OpenExact(string aumid,Func<bool> current){
        if(!Center.PackagedSource(aumid)||!current())return false;
        var app=AppInfo.GetFromAppUserModelId(aumid);
        if(app==null||!StringComparer.Ordinal.Equals(app.AppUserModelId,aumid)||app.Package==null)return false;
        // Only the source package; do not inventory installed apps. Many desktop toast sources
        // have no launchable packaged AppListEntry. Missing/ambiguous means no activation.
        var entries=await app.Package.GetAppListEntriesAsync();
        var exact=entries.Where(x=>StringComparer.Ordinal.Equals(x.AppUserModelId,aumid)).Take(2).ToArray();
        return exact.Length==1&&current()&&await exact[0].LaunchAsync();
    }
    public async Task<bool> Calendar(DateTimeOffset from,TimeSpan span){
        await AppointmentManager.ShowTimeFrameAsync(from,span);return true; // provider decides the actual view
    }
    public async Task<bool> NotificationSettings()=>await Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
}
sealed partial class Center
{
    static readonly ICenterShellActions nativeShell=new WindowsCenterActions();
    ICenterShellActions? fixtureShell;
    int shellBusyEpoch=-1,shellNoteEpoch=-1;
    string shellNoteKey="",shellNote="";
    const string CalendarCommand="Открыть системный календарь",SourceCommand="Открыть приложение",SettingsCommand="Параметры уведомлений";
    const string OriginalHint="Исходное уведомление: Win + N.";
    const string CalendarUnavailable="Не удалось открыть приложение календаря. Для системного календаря нажмите Win + N.";
    internal static bool PackagedSource(string? id){
        if(id is not {Length:>3 and <=128})return false;
        int split=id.IndexOf('!');if(split<2||split!=id.LastIndexOf('!')||split==id.Length-1||!id[..split].Contains('_'))return false;
        return char.IsAsciiLetterOrDigit(id[0])&&char.IsAsciiLetterOrDigit(id[split+1])&&
            id.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '_' or '-' or '!');
    }
    static string SourceKey(Notice n)=>"source:"+n.Id+":"+n.Time.UtcTicks;
    static string DayKey(DateTime day)=>"day:"+day.Date.Ticks;
    string ShellNote(string key,string defaultText)=>shellNoteEpoch==epoch&&shellNoteKey==key?shellNote:defaultText;
    TextBlock ShellLabel(string value){
        var t=kit.Label(value,12,kit.Secondary);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;
        t.Margin=new(0,3,0,2);return t;
    }
    async void ShellClick(string key,Func<ICenterShellActions,Func<bool>,Task<bool>> action,string success,string missing)
    {
        if(!opened||!inNotifications||shellBusyEpoch==epoch)return;
        // Review windows must never reach actual Windows providers, even if a fixture forgot its fake.
        var port=reviewMode?fixtureShell:nativeShell;if(port==null)return;
        int currentEpoch=epoch;bool Current()=>opened&&inNotifications&&epoch==currentEpoch;
        shellBusyEpoch=currentEpoch;string note;
        try{note=await action(port,Current)?success:missing;}
        catch(OperationCanceledException){note="Действие отменено.";}
        catch(Exception e) when(e is not OutOfMemoryException){note=missing;}
        finally{if(shellBusyEpoch==currentEpoch)shellBusyEpoch=-1;}
        if(!Current())return;
        shellNoteEpoch=currentEpoch;shellNoteKey=key;shellNote=note;DrawInbox();
    }
    FrameworkElement SourceActions(Notice n){
        string key=SourceKey(n);var panel=Stack();var actions=new WrapPanel();
        if(PackagedSource(n.WindowsAppId)){
            string id=n.WindowsAppId!;
            var launch=kit.Button(SourceCommand,()=>ShellClick(key,(port,active)=>port.OpenExact(id,active),
                "Запрошено открытие приложения. "+OriginalHint,"Приложение недоступно. "+OriginalHint),"Ghost",30);
            launch.ToolTip=kit.Tip("Открыть приложение-источник, а не само уведомление.");actions.Children.Add(launch);
        }
        var settings=kit.Button(SettingsCommand,()=>ShellClick(key,(port,_)=>port.NotificationSettings(),
            "Запрошены параметры Windows.","Не удалось открыть параметры Windows."),"Ghost",30);
        settings.ToolTip=kit.Tip("Открыть настройки уведомлений Windows.");actions.Children.Add(settings);
        panel.Children.Add(actions);
        panel.Children.Add(ShellLabel(ShellNote(key,PackagedSource(n.WindowsAppId)?OriginalHint:"Нет доступной ссылки на приложение. "+OriginalHint)));
        return panel;
    }
    static (DateTimeOffset From,TimeSpan Span) DayRange(DateTime day,TimeZoneInfo zone){
        DateTime local=DateTime.SpecifyKind(day.Date,DateTimeKind.Unspecified);
        DateTimeOffset Boundary(DateTime value){
            var original=value.Date;
            while(zone.IsInvalidTime(value)&&value.Date==original)value=value.AddMinutes(1);
            if(value.Date!=original)throw new ArgumentException("Local calendar day unavailable.");
            return new(value,zone.IsAmbiguousTime(value)?zone.GetAmbiguousTimeOffsets(value).Max():zone.GetUtcOffset(value));
        }
        var start=Boundary(local);var end=Boundary(local.AddDays(1));return(start,end-start);
    }
    void OpenSystemCalendar(){
        var day=selected.Date;
        ShellClick(DayKey(day),(port,_)=>{var range=DayRange(day,TimeZoneInfo.Local);return port.Calendar(range.From,range.Span);},
            "Запрос на "+day.ToString("d",CultureInfo.CurrentCulture)+" передан календарю Windows.",CalendarUnavailable);
    }
    FrameworkElement CalendarAction(){
        var b=kit.Button(CalendarCommand,OpenSystemCalendar,"Ghost",MacMode?26:30,kit.Label(CalendarCommand,MacMode?12:13,PanelTextLink,500));
        b.HorizontalContentAlignment=HorizontalAlignment.Left;b.ToolTip=kit.Tip("Показать выбранную дату в приложении календаря");
        var panel=Stack(b);string info=ShellNote(DayKey(selected),"");if(info.Length!=0)panel.Children.Add(ShellLabel(info));return panel;
    }

    sealed class FakeShell : ICenterShellActions
    {
        public readonly List<string> Calls=[];
        public string Available="GlassKit.Fixture_abc123!Main";
        public bool Cancel,CanCalendar=true;
        public DateTimeOffset Day;public TimeSpan Span;
        public Task<bool> OpenExact(string id,Func<bool> active){Calls.Add("app:"+id);return Task.FromResult(active()&&id==Available);}
        public Task<bool> Calendar(DateTimeOffset day,TimeSpan span){Calls.Add("day");Day=day;Span=span;
            return Cancel?Task.FromCanceled<bool>(new CancellationToken(true)):Task.FromResult(CanCalendar);}
        public Task<bool> NotificationSettings(){Calls.Add("settings");return Task.FromResult(true);}
    }
    void ReviewShellActions()
    {
        if(!reviewMode||!inNotifications||!opened)throw new InvalidOperationException("Shell review must be offline.");
        var backup=(selected,month,collapsed,shellBusyEpoch,shellNoteEpoch,shellNoteKey,shellNote);
        var fake=new FakeShell();fixtureShell=fake;
        try{
            static IEnumerable<DependencyObject> Logical(DependencyObject parent){
                yield return parent;
                foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())foreach(var el in Logical(child))yield return el;
            }
            static Button? Find(FrameworkElement el,string name)=>Logical(el).OfType<Button>().SingleOrDefault(b=>AutomationProperties.GetName(b)==name);
            static void Click(FrameworkElement el,string name)=>(Find(el,name)??throw new InvalidOperationException("Missing offline shell button: "+name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            static void Test(bool ok,string name){if(!ok)throw new InvalidOperationException("Shell action: "+name);}
            var n=new Notice(9102,DateTimeOffset.UnixEpoch,"group-only","demo","https://example.invalid","ms-settings:other",null,fake.Available);
            var view=SourceActions(n);Test(fake.Calls.Count==0,"no implicit action");
            Click(view,SourceCommand);Test(fake.Calls.SequenceEqual(["app:"+fake.Available]),"only OS ID, not text or grouping key");
            var gone=n with{WindowsAppId="GlassKit.Gone_abc123!Main"};Click(SourceActions(gone),SourceCommand);
            Test(fake.Calls.Count==2&&shellNote.Contains("недоступно"),"missing registration, no automatic fallback");
            foreach(string? invalid in new string?[]{null,"#5","https://example.invalid","ms-settings:notifications",@"C:\fixture.exe","demo!argument /x"}){
                var missing=SourceActions(n with{WindowsAppId=invalid});Test(Find(missing,SourceCommand)==null,"reject URI/path/synthetic ID");
                Test(Find(missing,SettingsCommand)!=null,"explicit fallback available");
            }
            Click(SourceActions(n with{WindowsAppId=null}),SettingsCommand);
            Test(fake.Calls.SequenceEqual(["app:"+fake.Available,"app:"+gone.WindowsAppId,"settings"]),"explicit settings only");
            selected=new DateTime(2026,6,12);month=selected.AddDays(1-selected.Day);collapsed=false;
            Click(CalendarView(),CalendarCommand);var r=DayRange(selected,TimeZoneInfo.Local);
            Test(fake.Calls.Last()=="day"&&fake.Day==r.From&&fake.Span==r.Span&&fake.Day.Date==selected,"chosen calendar day");
            fake.CanCalendar=false;Click(CalendarView(),CalendarCommand);Test(shellNote==CalendarUnavailable,"provider unavailable");
            fake.Cancel=true;Click(CalendarView(),CalendarCommand);Test(shellNote=="Действие отменено."&&fake.Calls.Count==6,"cancel without fallback launch");
        }finally{fixtureShell=null;(selected,month,collapsed,shellBusyEpoch,shellNoteEpoch,shellNoteKey,shellNote)=backup;DrawInbox();}
    }
}
