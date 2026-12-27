using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // This review uses only the existing synthetic notification feed. Month and
    // date changes must never need to rebuild the whole inbox or call Windows.
    void ReviewCalendarWheel(string directory){
        static void Require(bool good,string message){if(!good)throw new InvalidOperationException(message);}
        var oldCulture=CultureInfo.CurrentCulture;
        try{
            CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("ru-RU");
            reviewMacMode=false;macShelfSession=false;inWidgets=false;inNotifications=true;
            Width=426;prefs=new();selected=new DateTime(2026,1,15);month=new DateTime(2026,1,1);collapsed=false;
            reviewNotices=[new(17,DateTimeOffset.UnixEpoch,"calendar-fixture","GlassKit","Календарь","Тест",null)];
            DrawInbox(true);UpdateLayout();
            Button Find(string name)=>Children<Button>(frame).First(b=>AutomationProperties.GetName(b)==name);
            var priorFrame=frame.Child;var next=Find("Следующий месяц");
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(month==new DateTime(2026,2,1),"Next calendar month");
            Require(ReferenceEquals(priorFrame,frame.Child)&&ReferenceEquals(next,Find("Следующий месяц")),"Calendar month button must update only its existing subtree");
            var ui=calendarUi!;var grid=ui.Days!;double height=grid.ActualHeight;double windowHeight=Height;
            Require(grid.Rows==6&&grid.Children.Count==42&&height==174,"Six stable calendar rows");
            bool Wheel(UIElement target,int delta){
                var ev=new MouseWheelEventArgs(Mouse.PrimaryDevice,0,delta){RoutedEvent=UIElement.PreviewMouseWheelEvent};
                target.RaiseEvent(ev);UpdateLayout();return ev.Handled;
            }
            Require(Wheel(ui.Panel,30)&&Wheel(ui.Panel,30)&&Wheel(ui.Panel,30)&&month==new DateTime(2026,2,1),"Partial wheel deltas do not step prematurely");
            Require(Wheel(ui.Panel,30)&&month==new DateTime(2026,1,1),"Positive wheel moves to previous month");
            Require(Wheel(ui.Panel,-240)&&month==new DateTime(2026,3,1),"Negative wheel moves forward two months");
            Require(ReferenceEquals(priorFrame,frame.Child)&&ReferenceEquals(grid,calendarUi!.Days)&&grid.ActualHeight==height&&Height==windowHeight,"Wheel cannot rebuild the inbox or change calendar height");
            bool outside=Wheel((UIElement)priorFrame!,120);
            Require(!outside&&month==new DateTime(2026,3,1),"Wheel outside calendar remains shelf input");
            Find("Предыдущий год").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(month==new DateTime(2025,3,1),"Year navigation remains");
            Find("Следующий год").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(month==new DateTime(2026,3,1),"Year forward navigation remains");
            var day=new DateTime(2026,3,15);
            var dayButton=grid.Children.OfType<Button>().FirstOrDefault(b=>b.Tag is DateTime value&&value==day);
            Require(dayButton!=null&&AutomationProperties.GetName(dayButton)==day.ToString("D",ui.Culture),"Calendar date uses locale and accessible label");
            dayButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(selected==day&&ReferenceEquals(priorFrame,frame.Child)&&!grid.HasAnimatedProperties,"Day selection stays local; reduced motion is static");
            // Refreshing actual synthetic notices reuses the unchanged calendar.
            DrawInbox();UpdateLayout();Require(ReferenceEquals(ui,calendarUi)&&ReferenceEquals(grid,calendarUi!.Days),"Notification refresh must retain the calendar subtree");
            var cal=new GregorianCalendar();int remainder=0;
            Require(CalendarWheelStep(ref remainder,60)==0&&CalendarWheelStep(ref remainder,-60)==0&&remainder==0,"Opposite partial wheel cancels");
            Require(CalendarWheelStep(ref remainder,-90)==0&&CalendarWheelStep(ref remainder,-150)==2&&remainder==0,"High resolution wheel accumulates two detents");
            Require(!TryCalendarShift(cal,DateTime.MinValue,-1,false,out var min)&&min==DateTime.MinValue&&
                !TryCalendarShift(cal,new DateTime(9999,12,1),1,false,out var max)&&max==new DateTime(9999,12,1),"Calendar boundaries are stable");
            Require(TryCalendarShift(cal,new DateTime(2026,1,1),-1,false,out var dec)&&dec==new DateTime(2025,12,1),"Month wheel crosses year boundary");
            Record("CalendarWheel",directory,"Календарь","Уведомления");
            Find("Свернуть календарь").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(collapsed&&!Wheel(calendarUi!.Panel,120)&&month==new DateTime(2026,3,1),"Collapsed calendar does not consume shelf wheel");
            Find("Развернуть календарь").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
            Require(!collapsed&&calendarUi!.Days!.Children.Count==42,"Expand after wheel remains correct");
            ReviewCalendarPickers(directory);
            System.IO.File.WriteAllText(System.IO.Path.Combine(directory,"CalendarWheel.txt"),"PASS month/year/day local; 42 cells fixed height; partial 120 detents, opposite cancellation, two steps, boundaries, noncalendar scroll unaffected, collapsed pass-through, notification refresh retains calendar; reduced motion; native calendar action covered by existing ShellActions fixture.");
        }catch(Exception e){System.IO.File.WriteAllText(System.IO.Path.Combine(directory,"CalendarReviewFailure.txt"),e.ToString());throw;}finally{CultureInfo.CurrentCulture=oldCulture;inNotifications=false;reviewNotices=null;frame.Child=viewport;}
    }
}
