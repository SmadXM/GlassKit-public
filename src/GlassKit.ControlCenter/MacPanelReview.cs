using System.Windows.Automation;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // These are synthetic data only: no user notification access, network or audio changes.
    void ReviewMacPanels(string directory){
        static void Require(bool good,string name){if(!good)throw new InvalidOperationException(name);}
        reviewMacMode=true;
        inWidgets=inNotifications=false;page="";Width=410;frame.Child=viewport;
        options=new CenterOptions();
        var normal=HomeBody(SampleBlock);Fit(normal,false);UpdateLayout();
        var pair=Children<Grid>(normal).SingleOrDefault(g=>AutomationProperties.GetName(g)=="Связь и быстрые действия");
        Require(pair!=null&&pair.ColumnDefinitions.Count==3,"Mac compact two-column layout missing");
        Require(Height<=500,$"Mac compact control panel must fit 500 DIP, actual {Height:F0} DIP");
        var macSliders=Children<GlassSlider>(normal).Where(s=>AutomationProperties.GetName(s) is "Яркость" or "Громкость").ToArray();
        Require(macSliders.Length==2&&macSliders.All(s=>s.Capsule&&s.OpticalCapsule),"Mac panel must use the optical rounded rail, not the Windows thin rail");
        Record("MacControlCenter",directory,"Пункт управления","Wi-Fi","Bluetooth","Не беспокоить","Ночной свет","Звук","Дисплей","Northern Lights");
        Fit(HomeBody(k=>k=="quiet"?FocusTile():SampleBlock(k)),false);
        Record("MacControlCenterFocus",directory,"Пункт управления","Фокус","Ночной свет","Northern Lights");
        Width=320;options=new CenterOptions{Order=["volume","quiet","media","bluetooth","night","network","brightness"],Hidden=["bluetooth","media"]};
        var small=HomeBody(SampleBlock);Fit(small,false);UpdateLayout();
        var allLabels=Children<TextBlock>(small).Select(t=>t.Text).ToArray();
        Require(!Children<Grid>(small).Any(g=>AutomationProperties.GetName(g)=="Связь и быстрые действия")&&Array.IndexOf(allLabels,"Звук")<Array.IndexOf(allLabels,"Не беспокоить")&&!allLabels.Contains("Bluetooth")&&!allLabels.Contains("Northern Lights"),"Mac narrow layout must preserve order and hidden controls");
        Width=426;inNotifications=true;prefs=new();PrepareWidgetReview();
        macShelfSession=true;
        var stamp=DateTimeOffset.Now;
        selected=DateTime.Today;month=selected.AddDays(1-System.Globalization.CultureInfo.CurrentCulture.Calendar.GetDayOfMonth(selected));collapsed=true;
        folded.Clear();seenGroups.Clear();reviewNotices=[new(7,stamp,"fixture","GlassKit","Проверка полки","Тестовое уведомление",null)];
        DrawInbox();UpdateLayout();
        Record("MacNotificationShelf",directory,"Уведомления","Проверка полки","Виджеты","Новосибирск");
        Require(Height<=850,$"Mac compact notification shelf must fit 850 DIP, actual {Height:F0} DIP");
        // Each repeated action name is tied to the exact notification identity.
        var firstOpen=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Раскрыть текст");
        Require(AutomationProperties.GetAutomationId(firstOpen)=="notice:7:expand","Mac shelf focus identity missing on notification action");
        var focus=GetMacFocus(firstOpen,Children<Control>(frame));
        Require(focus!=null,"Mac focus key not captured");
        var original=reviewNotices!;
        reviewNotices=[new(8,stamp.AddSeconds(5),"fixture-other","GlassKit Demo","Новое сообщение","Тест",null),..original];
        DrawInbox();UpdateLayout();
        var restored=FindMacFocus(Children<Control>(frame),focus!);
        Require(restored!=null&&!ReferenceEquals(restored,firstOpen)&&AutomationProperties.GetAutomationId(restored)=="notice:7:expand","Mac focus should follow exact old notification across refresh, not its reused label");
        reviewNotices=[reviewNotices[0]];DrawInbox();UpdateLayout();
        Require(FindMacFocus(Children<Control>(frame),focus!)==null,"Mac focus must not target a different notification after deletion");
        var duplicateA=kit.Button("Повтор");var duplicateB=kit.Button("Повтор");
        Require(GetMacFocus(duplicateA,[duplicateA,duplicateB])==null,"Duplicate labels must not form a focus key");
        reviewNotices=original;DrawInbox();UpdateLayout();
        Height=460;UpdateLayout();var shelf=macShelfScroll!;
        Require(shelf.ScrollableHeight>0,"Mac shelf scroll must expose additional widgets in a short window");
        shelf.ScrollToEnd();UpdateLayout();Require(shelf.VerticalOffset>0,"Mac shelf cannot scroll to widgets");
        shelf.ScrollToTop();UpdateLayout();
        var weatherButton=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Прогноз погоды");
        weatherButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(detail=="weather"&&Children<TextBlock>(frame).Any(t=>t.Text=="Прогноз"),"Mac shelf detail did not open");
        Back();UpdateLayout();
        Require(detail==""&&Children<TextBlock>(frame).Any(t=>t.Text=="Уведомления"),"Mac shelf detail Escape did not return to notifications");
        var edit=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Настроить виджеты");
        var oldOrder=layout.Order.ToArray();
        edit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(editing&&Children<TextBlock>(frame).Any(t=>t.Text=="Настройка виджетов"),"Mac shelf widget editor did not open");
        var editorEntry=MacEditorEntry(Children<Control>(frame));
        Require(editorEntry!=null&&AutomationProperties.GetName(editorEntry)=="Готово","Mac editor must have a stable first focusable action");
        Back();UpdateLayout();Require(!editing&&layout.Order.SequenceEqual(oldOrder),"Mac shelf editor Escape did not restore existing widget order");
        var calendar=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Развернуть календарь");
        calendar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(!collapsed,"Mac shelf month calendar is not expandable");
        var closeCalendar=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Свернуть календарь");
        closeCalendar.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(collapsed,"Mac shelf calendar did not collapse");
        Width=320;DrawInbox();UpdateLayout();
        Require(Children<TextBlock>(frame).Any(t=>t.Text=="Видеокарта"),"Mac narrow shelf lost a widget");
        macShelfSession=false;reviewMacMode=false;
        inNotifications=false;reviewNotices=null;frame.Child=viewport;
    }
}
