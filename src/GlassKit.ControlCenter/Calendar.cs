using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    DateTime selected,month;
    bool collapsed;
    // Keep the month controls and day grid stable during both local navigation
    // and unrelated inbox refreshes; a new session/style owns a new visual tree.
    sealed class CalendarUi(Kit kit,CultureInfo culture,int epoch,bool collapsed){
        internal readonly Kit Kit=kit;
        internal readonly CultureInfo Culture=culture;
        internal readonly int Epoch=epoch;
        internal readonly bool Collapsed=collapsed;
        internal readonly StackPanel Panel=new();
        internal readonly StackPanel ActionHost=new();
        internal TextBlock TodayLabel=null!;
        internal TextBlock? MonthLabel,YearLabel;
        internal Button? MonthButton,YearButton;
        internal Grid? PickerHost;
        internal StackPanel? DateHost;
        internal CalendarPickerKind Picker;
        internal int YearPage;
        internal UniformGrid? Days;
        internal DateTime RenderedMonth,RenderedSelected,RenderedToday,ActionSelected;
        internal string? ActionNote;
        internal int WheelRemainder;
    }
    CalendarUi? calendarUi;
    internal static int CalendarWheelStep(ref int remainder,int delta){
        long total=(long)remainder+delta;
        remainder=(int)(total%120);
        // Positive wheel means earlier; retain high-resolution partial deltas,
        // cap anomalous single events rather than traversing years accidentally.
        return -(int)Math.Clamp(total/120,-24,24);
    }
    internal static DateTime CalendarMonthStart(System.Globalization.Calendar calendar,DateTime day){
        int previous=calendar.GetDayOfMonth(day)-1;
        return new DateTime(Math.Max(calendar.MinSupportedDateTime.Ticks,day.Date.Ticks-previous*TimeSpan.TicksPerDay));
    }
    internal static bool TryCalendarShift(System.Globalization.Calendar calendar,DateTime current,int count,bool year,out DateTime result){
        result=current;
        if(count==0)return false;
        try{
            var next=CalendarMonthStart(calendar,year?calendar.AddYears(current,count):calendar.AddMonths(current,count));
            if(next<calendar.MinSupportedDateTime||next>calendar.MaxSupportedDateTime||next==current)return false;
            result=next;return true;
        }catch(ArgumentException){return false;}
    }
    static string Capital(string value,CultureInfo culture)=>
        value.Length==0?value:culture.TextInfo.ToUpper(value[..1])+value[1..];
    FrameworkElement CalendarView(){
        var culture=CultureInfo.CurrentCulture;
        // Calendar/locale changes may reuse the same culture name with a new
        // Calendar or weekday convention, so include both in the identity.
        if(calendarUi is not {} ui||!ReferenceEquals(ui.Kit,kit)||ui.Epoch!=epoch||ui.Collapsed!=collapsed||
            ui.Culture.Name!=culture.Name||ui.Culture.DateTimeFormat.Calendar.GetType()!=culture.DateTimeFormat.Calendar.GetType()||
            ui.Culture.DateTimeFormat.FirstDayOfWeek!=culture.DateTimeFormat.FirstDayOfWeek){
            ui=BuildCalendar(culture);calendarUi=ui;
        }else UpdateCalendar(ui,false);
        // DrawInbox can replace the notification layout. Preserve the actual
        // calendar subtree and detach it before adding it to a new parent.
        Control? focus=ui.Panel.IsKeyboardFocusWithin?Keyboard.FocusedElement as Control:null;
        if(ui.Panel.Parent is Panel parent)parent.Children.Remove(ui.Panel);
        else if(ui.Panel.Parent is ContentControl content)content.Content=null;
        if(focus!=null&&!reviewMode)Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>{
            if(opened&&IsActive&&ReferenceEquals(calendarUi,ui)&&!frame.IsKeyboardFocusWithin&&focus.IsVisible&&focus.IsEnabled)focus.Focus();
        }));
        return ui.Panel;
    }
    CalendarUi BuildCalendar(CultureInfo culture){
        var ui=new CalendarUi(kit,culture,epoch,collapsed);
        var calendar=culture.DateTimeFormat.Calendar;
        void Select(DateTime day){
            CloseCalendarPicker(ui,false);
            selected=day;
            month=CalendarMonthStart(calendar,day);
            UpdateCalendar(ui,false,true);
        }
        void Shift(int count,bool year=false){
            if(TryCalendarShift(calendar,month,count,year,out var next)){
                CloseCalendarPicker(ui,true);
                month=next;UpdateCalendar(ui,true);
            }
        }
        ui.TodayLabel=kit.Label("",MacMode?19:22,null,600);
        var title=kit.Button("Сегодня",()=>Select(DateTime.Today),"Icon",36,ui.TodayLabel);
        title.HorizontalContentAlignment=HorizontalAlignment.Left;title.Padding=new(0);title.ToolTip=kit.Tip("Вернуться к сегодняшней дате");
        ui.Panel.Children.Add(Row((0,title),(32,IconButton(collapsed?"Развернуть календарь":"Свернуть календарь",
            collapsed?"\uE70D":"\uE70E",()=>{collapsed=!collapsed;DrawInbox();},13))));
        if(!collapsed){
            ui.Panel.Children.Add(Gap(8));ui.MonthLabel=kit.Label("",15,kit.Text,550);ui.YearLabel=kit.Label("",15,kit.Text,550);
            ui.MonthButton=CalendarPickerHeader(ui,CalendarPickerKind.Month,ui.MonthLabel);
            ui.YearButton=CalendarPickerHeader(ui,CalendarPickerKind.Year,ui.YearLabel);
            var legend=Row((-1,ui.MonthButton),(-1,ui.YearButton),(0,Gap(1)));
            ui.Panel.Children.Add(Row((0,legend),
                (29,IconButton("Предыдущий год","\uE892",()=>Shift(-1,true),13)),
                (29,IconButton("Предыдущий месяц","\uE76B",()=>Shift(-1),12)),
                (29,IconButton("Следующий месяц","\uE76C",()=>Shift(1),12)),
                (29,IconButton("Следующий год","\uE893",()=>Shift(1,true),13))));
            var format=culture.DateTimeFormat;var weekdays=new UniformGrid{Columns=7,Rows=1,Height=25};
            for(int i=0;i<7;i++){
                var name=format.GetAbbreviatedDayName((DayOfWeek)(((int)format.FirstDayOfWeek+i)%7));
                var label=kit.Label(name,11,kit.Muted,550);label.TextAlignment=TextAlignment.Center;
                weekdays.Children.Add(label);
            }
            var content=new Grid{Height=199,ClipToBounds=true};
            ui.DateHost=Stack(weekdays);
            ui.PickerHost=new Grid{Visibility=Visibility.Collapsed};
            KeyboardNavigation.SetDirectionalNavigation(ui.PickerHost,KeyboardNavigationMode.Contained);
            content.Children.Add(ui.DateHost);content.Children.Add(ui.PickerHost);
            ui.Panel.Children.Add(content);
            // Six weeks for every month: no height bounce or reflow of notices.
            ui.Days=new UniformGrid{Columns=7,Rows=6,Height=174,ClipToBounds=true};
            // Clip only the travelling day grid; weekday row, navigation and
            // parent shelf never move. Keep all six weeks at a stable height.
            ui.Days.RenderTransform=new TranslateTransform();
            var dayViewport=new Grid{Height=174,ClipToBounds=true};
            dayViewport.Children.Add(ui.Days);ui.DateHost.Children.Add(dayViewport);
            ui.Panel.PreviewMouseWheel+=(_,e)=>{
                if(e.Delta==0)return;
                e.Handled=true;int count=CalendarWheelStep(ref ui.WheelRemainder,e.Delta);
                if(count!=0)Shift(count);
            };
        }
        ui.Panel.Children.Add(ui.ActionHost);
        UpdateCalendar(ui,false);return ui;
    }
    void UpdateCalendar(CalendarUi ui,bool animate,bool selectDay=false){
        var culture=ui.Culture;var format=culture.DateTimeFormat;var calendar=format.Calendar;var today=DateTime.Today;
        if(ui.RenderedToday!=today)
            ui.TodayLabel.Text=Capital(today.ToString("dddd",culture)+", "+today.ToString("M",culture),culture);
        if(ui.Days is {} grid&&(ui.RenderedMonth!=month||ui.RenderedSelected!=selected||ui.RenderedToday!=today||grid.Children.Count==0)){
            bool changedMonth=ui.RenderedMonth!=month;
            double direction=month>ui.RenderedMonth?1:-1;
            var focused=grid.IsKeyboardFocusWithin&&Keyboard.FocusedElement is Button prior&&prior.Tag is DateTime date?date:(DateTime?)null;
            ui.MonthLabel!.Text=Capital(month.ToString("MMMM",culture),culture);
            ui.YearLabel!.Text=calendar.GetYear(month).ToString(culture);
            UpdateCalendarPickerHeader(ui.MonthButton!,CalendarPickerKind.Month,ui.MonthLabel.Text);
            UpdateCalendarPickerHeader(ui.YearButton!,CalendarPickerKind.Year,ui.YearLabel.Text);
            int offset=((int)month.DayOfWeek-(int)format.FirstDayOfWeek+7)%7;
            grid.BeginAnimation(OpacityProperty,null);grid.Opacity=1;
            var slide=(TranslateTransform)grid.RenderTransform;
            double priorY=slide.Y;slide.BeginAnimation(TranslateTransform.YProperty,null);slide.Y=0;
            grid.Children.Clear();
            for(int i=0;i<42;i++){
                DateTime day;
                try{day=month.AddDays(i-offset);}
                catch(ArgumentOutOfRangeException){grid.Children.Add(Gap(29));continue;}
                if(day<calendar.MinSupportedDateTime||day>calendar.MaxSupportedDateTime){grid.Children.Add(Gap(29));continue;}
                bool now=day==today,chosen=day==selected,same=calendar.GetMonth(day)==calendar.GetMonth(month)&&
                    calendar.GetYear(day)==calendar.GetYear(month)&&calendar.GetEra(day)==calendar.GetEra(month);
                var active=PanelActiveGlyph;
                var text=kit.Label(calendar.GetDayOfMonth(day).ToString(culture),13,now?active:same?kit.Text:kit.Muted,now||chosen?650:400);
                text.TextAlignment=TextAlignment.Center;
                var mark=new Border{Width=27,Height=27,CornerRadius=new(14),Child=text,
                    Background=now?PanelActive:chosen?PanelBadge:Brushes.Transparent,
                    BorderThickness=new(chosen&&!now?1:0),BorderBrush=PanelLink};
                var button=kit.Button(day.ToString("D",culture),()=>{
                    selected=day;month=CalendarMonthStart(calendar,day);UpdateCalendar(ui,false,true);
                },"Icon",29,mark);button.Tag=day;grid.Children.Add(button);
            }
            // The next month appears from below, previous from above; rapid
            // detents retarget the current grid, never queue independent animations.
            // Respect Reduce Motion and leave both layout and focus unchanged.
            if(animate&&changedMonth&&kit.Motion){
                double from=direction*Math.Max(24,Math.Min(34,Math.Abs(priorY)));
                slide.BeginAnimation(TranslateTransform.YProperty,Curve(from,0,200));
                grid.BeginAnimation(OpacityProperty,Curve(.70,1,200));
            }
            if(focused.HasValue&&!reviewMode&&opened&&IsActive){
                var target=grid.Children.OfType<Button>().FirstOrDefault(b=>b.Tag is DateTime d&&d==(selectDay?selected:focused))??
                    grid.Children.OfType<Button>().FirstOrDefault(b=>b.Tag is DateTime d&&calendar.GetMonth(d)==calendar.GetMonth(month));
                target?.Focus();
            }
        }
        ui.RenderedMonth=month;ui.RenderedSelected=selected;ui.RenderedToday=today;
        string note=ShellNote(DayKey(selected),"");
        if(ui.ActionSelected!=selected||ui.ActionNote!=note||ui.ActionHost.Children.Count==0){
            ui.ActionSelected=selected;ui.ActionNote=note;ui.ActionHost.Children.Clear();ui.ActionHost.Children.Add(CalendarAction());
        }
    }
}
