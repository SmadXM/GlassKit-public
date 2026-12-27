using System.Globalization;
using System.Windows.Automation;

namespace GlassKit.ControlCenter;

sealed partial class Center{
    void ReviewCalendarPickers(string directory){
        var rows=new List<string>();
        var oldMac=reviewMacMode;
        var oldShelf=macShelfSession;
        try{
            foreach(bool mac in new[]{false,true}){
                string mode=mac?"macOS":"Windows";
                void Require(bool good,string message){
                    rows.Add((good?"PASS ":"FAIL ")+mode+": "+message);
                    if(!good)throw new InvalidOperationException(rows[^1]);
                }
                reviewMacMode=mac;macShelfSession=mac;
                if(mac)PrepareWidgetReview();
                selected=new(2026,1,15);month=new(2026,1,1);collapsed=false;calendarUi=null;
                DrawInbox(true);UpdateLayout();
                var root=frame.Child;var ui=calendarUi!;var days=ui.Days!;double height=Height;
                var selectedBefore=selected;
                T? Find<T>(string id) where T:Control => Children<T>(ui.Panel)
                    .FirstOrDefault(c=>AutomationProperties.GetAutomationId(c)==id&&c.IsVisible);
                void Click(Button b){b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();}
                void Stable(string label)=>Require(ReferenceEquals(root,frame.Child)&&ReferenceEquals(ui,calendarUi)&&
                    ReferenceEquals(days,calendarUi!.Days)&&Math.Abs(Height-height)<.5&&selected==selectedBefore,label);
                var monthTitle=Find<Button>("calendar:month-picker");
                var yearTitle=Find<Button>("calendar:year-picker");
                Require(monthTitle is {Focusable:true,IsTabStop:true}&&yearTitle is {Focusable:true,IsTabStop:true},
                    "month and year are separate visible keyboard controls");
                Require(Children<TextBlock>(monthTitle!).Any(t=>t.Text=="Январь")&&
                    Children<TextBlock>(yearTitle!).Any(t=>t.Text=="2026"),"headers use localized month and current year");
                Click(monthTitle!);
                var december=Find<Button>("calendar:month:12");
                Require(december is {IsEnabled:true}&&!days.IsVisible,"month opens localized inline choices without covering other controls");
                Require(Children<TextBlock>(december!).Any(t=>t.Text=="Дек.")||
                    AutomationProperties.GetName(december!)=="Декабрь","month choice has its localized accessible name");
                Stable("opening month choices does not rebuild or resize shelf");
                Record(mode+"CalendarMonthPicker",directory,"Уведомления");
                Click(december!);
                Require(month==new DateTime(2026,12,1)&&days.IsVisible&&Find<Button>("calendar:month:12")==null,
                    "choosing December browses to it and restores dates");
                Stable("choosing a month leaves notification/shelf identity, height and selected date intact");
                Click(yearTitle!);
                var year=Find<TextBox>("calendar:year-input");
                var next=Find<Button>("calendar:year-next");
                Require(year is {Focusable:true,IsTabStop:true}&&next is {IsEnabled:true}&&!days.IsVisible,
                    "year offers bounded pages and accessible exact entry");
                Record(mode+"CalendarYearPicker",directory,"Уведомления");
                var localYear=Find<Button>("calendar:year:2026");
                Require(localYear!=null,"year page includes the displayed year");
                Click(next!);
                Require(Find<Button>("calendar:year:2026")==null&&month==new DateTime(2026,12,1),
                    "paging year choices does not jump the calendar before selection");
                Back();UpdateLayout();
                Require(days.IsVisible&&month==new DateTime(2026,12,1)&&IsVisible&&opened,
                    "Escape returns to the calendar before closing the shelf");
                Stable("Escape leaves notification/shelf identity, height and selected date intact");
                Click(yearTitle!);year=Find<TextBox>("calendar:year-input")!;
                year.Text="10000";UpdateLayout();
                Require(Find<Button>("calendar:year-go") is {IsEnabled:false},"out-of-range year cannot be submitted");
                year.Text="2032";UpdateLayout();
                var go=Find<Button>("calendar:year-go");
                Require(go is {IsEnabled:true},"valid exact year can be submitted");
                Click(go!);
                Require(month==new DateTime(2032,12,1)&&days.IsVisible&&Find<TextBox>("calendar:year-input")==null,
                    "changing the year preserves the browsed month and restores the dates");
                Stable("choosing a year leaves notification/shelf identity, height and selected date intact");
            }
        }finally{
            reviewMacMode=oldMac;macShelfSession=oldShelf;
            System.IO.File.WriteAllLines(System.IO.Path.Combine(directory,"CalendarPicker.txt"),rows);
        }
    }
}
