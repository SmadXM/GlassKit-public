using System.Windows.Threading;
using Task=System.Threading.Tasks.Task;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using System.Threading.Tasks;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    NotificationOptions prefs=new();
    INotificationFeed? source;
    Func<Action,INotificationFeed>? reviewInboxFeed;
    readonly HashSet<string> folded=[],seenGroups=[];
    Notice[]? reviewNotices;
    readonly HashSet<uint> expanded=[];
    readonly List<uint> noticePath=[];
    void CollapseTopNotice(){
        while(noticePath.Count>0){
            int last=noticePath.Count-1;uint id=noticePath[last];noticePath.RemoveAt(last);
            if(expanded.Remove(id)){DrawInbox();return;}
        }
        if(expanded.Count>0)expanded.Remove(expanded.First());
        DrawInbox();
    }
    string feedback="";
    bool deleting,queued,inboxReading,inboxReadAgain,inboxInitialRead,inboxReadRequest;
    Border? inboxHeaderSlot;
    StackPanel? inboxContent,inboxBody;
    double inboxMaxHeight,inboxInnerWidth;
    double inboxContentLimit;
    bool inboxReserved;
    readonly DispatcherTimer fallbackRefresh=new(){Interval=TimeSpan.FromSeconds(8)};
    double offset,inboxScale;
    readonly HashSet<uint> changedNotices=[];
    static HashSet<uint> NoticeDelta(Notice[] before,Notice[] after){
        var old=before.ToDictionary(n=>n.Id);
        return after.Where(n=>!old.TryGetValue(n.Id,out var prior)||(prior.Key,prior.App,prior.Time,prior.Title,prior.Body)!=(n.Key,n.App,n.Time,n.Title,n.Body)).Select(n=>n.Id).ToHashSet();
    }
    void AnimateEntry(FrameworkElement tile,IEnumerable<uint> ids)=>AnimateEntry(tile,ids,kit.Motion);
    void AnimateEntry(FrameworkElement tile,IEnumerable<uint> ids,bool motion){
        // Consume once per feed diff, not once per calendar redraw or virtualization pass.
        bool changed=false;foreach(uint id in ids)changed|=changedNotices.Remove(id);
        if(changed&&motion)tile.BeginAnimation(OpacityProperty,Curve(.55,1,135));
    }
    void CheckInbox(object? sender,EventArgs args){
        if(!deleting&&source!=null&&source.Message==""&&!source.Live)SyncInbox(false,true);
    }
    void StartInbox(){
        if(!reviewMode)prefs=NotificationOptions.Load();
        selected=DateTime.Today;
        month=selected.AddDays(1-System.Globalization.CultureInfo.CurrentCulture.Calendar.GetDayOfMonth(selected));
        collapsed=false;offset=0;feedback="";deleting=queued=inboxReading=inboxReadAgain=inboxReadRequest=false;inboxInitialRead=true;
        folded.Clear();seenGroups.Clear();expanded.Clear();noticePath.Clear();changedNotices.Clear();
        inboxReserved=false;inboxHeaderSlot=null;inboxContent=null;inboxBody=null;
        int session=epoch;
        void Changed()=>Dispatcher.BeginInvoke(()=>{
            if(session!=epoch)return;
            if(deleting){queued=true;return;}
            SyncInbox();
        });
        source=reviewMode?(reviewInboxFeed??throw new InvalidOperationException("Synthetic inbox fixture required"))(Changed):new NotificationSource(Changed);
        fallbackRefresh.Tick+=CheckInbox;
        macShelfSession=MacMode;if(macShelfSession){collapsed=true;if(reviewMode)PrepareWidgetReview();else StartMacShelfWidgets();}
    }
    void OpenInbox(){
        StartInbox();
        // One initial notification snapshot before showing, but never wait unboundedly
        // for the system service. A missing/slow provider gets a stable reserved slot.
        openingBatch.Begin(OpeningProvider.Inbox);
        openingDeadline.Interval=TimeSpan.FromMilliseconds(240);openingDeadline.Start();
        SyncInbox();
    }
    void StopInbox(){
        if(macShelfSession){StopMacShelfWidgets();macShelfSession=false;}
        fallbackRefresh.Stop();fallbackRefresh.Tick-=CheckInbox;
        source?.Dispose();source=null;inboxReading=inboxReadAgain=inboxReadRequest=false;
        calendarUi=null; // Session ended: the calendar child would otherwise retain its detached notification body.
        inboxHeaderSlot=null;inboxContent=null;inboxBody=null;inboxReserved=false;
        if(!IsVisible)frame.Child=null;
    }
    async void SyncInbox(bool request=false,bool check=false){
        if(source is not {} feed)return;
        if(inboxReading){inboxReadAgain=true;inboxReadRequest|=request;return;}
        inboxReading=true;var before=feed.Items;var message=feed.Message;bool live=feed.Live,canRequest=feed.CanRequest;
        await feed.Read(request);
        if(feed!=source)return;
        inboxReading=false;
        bool again=inboxReadAgain,requestAgain=inboxReadRequest;inboxReadAgain=inboxReadRequest=false;
        if(deleting){queued=true;return;}
        if(!feed.Live&&feed.Message=="")fallbackRefresh.Start();else fallbackRefresh.Stop();
        bool initial=inboxInitialRead;
        // An event received during the initial read may describe newer data.
        // Consume its coalesced read before first presentation if time permits.
        // Do not restart the original deadline, even when events keep arriving.
        if(initial&&again&&firstFramePending&&openingBatch.Waiting){
            SyncInbox(requestAgain);return;
        }
        bool changed=initial||message!=feed.Message||live!=feed.Live||canRequest!=feed.CanRequest||feedback!=""||
            !before.Select(n=>(n.Id,n.Key,n.App,n.Time,n.Title,n.Body)).SequenceEqual(feed.Items.Select(n=>(n.Id,n.Key,n.App,n.Time,n.Title,n.Body)));
        inboxInitialRead=false;
        if(!changed){if(again)SyncInbox(requestAgain);return;}
        if(!reviewMode&&feed.Message==""&&feed.Items.Length>0)try{
            Directory.CreateDirectory(SharedLook.Root);
            File.WriteAllText(NotificationOptions.Seen,feed.Items[0].Time.UtcTicks.ToString());
        }catch(IOException){}catch(UnauthorizedAccessException){}
        if(!reviewMode)CenterLink.Signal(CenterLink.Badge);
        feedback="";changedNotices.Clear();
        if(!initial)changedNotices.UnionWith(NoticeDelta(before,feed.Items));
        if(initial&&firstFramePending&&openingBatch.Complete(OpeningProvider.Inbox)){
            DrawInbox();PresentPanel(false);
        }else if(!UpdateInboxFeed(feed))DrawInbox();
        if(again)SyncInbox(requestAgain);
    }
    bool UpdateInboxFeed(INotificationFeed feed){
        if(MacShelf&&(editing||detail!="")||inboxHeaderSlot is not {} header||inboxContent is not {} content||inboxBody is not {} body)return false;
        if(MacShelf?macShelfScroll==null||!ReferenceEquals(frame.Child,macShelfScroll):!ReferenceEquals(frame.Child,body))return false;
        // Keep the entire shelf/calendar/outer scroll container. Only the
        // notification stream and header have changed. Restore a uniquely
        // identified focus action after replacement, not a repeated title.
        MacFocus? focus=!reviewMode&&opened&&IsActive&&(header.IsKeyboardFocusWithin||content.IsKeyboardFocusWithin)&&Keyboard.FocusedElement is Control focused?
            GetMacFocus(focused,Children<Control>(body)):null;
        var items=prefs.Newest?feed.Items:feed.Items.Reverse().ToArray();
        header.Child=InboxHeader(items,feed.Live,content);
        FillInboxContent(content,items,feed.Message,feed.CanRequest,inboxContentLimit,false);
        // A bounded opening fallback stays the exact same height; settled new
        // arrivals may need more/less space, but never replay the open animation.
        if(!inboxReserved){
            body.InvalidateMeasure();body.Measure(new Size(inboxInnerWidth,double.PositiveInfinity));
            Height=Math.Min(inboxMaxHeight,Math.Ceiling(body.DesiredSize.Height+InboxInset));
            BeginAnimation(HeightProperty,null);
            if(!reviewMode&&tray==0&&IsVisible)Position();
        }
        if(focus!=null&&!reviewMode&&opened&&IsActive){
            frame.UpdateLayout();if(!frame.IsKeyboardFocusWithin)FindMacFocus(Children<Control>(body),focus)?.Focus();
        }
        return true;
    }
    async void DeleteNotices(Notice[] items,FrameworkElement visual){
        if(deleting||source is not {} feed)return;
        deleting=true;
        bool ok=await feed.Remove(items);
        if(feed!=source)return;
        if(ok&&kit.Motion){
            visual.BeginAnimation(OpacityProperty,Curve(1,0,110));
            visual.BeginAnimation(HeightProperty,Curve(visual.ActualHeight,0,110));
            await Task.Delay(115);
            if(feed!=source)return;
        }
        deleting=false;
        feedback=ok?"":"Windows не подтвердила удаление";
        if(!UpdateInboxFeed(feed))DrawInbox();
        CenterLink.Signal(CenterLink.Badge);
        if(queued&&ok){queued=false;SyncInbox();}
    }
    UIElement SourceIcon(Notice n){
        if(n.Logo==null)return kit.Icon("bell",16,PanelLink);
        var logo=new Image{Width=21,Height=21};_=NotificationSource.LoadLogo(logo,n.Logo);return logo;
    }
    Border NoticeTile(UIElement child)=>new(){Child=child,Padding=new(10,6,6,6),Margin=new(0,0,6,6),
        Background=PanelPlate,CornerRadius=new(MacMode?15:10),BorderBrush=kit.Edge,
        BorderThickness=new(SystemParameters.HighContrast?1:0)};
    FrameworkElement NoticeRow(Notice n){
        var row=Stack();
        var local=n.Time.LocalDateTime;string stamp=local.Date==DateTime.Today?local.ToString("t"):local.ToString("g");
        row.Children.Add(Row((0,kit.Label(n.App,13,kit.Secondary,500)),
            (-1,kit.Label(stamp,10,kit.Muted)),(27,MacFocusId(IconButton("Закрыть уведомление","\uE711",()=>DeleteNotices([n],row),10),$"notice:{n.Id}:close"))));
        bool full=expanded.Contains(n.Id);
        var title=kit.Label(n.Title,14,null,550);
        var body=kit.Label(n.Body,13,kit.Secondary);
        if(full)title.TextWrapping=TextWrapping.Wrap;
        body.TextWrapping=TextWrapping.Wrap;body.LineHeight=17;
        if(!full)body.MaxHeight=17;
        var text=Stack(title);if(n.Body.Length>0){text.Children.Add(Gap(3));text.Children.Add(body);}
        var open=kit.Button(full?"Свернуть текст":"Раскрыть текст",()=>{
            if(expanded.Add(n.Id))noticePath.Add(n.Id);else{expanded.Remove(n.Id);noticePath.Remove(n.Id);}DrawInbox();
        },"Icon",double.NaN,Row((0,text),(18,Glyph(full?"\uE70E":"\uE70D",11,kit.Secondary))));
        MacFocusId(open,$"notice:{n.Id}:expand");open.HorizontalContentAlignment=HorizontalAlignment.Stretch;open.Padding=new(0,0,3,2);
        row.Children.Add(open);
        if(full)row.Children.Add(SourceActions(n));
        var entry=NoticeTile(Row((26,new Border{Child=SourceIcon(n),VerticalAlignment=VerticalAlignment.Top,Margin=new(0,8,0,0)}),(7,Gap(1)),(0,row)));
        AnimateEntry(entry,[n.Id]);return entry;
    }

    FrameworkElement GroupRow(Notice[] group){
        string key=group[0].Key;bool closedGroup=folded.Contains(key);
        var row=Stack();var recent=group.MaxBy(n=>n.Time)!;
        var cap=Stack(kit.Label(recent.App,closedGroup?14:13,closedGroup?kit.Text:kit.Secondary,620));
        if(closedGroup){cap.Children.Add(Gap(3));cap.Children.Add(kit.Label(recent.Title,13,kit.Secondary));}
        var counter=new Border{Child=kit.Label(group.Length.ToString(),11,PanelTextLink,610),
            Background=PanelBadge,CornerRadius=new(9),Padding=new(7,2,7,2),VerticalAlignment=VerticalAlignment.Center};
        var toggle=kit.Button(recent.App,()=>{
            if(!folded.Add(key))folded.Remove(key);
            DrawInbox();
        },"Icon",closedGroup?48:31,Row((25,SourceIcon(recent)),(7,Gap(1)),(0,cap),(-1,counter),
            (24,Glyph(closedGroup?"\uE76C":"\uE70D",11,kit.Muted))));
        MacFocusId(toggle,$"group:{key}:toggle");toggle.HorizontalContentAlignment=HorizontalAlignment.Stretch;toggle.Padding=new(0);toggle.ToolTip=kit.Tip(closedGroup?"Показать уведомления группы":"Свернуть группу");
        row.Children.Add(Row((0,toggle),(29,MacFocusId(IconButton("Очистить группу","\uE74D",()=>DeleteNotices(group,row),12),$"group:{key}:clear"))));
        if(!closedGroup)return new Border{Child=row,Margin=new(3,3,8,4)};
        var summary=NoticeTile(row);AnimateEntry(summary,group.Select(n=>n.Id));return summary;
    }

    // Realize only the visible rows, including when a group contains hundreds of entries.
    sealed class NoticeList:ListBox
    {
        protected override void PrepareContainerForItemOverride(DependencyObject element,object item){
            base.PrepareContainerForItemOverride(element,item);
            if(element is ListBoxItem entry&&item is Func<FrameworkElement> create){
                entry.Padding=new(0);entry.BorderThickness=new(0);
                entry.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                entry.Template=new ControlTemplate(typeof(ListBoxItem)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))};
                entry.Content=create();
            }
        }
    }

    FrameworkElement Stream(Notice[] items,double limit){
        var rows=new List<Func<FrameworkElement>>();
        if(prefs.Group){
            foreach(var group in items.GroupBy(n=>n.Key)){
                var batch=group.ToArray();
                if(batch.Length>1){
                    if(seenGroups.Add(group.Key))folded.Add(group.Key);
                    rows.Add(()=>GroupRow(batch));
                    if(folded.Contains(group.Key))continue;
                }
                foreach(var n in batch)rows.Add(()=>NoticeRow(n));
            }
        }else foreach(var n in items)rows.Add(()=>NoticeRow(n));
        var list=new NoticeList{Background=Brushes.Transparent,BorderThickness=new(0),Padding=new(0),ItemsSource=rows,
            MaxHeight=limit,HorizontalContentAlignment=HorizontalAlignment.Stretch};
        ScrollViewer.SetVerticalScrollBarVisibility(list,ScrollBarVisibility.Hidden);
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(list,true);
        VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
        VirtualizingPanel.SetIsVirtualizing(list,true);
        var thumb=new Thumb{Template=new ControlTemplate(typeof(Thumb)){VisualTree=RailVisual()},Background=kit.Secondary,
            Width=3,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,Opacity=.55,
            Visibility=Visibility.Collapsed};
        ScrollViewer? viewer=null;
        list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{
            if(e.OriginalSource is not ScrollViewer v)return;
            if(viewer==null&&offset>0)v.ScrollToVerticalOffset(offset);
            else if(list.IsLoaded)offset=v.VerticalOffset;
            viewer=v;
            bool show=v.ScrollableHeight>1&&v.ViewportHeight>0;
            thumb.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            if(!show)return;
            thumb.Height=Math.Max(22,v.ViewportHeight*v.ViewportHeight/v.ExtentHeight);
            thumb.Margin=new(0,(v.ViewportHeight-thumb.Height)*v.VerticalOffset/v.ScrollableHeight,0,0);
        }));
        thumb.DragDelta+=(_,e)=>{
            if(viewer is {} v&&v.ViewportHeight>thumb.Height)
                v.ScrollToVerticalOffset(v.VerticalOffset+e.VerticalChange*v.ScrollableHeight/(v.ViewportHeight-thumb.Height));
        };
        // An unattached ListBox has no themed template yet and reports zero desired height.
        double estimate=items.Sum(n=>folded.Contains(n.Key)&&prefs.Group?0:expanded.Contains(n.Id)?330:(MacMode?96:108))
            +(prefs.Group?items.GroupBy(n=>n.Key).Where(g=>g.Count()>1).Sum(g=>folded.Contains(g.Key)?(MacMode?64:74):38):0);
        var grid=new Grid{Height=Math.Min(Math.Min(420,limit),Math.Max(36,estimate)),ClipToBounds=true};
        grid.Children.Add(list);grid.Children.Add(thumb);return grid;
    }

    FrameworkElement InboxHeader(Notice[] items,bool live,StackPanel content){
        var refresh=IconButton(live?"Обновить":"Обновить сейчас","\uE72C",()=>SyncInbox(),14);
        var quiet=IconButton("Не беспокоить · Windows","\uE708",()=>SystemPage("notifications"),15);
        var clear=kit.Button("Очистить",()=>DeleteNotices(items,content),"Ghost",30);
        System.Windows.Automation.AutomationProperties.SetAutomationId(refresh,"inbox:refresh");
        System.Windows.Automation.AutomationProperties.SetAutomationId(quiet,"inbox:quiet");
        System.Windows.Automation.AutomationProperties.SetAutomationId(clear,"inbox:clear");
        var header=Stack(Row((0,kit.Label("Уведомления",MacMode?16:18,null,600)),(32,quiet),(32,refresh),
            (-1,items.Length==0?Gap(1):clear)));
        if(feedback!="")header.Children.Add(kit.Label(feedback,12,kit.Error));
        return header;
    }
    void FillInboxContent(StackPanel content,Notice[] items,string message,bool canRequest,double available,bool loading){
        content.Children.Clear();
        if(items.Length>0)content.Children.Add(Stream(items,available));
        else if(message!=""){
            content.Children.Add(kit.Label(message,13,kit.Secondary));
            content.Children.Add(Gap(7));
            content.Children.Add(canRequest?kit.Button("Разрешить доступ",()=>SyncInbox(true)):
                kit.Button("Параметры доступа Windows",()=>SystemPage("privacy-notifications")));
        }else{
            var empty=kit.Label(loading?"Чтение уведомлений…":"Нет уведомлений",13,kit.Secondary);
            empty.HorizontalAlignment=HorizontalAlignment.Center;empty.Height=46;content.Children.Add(empty);
        }
    }

    void DrawInbox(bool loading=false){
        if(MacShelf&&(editing||detail!=""))return;
        var feed=source;
        if(feed==null&&(!reviewMode||reviewNotices==null))return;
        ApplyPanelVisual();
        if(feed!=null&&inboxInitialRead)loading=true;
        Notice[] snapshot=reviewMode&&reviewNotices!=null?reviewNotices:feed!.Items;
        bool live=feed?.Live==true,canRequest=feed?.CanRequest==true;
        string message=feed?.Message??"";
        inboxScale=ScaleFactor;
        double max=SystemParameters.WorkArea.Height-45;
        if(Work(out var mi)){
            if(MacMode&&AvailableAnchorHeight() is int availablePixels)max=availablePixels/ScaleFactor-12;
            else{
                int bottom=LiveTray&&GetWindowRect(tray,out var r)?Math.Min(mi.Work.B,r.T):mi.Work.B;
                max=(bottom-mi.Work.T)/ScaleFactor-20;
            }
        }
        max=Math.Max(150,max);
        if(max<465&&prefs.Calendar)collapsed=true;
        var calendar=prefs.Calendar?CalendarView():Stack();
        var items=prefs.Newest?snapshot:snapshot.Reverse().ToArray();
        var content=inboxContent=Stack();
        var header=inboxHeaderSlot=new Border{Child=InboxHeader(items,live,content)};
        var divider=new Border{Height=1,Background=kit.Edge,Margin=new(0,6,0,6)};
        double width=Width-frame.Padding.Left-frame.Padding.Right-2;
        var body=inboxBody=Stack();inboxMaxHeight=max;inboxInnerWidth=width;
        if(prefs.Calendar&&prefs.CalendarFirst){body.Children.Add(calendar);body.Children.Add(divider);}
        body.Children.Add(header);body.Children.Add(Gap(7));body.Children.Add(content);
        if(prefs.Calendar&&!prefs.CalendarFirst){body.Children.Add(divider);body.Children.Add(calendar);}
        void Measure()=>body.Measure(new Size(width,double.PositiveInfinity));
        Measure();
        double available=MacShelf?Math.Clamp(max*.38,100,320):Math.Max(35,max-body.DesiredSize.Height-InboxInset);
        // Reserve room only in the bounded fallback. The late initial snapshot
        // never changes window size; normal ready-first openings keep natural height.
        bool waiting=loading&&feed!=null&&inboxInitialRead;
        inboxReserved=waiting;
        inboxContentLimit=waiting?Math.Min(available,220):available;
        if(waiting)content.Height=inboxContentLimit;
        FillInboxContent(content,items,message,canRequest,inboxContentLimit,loading);
        // The parent was measured above and has not been arranged yet. WPF
        // defers invalidation from its newly populated nested StackPanel.
        content.Measure(new Size(width,double.PositiveInfinity));
        double height=Math.Min(max,Math.Ceiling(body.DesiredSize.Height+content.DesiredSize.Height+InboxInset));
        if(MacShelf){
            body.Children.Add(Gap(8));body.Children.Add(macWidgetHost=new Border{Child=MacWidgetSection()});
            body.InvalidateMeasure();Measure();height=Math.Min(max,Math.Ceiling(body.DesiredSize.Height+InboxInset));
            MountMacShelf(body);
        }else frame.Child=body;
        double old=Height;Height=height;
        BeginAnimation(HeightProperty,IsVisible&&!firstFramePending&&!loading&&kit.Motion&&Math.Abs(old-height)>1?Curve(old,height,165):null);
        // No whole-list fade: AnimateEntry handles individual new or updated cards.
        if(!reviewMode&&tray==0&&IsVisible)Position();
    }
}
