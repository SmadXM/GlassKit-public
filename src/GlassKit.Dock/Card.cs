namespace GlassKit.Dock;

sealed partial class Card(AudioClient client,Action<int,Tile> command,Action<int> closed) : Surface
{
    [StructLayout(LayoutKind.Sequential)] struct Properties{
        public uint Flags;
        public Rect Destination,Source;
        public byte Opacity;
        public int Visible,ClientOnly;
    }
    [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(nint dest,nint source,out nint thumbnail);
    [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(nint thumbnail,in Properties properties);
    [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(nint thumbnail);
    [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(nint thumbnail,out Point size);
    readonly List<nint> previews=[];
    Tile tile=null!;
    bool actions,devices,showing,backgroundRunning,canLaunch;
    int offset,deviceOffset,bottom,volumeTop,generation;
    volatile bool interacting;
    AudioState? state;
    Point pin;
    volatile nint live;
    protected override int SurfaceKind=>2;
    const int Pad=14, ShelfWidth=420, ContextWidth=348;
    protected override int Width=>actions?ContextWidth:ShelfWidth;
    int ContentWidth=>Width-2*Pad;
    int SliderWidth=>Width-126;
    protected override int Height=>bottom;
    KeyboardChoice[]? Languages=>tile.Layouts;
    KeyboardSwitchOutcome? languageIssue;
    internal const int LanguageFallbackId=99;
    bool Master=>tile.App.Key==":master:";
    bool Shell=>tile.App.Key==":shell:";
    AudioLevel? Level=>Master?state?.Master:null; // The separate sound surface owns mixer controls.
    AudioTarget[] outputs=[];
    public nint InputHandle=>live;
    public bool Contains(Point p)=>live!=0&&(interacting||GetWindowRect(live,out var bounds)&&bounds.Contains(p));
    public void Open(Tile t,bool context,Point anchor,Options options,AudioState? audio,int token,nint keyboardFrom=0)=>Ui.BeginInvoke(()=>{
        generation=token;
        bool same=showing&&tile.App.Key==t.App.Key&&actions==context;
        if(!same){interacting=false;offset=deviceOffset=0;devices=false;languageIssue=null;Focus=-1;ResetWheel();ClearInteraction();}
        var foreground=GetForegroundWindow();
        // Observe HWND state on the Card STA once, before painting.
        t=t with{Windows=t.Windows.Select(w=>RefreshWindow(w,foreground)).ToArray()};
        if(same){
            var order=tile.Windows.Select((w,i)=>(w.Identity,i)).ToDictionary(x=>x.Identity,x=>x.i);
            t=t with{Windows=t.Windows.OrderBy(w=>order.GetValueOrDefault(w.Identity,int.MaxValue)).ToArray()};
        }
        bool sameWindows=same&&tile.Windows.Select(w=>w.Identity).SequenceEqual(t.Windows.Select(w=>w.Identity));
        if(same&&!sameWindows)ClearInteraction();
        bool sameBounds=sameWindows&&pin==anchor&&Config==options;
        if(sameBounds&&tile.Windows.SequenceEqual(t.Windows)){
            if(keyboardFrom!=0)EnterKeyboard(keyboardFrom);
            return;
        }
        bool renewMedia=!sameWindows||!tile.Windows.Select(w=>w.Path).SequenceEqual(t.Windows.Select(w=>w.Path));
        if(renewMedia)StopCardMedia();
        bool resolved=sameWindows&&tile.Windows.Zip(t.Windows).All(pair=>
            (pair.First.Presence==WindowPresence.Unavailable)==(pair.Second.Presence==WindowPresence.Unavailable));
        if(t.Windows.Length!=0||t.Layouts!=null||t.App.Key is ":master:" or ":shell:")backgroundRunning=false;
        else if(!same||tile.Windows.Length>0)backgroundRunning=RunningWithoutWindow(t.App);
        if(!same||t.App!=tile.App){
            canLaunch=false;
            try{if(t.Layouts==null&&t.App.Key is not (":master:" or ":shell:"))canLaunch=RepeatLaunchTarget(t.App)!=null;}
            catch(Exception e) when(e is ArgumentException or IOException or UnauthorizedAccessException or COMException){}
        }
        int previous=Height,oldFocus=Focus;
        var previousItems=Items;
        tile=t;Config=options;state=audio;actions=context;pin=anchor;showing=true;
        TrimIcons([tile]);SettingsChanged();Layout();
        NotifyControlsChanged(previousItems,oldFocus);
        if(sameBounds&&resolved&&Height==previous)Redraw();else Present();
        if(keyboardFrom!=0)EnterKeyboard(keyboardFrom);
        if(renewMedia&&!actions&&!Master&&!Shell&&Languages==null&&SpotifyTile(t))StartCardMedia();
    });
    void EnterKeyboard(nint expected){
        if(!Items.Any(i=>i.Id==Focus&&i.Enabled))
            Focus=Items.FirstOrDefault(i=>i.Enabled&&i.Id is not (30 or 31))?.Id??-1;
        Redraw(3);Redraw(12,expected);
    }
    protected override void FocusRequested()=>Redraw(12,GetForegroundWindow());
    protected override bool Shortcut(int key){
        if(!actions&&!Master&&!Shell&&Languages==null&&tile.TrayActions==null&&Dock.IsContextKey(key,GetAsyncKeyState(16)<0)){
            command(24,tile);return true;
        }
        return false;
    }
    public void Audio(AudioState? next)=>Ui.BeginInvoke(()=>{
        if(!showing)return;
        int previous=Height;
        var old=Level;
        var targets=state?.Outputs;
        state=next;
        if(!Master)return; // App shelves depend only on window/media identity, not endpoint/session volume.
        bool changedTargets=targets==null||next==null||!targets.SequenceEqual(next.Outputs);
        if(old==Level&&(old==null||!changedTargets))return;
        if(Level==null||devices&&changedTargets){ClearInteraction();interacting=false;}
        if(Level==null)devices=false;
        Layout();
        if(Height!=previous)Present();else Redraw();
    });
    internal void ReportLanguageFailure(int token,KeyboardSwitchOutcome failure)=>Ui.BeginInvoke(()=>{
        if(!showing||generation!=token||Languages==null||failure==languageIssue)return;
        var previous=Items;int oldFocus=Focus;
        languageIssue=failure;Layout();NotifyControlsChanged(previous,oldFocus);Present();
    });
    static string LanguageFailureText(KeyboardSwitchOutcome? failure)=>failure==KeyboardSwitchOutcome.Unavailable?"Окно недоступно":"Смена не подтверждена";
    void Present(){
        ReleasePreviews();
        Show(pin.X,pin.Y);
    }
    protected override int? Pointer(uint message,int data,float x,float y){
        if(message==0x806c){
            // Native host has finished positioning the visible HWND at its final DPI.
            if(showing&&Visible){live=Handle;Register();fixturePlacementObserved?.Invoke();}
            return 0;
        }
        if(message==0x201)interacting=Items.Any(c=>c.Enabled&&c.Bounds.Contains(x,y));
        if(message is 0x202 or 0x215 or 8)interacting=false;
        return null;
    }
    void ReleasePreviews(){
        foreach(var h in previews)DwmUnregisterThumbnail(h);
        previews.Clear();
    }
    void Register(){
        ReleasePreviews();
        if(!showing||actions||devices||!Visible)return;
        foreach(var ctrl in Items.Where(c=>c.Id is 20 or 21)){
            var window=tile.Windows[offset+ctrl.Id-20];
            if(!ctrl.Enabled||!Valid(window)||DwmRegisterThumbnail(Handle,window.Handle,out var h)!=0)continue;
            if(DwmQueryThumbnailSourceSize(h,out var size)!=0||size.X<=0||size.Y<=0){DwmUnregisterThumbnail(h);continue;}
            var r=ctrl.Bounds;
            double fit=Math.Min(r.W/size.X,(r.H-31)/size.Y);
            int w=(int)(size.X*fit*DpiScale),height=(int)(size.Y*fit*DpiScale);
            int x=PaddingPixels+(int)((r.X+r.W/2)*DpiScale)-w/2;
            int y=PaddingPixels+(int)((r.Y+(r.H-31)/2)*DpiScale)-height/2;
            var props=new Properties{Flags=1|4|8,Destination=new(x,y,x+w,y+height),Opacity=255,Visible=1};
            if(DwmUpdateThumbnailProperties(h,props)==0)previews.Add(h);
            else DwmUnregisterThumbnail(h);
        }
    }
    void Layout(){
        var list=new List<Control>();
        // Panel's pointer dispatcher reserves DIP [0,58) for fixed header controls.
        int y=62;
        if(tile.TrayActions is {} more){
            foreach(var item in more){
                list.Add(item with{Bounds=new(Pad,y,ContentWidth,38)});y+=43;
            }
            Items=list.ToArray();bottom=y+9;return;
        }
        if(Languages is {} layouts){
            offset=Math.Clamp(offset,0,Math.Max(0,layouts.Length-6));
            if(layouts.Length>6)Arrows(list,offset,6,layouts.Length);
            int count=Math.Min(6,layouts.Length-offset);
            for(int row=0;row<count;row++)
                list.Add(new(100+offset+row,Role.Option,layouts[offset+row].Title,LanguageRow(Width,row)));
            bottom=LanguageHeight(Width,count);
            if(languageIssue!=null){
                list.Add(new(LanguageFallbackId,Role.Button,LanguageFailureText(languageIssue)+" · Настройки языка Windows · Esc, затем Win+Пробел",new(Pad,bottom-4,ContentWidth,62)));
                bottom+=72;
            }
            Items=list.ToArray();return;
        }
        if(devices&&Level?.Preferred==null)devices=false;
        if(devices){
            var all=state!.Outputs;
            deviceOffset=Math.Clamp(deviceOffset,0,Math.Max(0,all.Length-6));
            outputs=all.Skip(deviceOffset).Take(6).ToArray();
            list.Add(new(4,Role.Button,"Назад",new(15,12,230,36)));
            if(all.Length>6)Arrows(list,deviceOffset,6,all.Length);
            for(int i=0;i<outputs.Length;i++,y+=42)
                list.Add(new(50+i,Role.Option,outputs[i].Name,new(Pad,y,ContentWidth,40)));
        }else{
            if(!actions){
                int total=tile.Windows.Length;
                offset=total<=2?0:Math.Clamp(offset,0,(total-1)/2*2);
                if(total>2)Arrows(list,offset,2,total);
                if(total==0)list.Add(new(backgroundRunning?18:11,Role.Button,Master?"Общий микшер Glass Audio":backgroundRunning?"Запустить ещё раз":"Запустить",new(Pad,y,ContentWidth,38),!backgroundRunning||canLaunch));
                int count=Math.Min(total-offset,2);
                for(int i=0;i<count;i++){
                    const int gap=8;
                    int w=count==1?ContentWidth:(ContentWidth-gap)/2;
                    int x=Pad+i*(w+gap),h=count==1?226:146;
                    var (preview,close)=PreviewControls(i,tile.Windows[offset+i],new(x,y,w,h));
                    list.Add(preview);list.Add(close);
                }
                y+=total==0?44:count==1?232:152;
                MediaControls(list,ref y);
            }
            if(Level is {} a){
                if(actions||tile.Windows.Length==0)y+=20;
                volumeTop=y;
                list.Add(new(1,Role.Toggle,"Без звука",new(14,y,36,36),true,a.Muted?1:0));
                list.Add(new(2,Role.Slider,"Громкость",new(52,y,SliderWidth,36),true,a.Level));
                list.Add(new(3,Role.Dropdown,a.Actual,new(Pad,y+38,ContentWidth,41),a.Preferred!=null));
                y+=82;
            }
            if(actions){
                void Add(int id,string name,bool enabled=true){
                    list.Add(new(id,Role.Button,name,new(Pad,y,ContentWidth,36),enabled));y+=38;
                }
                if(Shell){
                    Add(15,"Открыть Glass Hub");Add(16,"Настройки панели задач");
                    y+=8;Add(19,"Выйти из Glass Dock");
                }else if(Master)Add(11,"Общий микшер Glass Audio");
                else{
                if(tile.Windows.Length>0)Add(14,tile.Windows.Length==1?"Перейти к окну":"Выбрать окно");
                bool running=tile.Windows.Length>0||backgroundRunning;
                Add(running?18:11,running?"Запустить ещё раз":"Открыть приложение",!running||canLaunch);
                Add(10,tile.Pinned?"Открепить от Dock":"Закрепить в Dock");
                Add(12,"Настройки Glass Dock");
                if(tile.Windows.Length!=0){y+=10;Add(13,tile.Windows.Length==1?"Закрыть окно":"Запросить закрытие всех окон");}
                }
            }
        }
        // Close targets overlap only the caption strip, and take precedence.
        Items=list.OrderByDescending(c=>c.Id is 30 or 31).ToArray();
        bottom=y+10;
    }
    const int LanguageDivider=60,LanguageTop=71,LanguageRowHeight=44,LanguageGap=6;
    static Box LanguageRow(int width,int row)=>new(Pad,LanguageTop+row*(LanguageRowHeight+LanguageGap),width-2*Pad,LanguageRowHeight);
    static int LanguageHeight(int width,int rows)=>rows==0?LanguageTop+Pad:(int)LanguageRow(width,rows-1).Y+LanguageRowHeight+Pad;
    internal static bool ReviewLanguages(){
        var top=LanguageRow(ContextWidth,0);var bottom=LanguageRow(ContextWidth,1);
        var ru=System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
        var en=System.Globalization.CultureInfo.GetCultureInfo("en-US");
        return top.Y-LanguageDivider==11&&LanguageDivider-(34+15)==11&&top.X==Pad&&ContextWidth-top.X-top.W==Pad&&top.H==bottom.H&&
            bottom.Y-top.Y-top.H==LanguageGap&&LanguageHeight(ContextWidth,2)-bottom.Y-bottom.H==Pad&&
            KeyboardChoice.Capitalized("русский (Россия)",ru)=="Русский (Россия)"&&
            KeyboardChoice.Capitalized("English (United States)",en)=="English (United States)";
    }
    internal static void ReviewMoreOptics(string folder,Control[] more,int dpi){
        using var card=new Card(null!,static (_,_)=>{},static _=>{});
        card.actions=true;card.Light=false;
        card.Config=new(){Theme=Theme.Dark,Effects=Effects.Glass,Material=GlassStyle.Liquid,Motion=0,Pins=[]};
        card.Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,false,contrast:false);
        card.tile=new(new(":tray-more:","Ещё","fixture"),[],false,TrayActions:more);
        card.Layout();
        card.WriteReviewPng(Path.Combine(folder,"Native-Dock-More-1366-175.png"),dpi);
    }
    internal static void ReviewLanguageOptics(string folder){
        ReviewQuickOptics(folder);
        foreach(var theme in new[]{Theme.Light,Theme.Dark}){
            using var card=new Card(null!,static (_,_)=>{},static _=>{});
            card.actions=true;card.Light=theme==Theme.Light;
            card.Config=new(){Theme=theme,Effects=Effects.Glass,Material=GlassStyle.Liquid,Motion=0,Pins=[]};
            card.Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,card.Light,contrast:false);
            card.tile=new(new(":language:","Раскладка","fixture"),[],false,
                [new(0x0409,"English (United States)","US",false),new(0x0419,"Русский (Россия)","Русская",true)]);
            card.Layout();
            foreach(int dpi in new[]{96,144})card.WriteReviewPng(Path.Combine(folder,$"Native-Dock-Languages-Liquid-{theme}-Glass-{dpi}.png"),dpi);
            card.languageIssue=KeyboardSwitchOutcome.Unconfirmed;card.Layout();
            foreach(int dpi in new[]{96,144})card.WriteReviewPng(Path.Combine(folder,$"Native-Dock-Language-Unconfirmed-{theme}-{dpi}.png"),dpi);
        }
    }
    static string WindowStatus(WindowPresence presence)=>presence switch{
        WindowPresence.Active=>"Активно",WindowPresence.Minimized=>"Свёрнуто",
        WindowPresence.Unavailable=>"Недоступно",_=>"Открыто"
    };
    static string AppStatus(Tile selected,bool background)=>selected.Windows.Length switch{
        0=>background?"Работает без окна":selected.Pinned?"Закреплено":"Нет окна",
        1=>WindowStatus(selected.Windows[0].Presence),_=>$"Окон · {selected.Windows.Length}"
    };
    static (Control Preview,Control Close) PreviewControls(int i,WindowInfo window,Box b){
        bool live=window.Presence!=WindowPresence.Unavailable;
        return (new(20+i,Role.Button,$"{window.Title} · {WindowStatus(window.Presence)}",b,live),
            new(30+i,Role.Button,$"Закрыть окно: {window.Title}",new(b.X+b.W-34,b.Y+b.H-31,34,31),live));
    }
    static (Box Title,Box Status) HeaderBounds(int width,bool pages)
    {
        if(pages)return (new(50,10,width-162,32),new(50,35,width-145,15));
        const int titleX=50,gap=10,statusWidth=140,right=15;
        int statusX=width-statusWidth-right;
        return (new(titleX,10,statusX-titleX-gap,32),new(statusX,13,statusWidth,27));
    }
    internal static bool ReviewWindowStates(){
        WindowInfo first=new(101,20,"Первое окно","review",30,WindowStateFor(true,false,true)),
            second=new(102,20,"Второе окно","review",31,WindowStateFor(true,true,true));
        var b=new Box(14,55,192,146);
        var (p1,c1)=PreviewControls(0,first,b);
        var (p2,c2)=PreviewControls(1,second,b with{X=214});
        var (lost,dismiss)=PreviewControls(0,first with{Presence=WindowStateFor(false,false,true)},b);
        var app=new Tile(new("fixture","Приложение","fixture"),[first,second],true);
        bool headerGap=new[]{ContextWidth,ShelfWidth}.All(width=>{
            var (title,status)=HeaderBounds(width,false);
            float gap=status.X-title.X-title.W;
            return title.W>0&&gap is >=8 and <=10&&status.X+status.W<=width-14;
        });
        return headerGap&&p1.Name=="Первое окно · Активно"&&p2.Name=="Второе окно · Свёрнуто"&&
            p1.Id==20&&p2.Id==21&&c1.Id==30&&c2.Id==31&&p1.Bounds==b&&
            c1.Bounds==new Box(172,170,34,31)&&c2.Bounds==new Box(372,170,34,31)&&
            p1.Enabled&&p2.Enabled&&c1.Enabled&&c2.Enabled&&!lost.Enabled&&!dismiss.Enabled&&lost.Name.EndsWith("Недоступно",StringComparison.Ordinal)&&
            WindowStateFor(true,false,false)==WindowPresence.Open&&AppStatus(app,false)=="Окон · 2"&&
            AppStatus(app with{Windows=[]},true)=="Работает без окна"&&AppStatus(app with{Windows=[]},false)=="Закреплено"&&
            MatchesWindow(first,30,20,true)&&!MatchesWindow(first,30,21,true)&&!MatchesWindow(first,31,20,true)&&
            !MatchesWindow(first,0,20,true)&&!MatchesWindow(first,30,20,false)&&
            PlanSwitch(false,true,true)==WinSwitch.None&&PlanSwitch(true,true,false)==WinSwitch.Restore&&
            PlanSwitch(true,false,false)==WinSwitch.Activate&&PlanSwitch(true,false,true)==WinSwitch.Minimize;
    }
    void Arrows(List<Control> list,int first,int page,int total){
        list.Add(new(7,Role.Button,"Назад",new(Width-90,12,34,32),first>0));
        list.Add(new(8,Role.Button,"Далее",new(Width-52,12,34,32),first+page<total));
    }
    protected override void Paint(ref Canvas c){
        if(tile.TrayActions!=null){
            c.Label("Ещё",new(22,8,232,28),Ink,Font.Title);
            c.Label("Действия панели GlassKit",new(22,33,278,15),Sub);
            c.Add(Shape.Fill,new(Pad,50,ContentWidth,1),.5f,Sub,.24f);
            foreach(var item in Items){
                var b=item.Bounds;
                if(Hover==item.Id)c.Add(Shape.Fill,b,8,Accent,.12f);
                if(Focus==item.Id)c.Add(Shape.Outline,b,8,Accent,.85f);
                c.Label(item.Name,new(b.X+12,b.Y,b.W-24,b.H),Ink,Font.Device);
            }
            return;
        }
        if(Languages is {} layouts){
            c.Label("Раскладка клавиатуры",new(22,9,228,28),Ink,Font.Title);
            c.Label("Способ ввода Windows",new(22,34,217,15),Sub);
            c.Add(Shape.Fill,new(Pad,LanguageDivider,ContentWidth,1),.5f,Sub,.24f);
            foreach(var item in Items){
                var b=item.Bounds;
                if(item.Id==LanguageFallbackId){
                    if(Hover==item.Id)c.Add(Shape.Fill,b,8,Accent,.12f);
                    if(Focus==item.Id)c.Add(Shape.Outline,b,8,Accent,.85f);
                    c.Label(LanguageFailureText(languageIssue),new(b.X+10,b.Y+3,b.W-20,19),Ink,Font.Device);
                    c.Label("Настройки языка Windows ↗",new(b.X+10,b.Y+23,b.W-20,19),Accent,Font.Device);
                    c.Label("Esc, затем Win+Пробел",new(b.X+10,b.Y+43,b.W-20,15),Sub);
                    continue;
                }
                if(item.Id<100){c.Label(item.Id==7?"‹":"›",new(b.X+11,b.Y,20,b.H),item.Enabled?Ink:Sub,Font.Title);continue;}
                var entry=layouts[item.Id-100];
                bool selected=entry.Active||Hover==item.Id;
                if(selected)c.Add(Shape.Fill,b,9,Accent,entry.Active?.17f:.12f);
                if(Focus==item.Id)c.Add(Shape.Outline,b,10,Accent,.8f);
                float middle=b.Y+b.H*.5f,check=b.X+b.W-23;
                c.Add(Shape.Fill,new(b.X+8,middle-12.5f,38,25),7,Inset,.105f);
                c.Label(KeyboardChoice.Code(entry.Layout),new(b.X+14,middle-12.5f,28,25),entry.Active?Accent:Sub,Font.Device);
                c.Label(entry.Title,new(b.X+56,middle-19,b.W-94,21),Ink,Font.Device);
                c.Label(entry.Detail,new(b.X+56,middle+2,b.W-94,17),Sub);
                if(entry.Active){c.Line(check-7,middle,check-2,middle+5,Accent,2);c.Line(check-2,middle+5,check+7,middle-6,Accent,2);}
            }
            return;
        }
        if(devices){
            c.Label("‹",new(20,12,21,32),Ink,Font.Title);
            c.Label("Выбор выхода",new(46,8,198,28),Ink,Font.Title);
            c.Label("Доступные устройства",new(46,33,198,15),Sub);
        }
        else{
            DrawIcon(ref c,tile,new(16,14,25,25));
            bool pages=!actions&&tile.Windows.Length>2;
            var (titleBounds,statusBounds)=HeaderBounds(Width,pages);
            c.Label(tile.App.Name,titleBounds,Ink,Font.Title);
            string status=Shell?"Панель задач":Master?(Level?.Muted==true?"Без звука":"Общая громкость"):AppStatus(tile,backgroundRunning);
            c.Label(status,statusBounds,Sub);
            if(!actions){
                foreach(var item in Items){
                    if(item.Id is not (20 or 21))continue;
                    var box=item.Bounds;
                    var window=tile.Windows[offset+item.Id-20];
                    // Keep the real DWM thumbnail, original geometry, and Close target.
                    // The same 31-DIP strip now has an independent caption/state line.
                    float caption=box.Y+box.H-31;
                    c.Add(Shape.Fill,new(box.X,box.Y,box.W,box.H-31),9,Inset,.17f);
                    DrawIcon(ref c,tile,new(box.X+box.W/2-16,box.Y+(box.H-31)/2-16,32,32));
                    c.Label(window.Title,new(box.X+3,caption+1,box.W-41,15),item.Enabled?Ink:Sub,Font.Device);
                    float x=box.X+6,y=caption+23;
                    if(window.Presence==WindowPresence.Active)Dot(ref c,x,y,2,Accent);
                    if(window.Presence==WindowPresence.Minimized)c.Line(x-2,y,x+2,y,Sub,1.3f);
                    c.Label(WindowStatus(window.Presence),new(box.X+13,caption+16,box.W-51,15),Sub);
                }
            }
            if(Level is {} a){
                int y=volumeTop;
                if(actions||tile.Windows.Length==0)c.Label("Звук",new(15,y-20,175,20),Ink,Font.Device);
                if(Hover==1||a.Muted)c.Add(Shape.Fill,new(16,y+3,31,30),8,Accent,.15f);
                c.Line(23,y+15,28,y+15,Ink);c.Line(23,y+21,28,y+21,Ink);c.Line(23,y+15,23,y+21,Ink);
                c.Line(28,y+15,33,y+11,Ink);c.Line(28,y+21,33,y+25,Ink);c.Line(33,y+11,33,y+25,Ink);
                if(a.Muted){c.Line(37,y+16,42,y+21,Ink);c.Line(42,y+16,37,y+21,Ink);}
                else for(int i=0;i<2;i++){
                    c.Line(36+i*3,y+15-i,38+i*3,y+18,Ink);
                    c.Line(38+i*3,y+18,36+i*3,y+21+i,Ink);
                }
                // Same 8 DIP inset as the native input/range mapping.
                const float start=60;
                float end=start+SliderWidth-16;
                float x=start+(end-start)*Math.Clamp(a.Level,0,100)/100f;
                c.Add(Shape.Fill,new(start-5,y+13,end-start+10,10),5,Inset,.27f);
                if(a.Level>0)c.Add(Shape.Fill,new(start-5,y+13,x-start+10,10),5,Accent,a.Muted?.42f:.85f);
                Dot(ref c,x,y+18,Hover==2?6.5f:5.7f,Ink,.96f);
                c.Label(a.Level+"%",new(Width-65,y,50,36),a.Muted?Sub:Ink,Font.Value);
                c.Add(Shape.Outline,new(24,y+50,16,11),2,Sub);c.Line(28,y+64,37,y+64,Sub);
                c.Label(a.Actual,new(52,y+37,Width-102,23),Ink,Font.Device);
                var preferred=state!.Outputs.FirstOrDefault(o=>o.Id==a.Preferred)?.Name;
                string detail=Master?"Выбрать выход в Windows":a.Preferred==null?"Смена выхода недоступна":"Выбран · "+(preferred??"Недоступен");
                c.Label(detail,new(52,y+59,Width-102,16),Sub);
                if(a.Preferred!=null){
                    c.Line(Width-36,y+54,Width-31,y+58,Sub);
                    c.Line(Width-31,y+58,Width-26,y+54,Sub);
                }
            }
        }
        if(actions||devices)c.Add(Shape.Fill,new(Pad,50,ContentWidth,1),.5f,Sub,.25f);
        foreach(var item in Items){
            var b=item.Bounds;
            if(item.Id is >=40 and <=42){PaintMedia(ref c,item);continue;}
            if(item.Id==Hover&&item.Role!=Role.Slider&&item.Id is not (20 or 21))
                c.Add(Shape.Fill,b,9,Accent,Pressed==Hover?.22f:.13f);
            if(item.Id>=50){
                bool selected=outputs[item.Id-50].Id==Level?.Preferred;
                if(selected)c.Add(Shape.Fill,b,9,Accent,.16f);
                c.Add(Shape.Outline,new(25,b.Y+14,13,9),2,selected?Accent:Sub);
                c.Line(28,b.Y+26,35,b.Y+26,selected?Accent:Sub);
                c.Label(item.Name,new(47,b.Y,Width-102,b.H),Ink,Font.Device);
                if(selected){
                    c.Line(Width-46,b.Y+21,Width-41,b.Y+26,Accent,1.8f);
                    c.Line(Width-41,b.Y+26,Width-32,b.Y+16,Accent,1.8f);
                }
            }
            if(item.Id is 30 or 31 or 7 or 8)c.Label(item.Id switch{7=>"‹",8=>"›",_=>"×"},new(b.X+10,b.Y,b.W-10,b.H),item.Enabled?Ink:Sub,Font.Title);
            if(item.Id is >=10 and <20){
                uint color=!item.Enabled?Sub:item.Id==13?(Light?0x9b3440u:0xffb5abu):Ink;
                if(item.Id==13)c.Add(Shape.Fill,new(24,b.Y-6,ContentWidth-20,1),.5f,Sub,.22f);
                float x=b.X+19,y=b.Y+18;
                uint symbol=item.Id==13||!item.Enabled?color:Accent;
                if(item.Id==13){
                    c.Line(x-5,y-5,x+5,y+5,symbol);c.Line(x+5,y-5,x-5,y+5,symbol);
                }else if(item.Id==12){
                    for(int j=-1;j<=1;j++){
                        c.Line(x-7,y+j*5,x+7,y+j*5,symbol);
                        Dot(ref c,x+(j==0?3:-3),y+j*5,2,symbol);
                    }
                }else if(item.Id==10){
                    c.Add(Shape.Outline,new(x-5,y-7,10,9),2,symbol);
                    c.Line(x,y+2,x,y+7,symbol);
                    if(tile.Pinned)c.Line(x-7,y+6,x+7,y-7,symbol);
                }else{
                    c.Add(Shape.Outline,new(x-7,y-5,14,11),2,symbol);
                    c.Line(x-6,y-2,x+6,y-2,symbol);
                }
                c.Label(item.Name,new(b.X+36,b.Y,b.W-47,b.H),color,Font.Device);
            }
            if(item.Id==Focus)c.Add(Shape.Outline,b,9,Accent,.8f);
        }
    }
    protected override bool Scroll(int steps){
        if(steps==0||tile.TrayActions!=null)return false;
        int id=steps>0?7:8;
        for(int step=0;step<Math.Abs(steps)&&Items.Any(x=>x.Id==id&&x.Enabled);step++)Activate(id);
        return true;
    }
    protected override void Change(int id,int value){
        if(id==2&&Master&&Level is {} a)client.Send(new(a.Path,"volume",value,a.Preferred));
    }
    protected override bool Dismiss(){
        if(!devices)return false;
        devices=false;Layout();Present();return true;
    }
    protected override void Activate(int id){
        if(tile.TrayActions!=null){command(id,tile);Redraw(2);return;}
        if(id==LanguageFallbackId&&Languages!=null&&languageIssue!=null){command(id,tile);return;}
        // Legacy app mixer/quick-mute IDs must not fall through to window commands or the audio pipe.
        if(id is 44 or 45||!Master&&(id is 1 or 2 or 3 or 4 or >=50 and <100))return;
        if(id is >=40 and <=43){ActivateMedia(id);return;}
        if(id>=100&&Languages!=null){command(id,tile);return;}
        if(id==1&&Level is {} level){client.Send(new(level.Path,"mute",level.Muted?0:1,Master?level.Preferred:null));return;}
        if(Master&&id==3){Redraw(2);ShellKeys.Settings("sound");return;}
        if(Master&&id==11){Redraw(2);client.Send(new(":master:","mixer"));return;}
        if(id==3){devices=true;deviceOffset=0;}
        else if(id==4)devices=false;
        else if(id==7||id==8){
            int dir=id==7?-1:1;
            if(devices)deviceOffset+=dir;else offset+=dir*(Languages!=null?6:2);
        }
        else if(id>=50&&Level is {} a){client.Send(new(a.Path,"output",Output:outputs[id-50].Id));devices=false;}
        else if(id==14&&tile.Windows.Length>1){command(14,tile);return;}
        else{
            if(id is 30 or 31){Close(tile.Windows[offset+id-30]);return;}
            else if(id is 20 or 21 or 14)Switch(tile.Windows[id==14?0:offset+id-20]);
            else command(id,tile);
            Redraw(2);return;
        }
        ClearInteraction();Layout();Present();
    }
    protected override void Hidden(){showing=false;StopCardMedia();live=0;interacting=false;devices=false;ReleasePreviews();closed(generation);}
    [DllImport("user32")] static extern nint SendMessageW(nint hwnd,uint message,nint w,nint l);
    public void DismissCard()=>Ui.BeginInvoke(()=>{
        // Close on the owning STA before a queued Open can publish its new generation.
        if(Visible)SendMessageW(Handle,0x10,0,0);
        else if(showing)Redraw(2);
    });
    public void Quit()=>Ui.BeginInvoke(()=>PostQuitMessage(0));
    public override void Dispose(){StopCardMedia();ReleasePreviews();base.Dispose();}
}
