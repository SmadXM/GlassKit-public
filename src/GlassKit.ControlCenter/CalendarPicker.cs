using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace GlassKit.ControlCenter;

sealed partial class Center{
    enum CalendarPickerKind{None,Month,Year}
    const int CalendarYearPageSize=12;

    Button CalendarPickerHeader(CalendarUi ui,CalendarPickerKind kind,TextBlock text){
        bool byYear=kind==CalendarPickerKind.Year;
        string title=byYear?"Выбрать год":"Выбрать месяц";
        var button=kit.Button(title,()=>ToggleCalendarPicker(ui,kind),"Ghost",29,text);
        button.HorizontalContentAlignment=HorizontalAlignment.Left;
        button.Padding=new(4,0,4,0);
        if(byYear)button.MinWidth=42;else button.MaxWidth=104;
        button.ToolTip=kit.Tip(title);
        AutomationProperties.SetAutomationId(button,byYear?"calendar:year-picker":"calendar:month-picker");
        return button;
    }
    static void UpdateCalendarPickerHeader(Button button,CalendarPickerKind kind,string value)=>
        AutomationProperties.SetName(button,(kind==CalendarPickerKind.Year?"Выбрать год: ":"Выбрать месяц: ")+value);

    void ToggleCalendarPicker(CalendarUi ui,CalendarPickerKind kind){
        if(!ReferenceEquals(ui,calendarUi)||ui.PickerHost==null||ui.DateHost==null)return;
        if(ui.Picker==kind){CloseCalendarPicker(ui,true);return;}
        ui.Picker=kind;
        ui.YearPage=CalendarYearPage(ui.Culture.DateTimeFormat.Calendar.GetYear(month));
        ui.DateHost.Visibility=Visibility.Hidden;
        ui.PickerHost.Visibility=Visibility.Visible;
        DrawCalendarPicker(ui);
    }
    bool CloseCalendarPicker()=>calendarUi is {} ui&&ui.PickerHost?.IsVisible==true&&CloseCalendarPicker(ui,true);
    bool CloseCalendarPicker(CalendarUi ui,bool restoreFocus){
        if(ui.Picker==CalendarPickerKind.None||ui.PickerHost is not {} host||ui.DateHost is not {} dates)return false;
        var opener=ui.Picker==CalendarPickerKind.Month?ui.MonthButton:ui.YearButton;
        ui.Picker=CalendarPickerKind.None;
        host.Visibility=Visibility.Collapsed;
        host.Children.Clear();
        dates.Visibility=Visibility.Visible;
        if(restoreFocus&&opener!=null)CalendarPickerFocus(ui,opener,CalendarPickerKind.None);
        return true;
    }
    void CalendarPickerFocus(CalendarUi ui,Control target,CalendarPickerKind mode){
        if(reviewMode||!opened||!IsActive)return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{
            if(opened&&IsActive&&ReferenceEquals(ui,calendarUi)&&ui.Picker==mode&&target.IsVisible&&target.IsEnabled)
                target.Focus();
        }));
    }

    static int CalendarYearPage(int year)=>1+(year-1)/CalendarYearPageSize*CalendarYearPageSize;
    // Use the active calendar's own arithmetic. For calendars with eras reject
    // ambiguous numeric years from another era. Existing arrows/wheel span eras.
    static bool TryCalendarPickerTarget(System.Globalization.Calendar calendar,DateTime current,int value,bool byYear,out DateTime target){
        target=current;
        if(value<1||value>(byYear?9999:13))return false;
        int from=byYear?calendar.GetYear(current):calendar.GetMonth(current);
        if(value==from)return true;
        if(!TryCalendarShift(calendar,current,value-from,byYear,out var candidate)||
            calendar.GetEra(candidate)!=calendar.GetEra(current))return false;
        if(byYear?calendar.GetYear(candidate)!=value:
            calendar.GetYear(candidate)!=calendar.GetYear(current)||calendar.GetMonth(candidate)!=value)return false;
        target=candidate;
        return true;
    }

    Button CalendarPickerChoice(string name,string label,string id,bool chosen,bool enabled,Action action){
        var button=kit.Button(name,action,chosen?"Primary":"Secondary",31,
            kit.Label(label,13,chosen?PanelActiveGlyph:kit.Text,chosen?620:450));
        if(chosen)button.Background=PanelActive;
        button.Margin=new(2);
        button.IsEnabled=enabled;
        AutomationProperties.SetAutomationId(button,id);
        return button;
    }
    void DrawCalendarPicker(CalendarUi ui,int focusPage=0){
        if(ui.PickerHost is not {} host)return;
        var mode=ui.Picker;
        var culture=ui.Culture;
        var format=culture.DateTimeFormat;
        var calendar=format.Calendar;
        int currentYear=calendar.GetYear(month),currentMonth=calendar.GetMonth(month);
        host.Children.Clear();
        var choices=new UniformGrid{Columns=4};
        void Choose(DateTime target){
            if(!ReferenceEquals(ui,calendarUi)||ui.Picker!=mode)return;
            CloseCalendarPicker(ui,true);
            if(target==month)return;
            month=target;
            UpdateCalendar(ui,true); // Keep the selected date, as the month/year arrows do.
        }
        Control? focus=null;
        if(mode==CalendarPickerKind.Month){
            int count=calendar.GetMonthsInYear(currentYear,calendar.GetEra(month));
            for(int i=1;i<=count;i++){
                bool valid=TryCalendarPickerTarget(calendar,month,i,false,out var target);
                string fallback=i.ToString(culture);
                string name=valid?Capital(target.ToString("MMMM",culture),culture):Capital(format.GetMonthName(i),culture);
                string label=valid?Capital(target.ToString("MMM",culture),culture):Capital(format.GetAbbreviatedMonthName(i),culture);
                if(name.Length==0)name=fallback;
                if(label.Length==0)label=name;
                var entry=CalendarPickerChoice(name,label,$"calendar:month:{i}",i==currentMonth,valid,()=>Choose(target));
                if(i==currentMonth)focus=entry;
                choices.Children.Add(entry);
            }
            host.Children.Add(Stack(kit.Label("Месяц",12,kit.Muted,550),Gap(5),choices));
        }else if(mode==CalendarPickerKind.Year){
            int first=ui.YearPage,last=Math.Min(9999,first+CalendarYearPageSize-1);
            bool Valid(int year)=>TryCalendarPickerTarget(calendar,month,year,true,out _);
            bool HasChoices(int start)=>start>=1&&start<=9999&&
                Enumerable.Range(start,Math.Min(9999-start+1,CalendarYearPageSize)).Any(Valid);
            var pageLabel=kit.Label($"{first.ToString(culture)} – {last.ToString(culture)}",13,kit.Muted,550);
            pageLabel.TextAlignment=TextAlignment.Center;
            var prev=IconButton("Предыдущая группа лет","\uE76B",()=>{ui.YearPage-=CalendarYearPageSize;DrawCalendarPicker(ui,-1);},12);
            var next=IconButton("Следующая группа лет","\uE76C",()=>{ui.YearPage+=CalendarYearPageSize;DrawCalendarPicker(ui,1);},12);
            prev.IsEnabled=HasChoices(first-CalendarYearPageSize);next.IsEnabled=HasChoices(first+CalendarYearPageSize);
            AutomationProperties.SetAutomationId(prev,"calendar:year-prev");
            AutomationProperties.SetAutomationId(next,"calendar:year-next");
            for(int i=first;i<=last;i++){
                bool enabled=TryCalendarPickerTarget(calendar,month,i,true,out var target);
                string label=i.ToString(culture);
                var entry=CalendarPickerChoice(label,label,$"calendar:year:{i}",i==currentYear,enabled,()=>Choose(target));
                if(i==currentYear)focus=entry;
                choices.Children.Add(entry);
            }
            var input=new TextBox{Height=30,MaxLength=9,FontFamily=kit.Font,FontSize=13,
                Background=kit.Inset,Foreground=kit.Text,CaretBrush=kit.Text,BorderBrush=kit.Edge,
                Padding=new(7,0,7,0),VerticalContentAlignment=VerticalAlignment.Center,Text=currentYear.ToString(culture)};
            AutomationProperties.SetName(input,"Введите год");
            AutomationProperties.SetAutomationId(input,"calendar:year-input");
            bool Target(out DateTime target){
                target=month;
                return int.TryParse(input.Text,NumberStyles.None,culture,out int year)&&
                    TryCalendarPickerTarget(calendar,month,year,true,out target);
            }
            void Submit(){if(Target(out var target))Choose(target);}
            var go=kit.Button("Перейти",Submit,"Secondary",30);
            AutomationProperties.SetAutomationId(go,"calendar:year-go");
            go.IsEnabled=Target(out _);
            input.TextChanged+=(_,_)=>go.IsEnabled=Target(out _);
            input.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Submit();}};
            host.Children.Add(Stack(Row((29,prev),(0,pageLabel),(29,next)),Gap(3),choices,Gap(6),
                Row((-1,kit.Label("Год",12,kit.Muted)),(8,Gap(1)),(0,input),(6,Gap(1)),(82,go))));
            focus=focusPage switch{
                <0 when prev.IsEnabled=>prev,
                >0 when next.IsEnabled=>next,
                _=>focus??choices.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled)??(Control)input
            };
        }
        if(focus!=null)CalendarPickerFocus(ui,focus,mode);
    }
}
