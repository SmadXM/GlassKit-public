using GlassKit.Core;
using GlassKit.Rendering.Interop;
using Microsoft.Win32;

namespace GlassKit.Audio;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["--review-optical",var optics])return Mixer.ReviewOptics(optics);
        if(args is ["--review-geometry",var folder])return Mixer.ReviewGeometry(folder);
        using var singleton = new Mutex(true, @"Local\GlassKit.Audio.1", out bool first);
        if (!first) { Windows.PostMessage(Windows.FindWindowEx(0, 0, "GlassKit.Audio.Tray.1", "Glass Audio · Tray"), 0x8005, 0, 0); return 0; }
        using var tray = new Tray();
        Mixer? panel = null;
        DockLink? link=null;
        using var engine = new Engine(s => tray.Post(() => {panel?.Update(s);link?.Publish(s);}));
        using var dock=new DockLink(engine,()=>tray.Post(()=>{Windows.GetCursorPos(out var pt);panel?.Open(null,pt);}));
        link=dock;
        using var mixer = new Mixer(engine, tray);
        panel = mixer;
        var local=mixer.Options;
        void Sync(){
            var look=SharedLook.Load();
            var effective=look.Audio?local with{Theme=look.Theme,Effects=look.Effects,Motion=look.Motion}:local;
            mixer.Configure(effective with{Material=look.Material});
        }
        Sync();
        if (args.Contains("--verify-renderer"))
            mixer.Configure(mixer.Options with { Theme = args.Contains("--light") ? Theme.Light : Theme.Dark });
        if(args.Contains("--verify-jump"))mixer.Configure(mixer.Options with {Context=true,Separate=true,Hover=true,Modifier=17,Wheel=true,Feedback=true});
        using var input = new TaskbarInput((hit, delta) => tray.Post(() => mixer.Gesture(hit, delta)), mixer.PointerDown, mixer.PairedWindow) { Modifier = mixer.Options.Modifier, Settings=mixer.Options };
        if (!input.Installed) tray.Notice("Жесты недоступны. Откройте микшер через трей.");
        using var settings = new Settings();
        tray.Command = (id, pt) =>
        {
            switch (id)
            {
                case 1: mixer.Open(null, pt); break;
                case 2: tray.Post(() => settings.Show(local, p => tray.Post(() => { local=p;input.Configure(p); dock.Configure(p); Sync(); }))); break;
                case 3:
                    input.Paused = tray.Paused = !tray.Paused;
                    if(tray.Paused)mixer.CloseGesture();
                    tray.Status(tray.Paused ? "Glass Audio · жесты приостановлены" : "Glass Audio"); break;
                case 4: tray.Quit(); break;
                case 5: engine.Refresh(); break;
                case 6: mixer.DockToggle(pt);break;
            }
        };
        using var control=new ModuleControl("Audio",tray.Post,r=>{
            if(r.Command=="settings")tray.Command?.Invoke(2,default);
            if(r.Command=="appearance")Sync();
            return (null,mixer.Options.Theme,mixer.Options.Effects);
        },tray.Quit);
        if(args is ["--dock-mixer",var x,var y]&&int.TryParse(x,out int left)&&int.TryParse(y,out int top))
            tray.Post(()=>mixer.DockToggle(new(left,top)));
        if (args.Contains("--mixer")) tray.Post(() => { Windows.GetCursorPos(out var pt); mixer.Open(null, pt); });
        return mixer.Run(test: args.Contains("--verify-renderer"), hidden: true, hosted: true);
    }
}

sealed class Mixer(Engine engine, Tray tray, Preferences? fixtureOptions = null) : Panel, IDisposable
{
    readonly int owner = Windows.GetCurrentThreadId();
    readonly Dictionary<string, (nint Handle,uint Serial)> icons = new(StringComparer.OrdinalIgnoreCase);
    public Preferences Options { get; private set; } = fixtureOptions ?? Preferences.Load();
    uint serial;
    static readonly string[] Percent=Enumerable.Range(0,101).Select(x=>x+"%").ToArray();
    Snapshot? arranged;
    int arrangedOffset;
    bool mixerLayout;
    long started;
    float shift;
    Mix? departing;
    Output? departingDevice;
    protected override float ListTranslation=>shift;
    [DllImport("user32")] static extern bool SystemParametersInfoW(uint action,uint param,out int enabled,uint flags);
    bool CanMove=>Options.Motion&&Options.Effects!=Effects.Eco&&SystemParametersInfoW(0x1042,0,out int enabled,0)&&enabled!=0;
    void StopScroll(){
        if(shift!=0)AnimateList(false);
        shift=0;departing=null;departingDevice=null;
    }
    protected override bool AnimationFrame(){
        float remaining=1-(Environment.TickCount64-started)/150f;
        if(remaining<=0||shift==0){StopScroll();return false;}
        shift=Math.Sign(shift)*(menu?44:58)*remaining*remaining*remaining;
        return true;
    }
    Snapshot state = Snapshot.Empty;
    string? key, wheelKey;
    int generation, offset, remainder;
    bool menu, expanded;
    volatile bool visible;
    nint paired;
    Surface origin=Surface.Hidden;
    Surface Mode => menu ? Surface.Devices : expanded ? Surface.Expanded : origin;
    System.Threading.Timer? watch;
    Point iconPoint, lastAnchor;
    Rect preview;
    long outside, feedbackUntil;
    bool PreviewAnchor(out Point anchor)
    {
        anchor=iconPoint;
        if(Preview.Find(iconPoint,out var bounds)==0){
            if(Windows.GetWindowRect(Windows.TaskbarAt(iconPoint),out var bar))anchor=new(iconPoint.X,bar.Top);
            return false;
        }
        preview=bounds;
        anchor=new((bounds.Left+bounds.Right)/2,bounds.Top);
        return true;
    }
    void Arm(int ms=60)
    {
        watch??=new System.Threading.Timer(_=>tray.Post(Track));
        watch.Change(ms,Timeout.Infinite);
    }
    static nint Pack(Point p)=>(nint)(((long)p.Y<<32)|(uint)p.X);
    public void CloseGesture(){if(visible&&key!=null)Send(2);}
    void Track()
    {
        if(!visible||origin is Surface.Hidden or Surface.Context)return;
        long now=Environment.TickCount64;
        if(Mode==Surface.Feedback&&now>=feedbackUntil){Send(2);return;}
        if(!Windows.GetCursorPos(out var pt)||!Windows.GetWindowRect(Handle,out var panel))return;
        if(Pressed>=0){outside=0;Arm(120);return;}
        bool found=PreviewAnchor(out var at);
        if(found&&at!=lastAnchor){lastAnchor=at; Send(7,Pack(at));}
        if(menu){outside=0;Arm(120);return;}
        if(origin==Surface.Hover){
            // Preserve a crossing corridor even if Explorer retracts its thumbnail.
            bool inside=pt.X>=panel.Left&&pt.X<panel.Right&&pt.Y>=panel.Top&&pt.Y<panel.Bottom;
            bool corridor=pt.Y>=panel.Bottom-48&&pt.Y<=preview.Bottom+8&&
                pt.X>=Math.Min(panel.Left,preview.Left)&&pt.X<Math.Max(panel.Right,preview.Right);
            bool button=Math.Abs(pt.X-iconPoint.X)<24&&Math.Abs(pt.Y-iconPoint.Y)<31;
            if(inside||corridor||button)outside=0;
            else if(outside==0)outside=now;
            else if(now-outside>=180){Send(2);return;}
        }
        if(origin==Surface.Standalone && Windows.TaskbarAt(pt)==0 && !found)return;
        Arm();
    }
    protected override bool ExternalCapture=>paired!=0;
    public nint PairedWindow()=>visible && Volatile.Read(ref paired)!=0?Handle:0;
    long trayClick;
    public void DockToggle(Point anchor){
        if(visible||Environment.TickCount64-Volatile.Read(ref trayClick)<450){
            Volatile.Write(ref trayClick,0);Send(2);return;
        }
        Open(null,anchor);
    }
    [DllImport("user32",CharSet=CharSet.Unicode)] static extern nint GetPropW(nint h,string name);
    public void PointerDown(Point point)
    {
        if (!visible) return;
        var dock=Windows.FindWindowEx(0,0,"GlassKit.Dock.Tray",null);
        nint hit=Windows.WindowFromPoint(point),top=Windows.FindWindowEx(0,0,null!,MacShellIdentity.Title);
        if((dock!=0&&hit==dock)||(top!=0&&hit==top&&GetPropW(top,MacShellIdentity.Sentinel)==1))
            Volatile.Write(ref trayClick,Environment.TickCount64);
        int token = Volatile.Read(ref generation);
        tray.Post(() =>
        {
            if (!visible || !Valid(token)) return;
            nint panel = Windows.FindWindowEx(0, 0, "GlassKit023", "Glass Audio");
            if(origin==Surface.Hover && Windows.TaskbarAt(point)!=0 && !menu &&
                Math.Abs(point.X-iconPoint.X)<24 && Math.Abs(point.Y-iconPoint.Y)<31)return;
            if (panel != 0 && Windows.GetAncestor(Windows.WindowFromPoint(point), 2) != panel) Send(2);
        });
    }
    Control[] controls = [];
    Mix[] rows = [];
    Output[] choices = [];
    Mix? Current => state.Find(key);
    const int Page = 5;
    const int ListTop = 72, RowHeight = 42, VolumeTop = 81, OutputTop = 123, ChannelTop = 260;
    const int InspectorWidth=404, NameWidth=173, TrackX=189, TrackWidth=135, PercentX=326, MuteX=356;
    bool Inspector=>key==null&&origin!=Surface.Feedback;
    int channelOffset;
    int ChannelCount=>Math.Min(3,Current?.Channels.Length??0);
    Channel ChannelAt(int id)=>Current!.Channels[channelOffset+(id-100)/2];
    protected override Control[] Controls => controls;
    protected override int Width=>Inspector?InspectorWidth:base.Width;
    protected override int Height => origin==Surface.Feedback ? 76 : key == null
        ? ListTop + Math.Max(1, rows.Length) * RowHeight + 10
        : menu ? 84 + choices.Length * 44 : expanded ? ChannelTop + 12 + ChannelCount * 48 : 178;
    protected override int RenderingOptions => (Options.Effects == Effects.Eco ? 1 : 0) | (Options.Motion ? 0 : 2) | (Options.Effects == Effects.Glass ? 0 : 4) | ((int)Options.Material << 3);
    protected override void SettingsChanged() => Light = Options.Theme == Theme.Light || Options.Theme == Theme.System && Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1;
    void Send(int action, nint data = 0) => Windows.PostThreadMessage(owner, 0x8032, action, data);
    public void Configure(Preferences p)
    {
        Options = p; arranged=null; SettingsChanged(); Reset(); Layout(); if (visible) Send(4);
    }
    public void Gesture(Hit hit, int delta)
    {
        if (tray.Paused || Options.Excludes(hit.Path) || hit.StillCurrent?.Invoke()==false || menu || Pressed>=0) return;
        if (state.Find(hit.Path)==null) {
            if(hit.Kind!=Surface.Hover)engine.Refresh();
            if(origin==Surface.Hover)Send(2);
            return;
        }
        if (delta == 0) {
            if(hit.Kind==Surface.Context){
                if(Options.UseContext && Resolver.GetForegroundWindow()==hit.Menu)Open(hit.Path,hit.Anchor,hit.Menu,Surface.Context);
            }else if(hit.Kind==Surface.Hover){
                if(visible && origin==Surface.Standalone && key==hit.Path)Arm();
                else if(Options.Hover&&(!visible||origin==Surface.Hover&&key!=hit.Path))Open(hit.Path,hit.Anchor,0,Surface.Hover);
            }else if(Options.UseSeparate)Open(hit.Path,hit.Anchor);
            return;
        }
        if(!Options.Wheel)return;
        if (wheelKey != hit.Path) { wheelKey = hit.Path; remainder = 0; }
        remainder += delta;
        int steps = remainder / 120; remainder %= 120;
        if(steps==0)return;
        engine.Apply(hit.Path, () => !tray.Paused && hit.StillCurrent?.Invoke()!=false, delta: steps * Options.Step);
        if(Options.Feedback&&(!visible||origin==Surface.Feedback||key!=null&&key!=hit.Path&&origin==Surface.Hover)){
            feedbackUntil=Environment.TickCount64+1000;
            if(!visible||key!=hit.Path)Open(hit.Path,hit.Anchor,0,Surface.Feedback);
        }
    }
    void Reset() { StopScroll(); Interlocked.Increment(ref generation); ClearInteraction(); Focus = -1; menu = expanded = false; offset = channelOffset = 0; }
    public void Open(string? path, Point anchor,nint jumpMenu=0,Surface kind=Surface.Standalone)
    {
        watch?.Change(Timeout.Infinite,Timeout.Infinite);
        iconPoint=anchor;outside=0;preview=default;
        if(path!=null&&jumpMenu==0){
            bool found=PreviewAnchor(out anchor);
            // Explorer may suppress the preview. Keep the same HWND and follow it if it arrives later.
            if(!found&&kind==Surface.Hover)
                preview=new Rect{Left=anchor.X-24,Right=anchor.X+24,Top=anchor.Y,Bottom=iconPoint.Y};
            Arm();
        }
        origin=kind;lastAnchor=anchor;
        Reset(); Volatile.Write(ref paired,jumpMenu);key = path; visible = true; SettingsChanged(); Layout();
        if(jumpMenu!=0)Send(5,jumpMenu);
        else Send(kind is Surface.Hover or Surface.Feedback?6:1,Pack(anchor));
        if (path != null) engine.ReadLevels();
    }
    protected override void Hidden() { visible = false; origin=Surface.Hidden;watch?.Change(Timeout.Infinite,Timeout.Infinite); Volatile.Write(ref paired,0); Reset(); key = null; }
    public void Update(Snapshot next)
    {
        if (next.Error != "" && next.Error != state.Error) tray.Notice(next.Error);
        bool changed = !next.Apps.Select(x => x.Path).SequenceEqual(state.Apps.Select(x => x.Path)) ||
            !next.Outputs.Select(x => x.Id).SequenceEqual(state.Outputs.Select(x => x.Id));
        if(expanded && Current is {} previous && next.Find(key) is {} incoming &&
           !previous.Channels.Select(x=>x.Id).SequenceEqual(incoming.Channels.Select(x=>x.Id))){
            ClearInteraction();Focus=-1;channelOffset=0;Interlocked.Increment(ref generation);
        }
        if(changed)StopScroll();state = next;
        foreach (var k in icons.Keys.Where(p => state.Find(p) == null).ToArray()) { Release(icons[k].Handle); icons.Remove(k); }
        if (!visible) return;
        if (key != null && Current == null) { Reset(); Send(2); return; }
        if (changed) { ClearInteraction(); Focus = -1; if (menu && Current?.Preference == null) menu = false; }
        Layout(); Send(3);
    }
    static void Release(nint icon) { if (icon > 1) Windows.DestroyIcon(icon); }
    public void Dispose() { watch?.Dispose(); foreach (var icon in icons.Values) Release(icon.Handle); }
    void Icon(ref Canvas c,Mix a,Box box){
        if(!icons.TryGetValue(a.Path,out var entry)){
            var h=Windows.ExtractIcon(0,a.Path==Engine.SystemKey?Path.Combine(Environment.SystemDirectory,"SndVol.exe"):a.Path,0);
            icons[a.Path]=entry=(h,++serial);
        }
        c.Icon(entry.Handle>1?entry.Handle:Windows.LoadIcon(0,32512),box,entry.Serial);
    }
    void Layout()
    {
        if(origin==Surface.Feedback){mixerLayout=false;controls=[];return;}
        if(key==null&&mixerLayout&&ReferenceEquals(arranged,state)&&arrangedOffset==offset)return;
        mixerLayout=key==null;arranged=state;
        var list=new List<Control>(18);
        if (key == null)
        {
            var apps = state.Apps.Where(a => !Options.Excludes(a.Path)).OrderByDescending(a => a.Playing).ToArray();
            offset = Math.Clamp(offset, 0, Math.Max(0, apps.Length - Page));
            arrangedOffset=offset;
            var next = apps.Skip(offset).Take(Page).ToArray();
            if (!rows.Select(x => x.Path).SequenceEqual(next.Select(x => x.Path))) { ClearInteraction(); Focus = -1; }
            rows = next;
            list.Add(new(7, Role.Button, "Настройки", new(Width-54, 12, 39, 34)));
            for (int i = 0; i < rows.Length; i++)
            {
                int y=ListTop+i*RowHeight,id=20+i*3;
                float yy=y+2;
                var a=rows[i];
                list.Add(new(id,Role.Button,a.Name,new(13,yy,NameWidth,38)));
                list.Add(new(id+1,Role.Slider,"Громкость · "+a.Name,InspectorTrack(yy),true,a.Level));
                list.Add(new(id+2,Role.Toggle,"Без звука · "+a.Name,new(MuteX,yy,34,38),true,a.Muted?1:0));
            }
            Pages(list, apps.Length);
        }
        else if (Current is { } a)
        {
            if (menu)
            {
                var all = state.Outputs.Prepend(new Output("", "По умолчанию", 0)).ToArray();
                offset = Math.Clamp(offset, 0, Math.Max(0, all.Length - Page));
                choices = all.Skip(offset).Take(Page).ToArray();
                list.Add(new(5, Role.Dropdown, "Назад", new(16, 14, 156, 34), true, 1));
                for (int i = 0; i < choices.Length; i++) list.Add(new(50 + i, Role.Option, choices[i].Name, new(16, 60 + i * 44, 300, 44)));
                Pages(list, all.Length);
            }
            else
            {
                list.Add(new(0, Role.Button, "Все приложения", new(16, 18, 34, 34)));
                list.Add(new(1, Role.Toggle, "Без звука", new(251, 19, 32, 32), true, a.Muted ? 1 : 0));
                list.Add(new(2, Role.Button, expanded ? "Свернуть" : "Подробнее", new(284, 19, 32, 32)));
                list.Add(new(3, Role.IconButton, "Звук", new(11, VolumeTop, 32, 32)));
                list.Add(new(4, Role.Slider, "Громкость", new(47, VolumeTop, 216, 32), true, a.Level));
                list.Add(new(5, Role.Dropdown, Actual(a), new(16, OutputTop, 300, 40), a.Preference != null));
                if(expanded){
                    channelOffset=Math.Clamp(channelOffset,0,Math.Max(0,a.Channels.Length-3));
                    for(int i=0;i<ChannelCount;i++){
                        var stream=a.Channels[channelOffset+i];
                        int id=100+2*i,y=ChannelTop+i*48;
                        string title=$"Сессия {channelOffset+i+1} · PID {stream.Pid}";
                        list.Add(new(id,Role.Slider,title,new(14,y+16,248,28),true,stream.Level));
                        list.Add(new(id+1,Role.Toggle,"Без звука · "+title,new(276,y+4,38,34),true,stream.Muted?1:0));
                    }
                }
            }
        }
        controls = list.ToArray();
    }
    static Box InspectorTrack(float row)=>new(TrackX,row,TrackWidth,38);
    static float VolumeThumb(Box hit,int value)=>hit.X+8+(hit.W-16)*Math.Clamp(value,0,100)/100f;
    internal static int ReviewOptics(string folder){
        Directory.CreateDirectory(folder);
        Mix[] samples=[
            new("review-player","Музыка",62,false,true,2,["headphones"],"headphones",false){
                Channels=[new("left",501,62,false),new("right",502,45,true)]},
            new("review-web","Браузер",38,false,true,1,["speakers"],"speakers",false),
            new("review-chat","Чат",21,true,false,1,["headphones"],null,false)
        ];
        Output[] outputs=[new("headphones","Наушники (Тестовый выход)",3),new("speakers","Динамики",1)];
        int count=0;
        void Export(GlassStyle material,Theme theme,Effects effects,int dpi=96,bool expandedView=false){
            // FixtureOptions prevents profile reads; no Tray/Core Audio object
            // exists. Paint uses stock icon resources and a synthetic snapshot.
            using var mixer=new Mixer(null!,null!,new(){Theme=theme,Material=material,Effects=effects,Motion=false});
            mixer.Light=theme==Theme.Light;
            mixer.state=new(samples,outputs,"headphones","");mixer.rows=samples;
            foreach(var sample in samples)mixer.icons[sample.Path]=(1,++mixer.serial);
            string tag=$"{material}-{theme}-{effects}-{dpi}";
            mixer.WriteReviewPng(Path.Combine(folder,$"Native-Audio-Mixer-{tag}.png"),dpi);count++;
            if(expandedView){
                mixer.key=samples[0].Path;mixer.expanded=true;
                mixer.WriteReviewPng(Path.Combine(folder,$"Native-Audio-Expanded-{tag}.png"),dpi);count++;
            }
        }
        foreach(var material in Enum.GetValues<GlassStyle>()){
            Export(material,Theme.Light,Effects.Glass,expandedView:material==GlassStyle.Liquid);
            Export(material,Theme.Dark,Effects.Glass,expandedView:material==GlassStyle.Liquid);
        }
        Export(GlassStyle.Liquid,Theme.Dark,Effects.Balanced,144);
        Export(GlassStyle.Liquid,Theme.Light,Effects.Eco);
        Console.WriteLine($"{count} production Mixer.Paint PNG layers; synthetic data, no desktop backdrop.");
        return 0;
    }
    // Before tray, mutex, audio devices and persistent preferences.
    internal static int ReviewGeometry(string folder){
        var box=InspectorTrack(ListTop+2);
        int[] values=[0,25,50,75,100];
        bool alignment=values.All(n=>(int)Math.Round((VolumeThumb(box,n)-box.X-8)*100/(box.W-16))==n);
        bool columns=13+NameWidth<=box.X&&box.X+box.W<=PercentX&&PercentX+29<=MuteX&&MuteX+34<=InspectorWidth;
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"AudioGeometry.txt"),$"Track/input agreement: {alignment}\nInspector column separation: {columns}\n");
        return alignment&&columns?0:6;
    }
    void Pages(List<Control> list, int count)
    {
        if(count<=Page)return;
        int x=Inspector?Width-123:190;
        list.Add(new(8,Role.Button,"Выше",new(x,14,30,32),offset>0));
        list.Add(new(9,Role.Button,"Ниже",new(x+32,14,30,32),offset+Page<count));
    }
    bool Valid(int token) => Volatile.Read(ref generation) == token;
    protected override void Change(int id, int value)
    {
        if(id>=100 && Current is {} app){
            var channel=ChannelAt(id);int current=generation;
            engine.Apply(app.Path,()=>Valid(current),level:value,instance:channel.Id);return;
        }
        var a = id == 4 ? Current : rows[(id - 20) / 3]; int token = generation;
        if (a != null) engine.Apply(a.Path, () => Valid(token), level: value);
    }
    protected override bool Dismiss()
    {
        if (!menu) return false;
        StopScroll();menu = false; offset = 0; Focus = 5; Layout(); return true;
    }
    protected override bool Scroll(int steps)
    {
        if(expanded&&!menu&&Current is {} app&&app.Channels.Length>3&&Hover<100&&Hover!=4&&Pressed<0){
            channelOffset=Math.Clamp(channelOffset-steps,0,app.Channels.Length-3);
            Focus=-1;Layout();return true;
        }
        if (key != null && !menu) return false;
        if (key == null && controls.Any(x => x.Role == Role.Slider && x.Id == Hover)) return false;
        if (steps != 0 && controls.Any(c => c.Id == (steps > 0 ? 8 : 9) && c.Enabled)) Activate(steps > 0 ? 8 : 9);
        return true;
    }
    protected override bool Shortcut(int k)
    {
        if (menu && k == 27) return Dismiss();
        if (menu && k is 38 or 40)
        {
            int i = Focus < 50 ? 0 : Focus - 50 + (k == 38 ? -1 : 1);
            if (i < 0 || i >= choices.Length) { Scroll(k == 38 ? 1 : -1); i = Math.Clamp(i, 0, choices.Length - 1); }
            Focus = 50 + i; return true;
        }
        if (!menu && Current != null && k is 77 or 113) { Activate(k == 77 ? 1 : 2); return true; }
        return false;
    }
    protected override void Activate(int id)
    {
        ClearInteraction(); int token = generation;
        if (id == 7) { Send(2); tray.Command?.Invoke(2, default); return; }
        StopScroll();
        if(id is 8 or 9){
            int dir=id==8?-1:1;
            if(CanMove){
                if(menu)departingDevice=dir>0?choices[0]:choices[^1];
                else departing=dir>0?rows[0]:rows[^1];
                shift=dir*(menu?44:RowHeight);started=Environment.TickCount64;
                AnimateList(true);
            }
            offset+=dir;Layout();return;
        }
        if(id>=100&&Current is {} app){
            var stream=ChannelAt(id);
            engine.Apply(app.Path,()=>Valid(token),muted:!stream.Muted,instance:stream.Id);return;
        }
        if (id >= 50 && Current is { } target)
        {
            engine.Apply(target.Path, () => Valid(token), route: choices[id - 50].Id);
            Dismiss(); expanded = true;
        }
        else if (id >= 20)
        {
            var row = rows[(id - 20) / 3];
            if ((id - 20) % 3 == 0) { Reset(); key = row.Path; engine.ReadLevels(); }
            else engine.Apply(row.Path, () => Valid(token), muted: !row.Muted);
        }
        else if (Current is { } a)
        {
            switch (id)
            {
                case 0: Reset(); key = null; break;
                case 1: case 3: engine.Apply(a.Path, () => Valid(token), muted: !a.Muted); break;
                case 2: expanded = !expanded; break;
                case 5: if (!Dismiss()) { menu = true; offset = Math.Max(0, Array.FindIndex(state.Outputs, x => x.Id == a.Preference) + 2 - Page); Layout(); Focus = 50 + Math.Max(0, Array.FindIndex(choices, x => x.Id == a.Preference)); } break;
            }
        }
        Layout();
    }
    string Actual(Mix a) => string.Join(" · ", a.Devices.Select(state.DeviceName));

    static void Chevron(ref Canvas c, float x, float y, bool up, uint ink)
    {
        int dy = up ? -2 : 2;
        c.Line(x - 4, y - dy, x, y + dy, ink); c.Line(x, y + dy, x + 4, y - dy, ink);
    }
    static void Dot(ref Canvas c, float x, float y, float r, uint ink, float opacity = 1) => c.Add(Shape.Fill, new(x - r, y - r, 2 * r, 2 * r), r, ink, opacity);
    static void Sound(ref Canvas c, float x, float y, bool cross, uint ink)
    {
        ReadOnlySpan<int> points = [0, -6, -4, -2, -7, -2, -7, 2, -4, 2, 0, 6, 0, -6];
        for (int i = 2; i < points.Length; i += 2) c.Line(x + points[i - 2], y + points[i - 1], x + points[i], y + points[i + 1], ink);
        if (cross) { c.Line(x + 3, y - 2, x + 7, y + 2, ink); c.Line(x + 3, y + 2, x + 7, y - 2, ink); }
        else for (int r = 4; r <= 7; r += 3) for (int i = -4; i < 4; i++)
        {
            float a = i * .19f, b = a + .19f;
            c.Line(x + r * MathF.Cos(a), y + r * MathF.Sin(a), x + r * MathF.Cos(b), y + r * MathF.Sin(b), ink, 1.35f);
        }
    }

    static void Device(ref Canvas c,string name,float x,float y,float width,float height,uint text,uint sub){
        int cut=name.IndexOf(" (",StringComparison.Ordinal);
        if(cut<0&&name.Length>30)cut=name.LastIndexOf(' ',Math.Min(27,name.Length-1));
        if(cut<=0){c.Label(name,new(x,y,width,height),text,Font.Device);return;}
        c.Label(name[..cut],new(x,y+height/2-18,width,18),text,Font.Device);
        c.Label(name[(cut+1)..].Trim('(',')'),new(x,y+height/2,width,17),sub);
    }
    // The thumb uses the same eight-DIP inset on both sides as Panel.Drag.
    // The painted capsule may extend around the thumb without changing its input range.
    static void VolumePill(ref Canvas c, Box hit, float y, int value, bool muted, bool active, bool wide,
        uint text, uint accent, uint inset, bool hot=false)
    {
        float start=hit.X+8, end=hit.X+hit.W-8;
        float thumb=VolumeThumb(hit,value);
        float h=wide?14:8;
        c.Add(Shape.Fill,new(start-h/2,y-h/2,end-start+h,h),h/2,inset,.23f);
        if(value>0)c.Add(Shape.Fill,new(start-h/2,y-h/2,thumb-start+h,h),h/2,accent,muted?.40f:active?.86f:.62f);
        Dot(ref c,thumb,y,hot?7:wide?6:4.5f,text,.96f);
    }

    protected override void Paint(ref Canvas c)
    {
        var colors=GlassKit.Design.Kit.NativeInk(Options.Material,Light,contrast:fixtureOptions==null?null:false);
        uint text=colors.Text,sub=colors.Subtle,accent=colors.Accent,inset=colors.Recess;
        if (key == null)
        {
            c.Label("Микшер",new(18,9,180,28),text,Font.Title);
            c.Label("ПРИЛОЖЕНИЕ",new(19,47,146,19),sub);
            c.Label("ГРОМКОСТЬ",new(TrackX,47,136,19),sub);
            c.Add(Shape.Fill,new(16,69,Width-32,1),.5f,sub,.27f);
            for(int i=0;i<3;i++){
                float sx=Width-45,y=23+6*i;
                c.Line(sx,y,sx+20,y,text,1.25f);
                Dot(ref c,sx+(i==1?13:6),y,2.1f,accent);
            }
            if(rows.Length==0)c.Label(state.Error==""?"Нет доступных аудиосессий":state.Error,
                new(20,ListTop+1,Width-40,RowHeight),sub,Font.Device);
            c.Clip(new(12,ListTop,Width-24,Height-ListTop-8));
            for(int i=departing!=null&&shift>0?-1:0;i<rows.Length+(departing!=null&&shift<0?1:0);i++){
                float y=ListTop+RowHeight*i+shift+2;
                var row=i<0||i==rows.Length?departing!:rows[i];
                int id=20+i*3;
                bool focused=shift==0&&(Hover>=id&&Hover<=id+2||Focus>=id&&Focus<=id+2);
                if(focused)c.Add(Shape.Fill,new(13,y,Width-26,38),8,accent,.13f);
                else if(row.Playing)c.Add(Shape.Fill,new(13,y,Width-26,38),8,inset,.09f);
                Icon(ref c,row,new(19,y+8,22,22));
                c.Label(row.Name,new(51,y,132,38),row.Playing||focused?text:sub,Font.Device);
                VolumePill(ref c,InspectorTrack(y),y+19,row.Level,row.Muted,row.Playing,false,
                    text,accent,inset,shift==0&&(Hover==id+1||Pressed==id+1));
                c.Label(Percent[row.Level],new(PercentX,y,29,38),row.Muted?sub:text,Font.Device);
                Sound(ref c,373,y+19,row.Muted,row.Muted?sub:text);
            }
            c.EndClip();
        }
        else if (Current is { } a)
        {
            if(origin==Surface.Feedback){
                Icon(ref c,a,new(17,14,28,28));
                c.Label(a.Name,new(56,12,200,30),text,Font.Title);
                c.Label(Percent[a.Level],new(262,12,54,30),text,Font.Value);
                c.Add(Shape.Fill,new(18,52,296,9),4.5f,inset,.23f);
                if(a.Level>0)c.Add(Shape.Fill,new(18,52,Math.Max(9,2.96f*a.Level),9),4.5f,accent,a.Muted?.4f:.88f);
                return;
            }
            if (menu)
            {
                c.Add(Shape.Fill,new(16,14,25,34),8,inset,.16f);
                c.Label("‹",new(23,14,16,34),text,Font.Title);
                c.Label("Выбор выхода",new(49,10,135,27),text,Font.Title);
                c.Label("Устройства",new(49,34,132,17),sub);
                c.Add(Shape.Fill,new(16,54,300,1),.5f,sub,.32f);
                c.Clip(new(14,60,304,choices.Length*44));
                for(int i=departingDevice!=null&&shift>0?-1:0;i<choices.Length+(departingDevice!=null&&shift<0?1:0);i++){
                    float y=60+44*i+shift;
                    var d=i<0||i==choices.Length?departingDevice!:choices[i];
                    bool selected=d.Id==a.Preference;
                    c.Add(Shape.Fill,new(16,y+2,300,39),10,selected?accent:inset,selected?.18f:.085f);
                    c.Add(Shape.Outline,new(26,y+16,14,10),2,selected?accent:sub);
                    c.Line(29,y+29,37,y+29,selected?accent:sub);
                    Device(ref c,d.Name,49,y,241,44,text,sub);
                    if(selected){c.Line(291,y+22,296,y+27,accent,1.8f);c.Line(296,y+27,305,y+17,accent,1.8f);}
                }
                c.EndClip();
            }
            else
            {
                bool muted=a.Muted;
                c.Add(Shape.Fill,new(16,18,34,34),10,accent,.16f);
                Icon(ref c,a,new(20,22,26,26));
                // The icon still opens the app list, now with an explicit back marker.
                Dot(ref c,19,45,7,colors.Base);
                c.Line(20,41.5f,16.5f,45,sub,1.3f);c.Line(16.5f,45,20,48.5f,sub,1.3f);
                c.Label(a.Name,new(61,14,184,23),text,Font.Title);
                c.Label(a.Mixed ? "Разные уровни сессий" : muted ? "Звук выключен" : a.Playing ? "Воспроизводится" : "Нет воспроизведения",
                    new(61,37,184,17),sub);
                c.Add(Shape.Fill,new(283,26,1,18),.5f,sub,.25f);
                Sound(ref c,267,35,muted,text);
                Chevron(ref c,300,35,expanded,sub);
                c.Add(Shape.Fill,new(16,60,300,1),.5f,sub,.25f);
                c.Label("Звук",new(23,65,208,19),text,Font.Device);
                c.Add(Shape.Fill,new(14,VolumeTop+3,27,26),8,accent,muted?.14f:.17f);
                Sound(ref c,27,VolumeTop+16,muted,text);
                VolumePill(ref c,new(47,VolumeTop,216,32),VolumeTop+16,a.Level,muted,true,true,
                    text,accent,inset,Pressed==4||Hover==4);
                c.Label(Percent[a.Level],new(264,VolumeTop,46,32),muted?sub:text,Font.Value);
            }

            if (!menu)
            {
                c.Add(Shape.Fill,new(22,OutputTop-3,288,1),.5f,sub,.34f);
                Device(ref c,Actual(a),55,OutputTop,221,40,text,sub);
                if(a.Preference!=null){
                    c.Line(294,OutputTop+16,298,OutputTop+20,sub,1.6f);
                    c.Line(298,OutputTop+20,294,OutputTop+24,sub,1.6f);
                }
                int form = state.Outputs.FirstOrDefault(x => x.Id == a.Devices.FirstOrDefault())?.Form ?? 0;
                if (form is 3 or 5)
                {
                    for (int i = 0; i < 20; i++)
                    {
                        float t = i * .15708f, u = t + .15708f;
                        c.Line(36 - 7 * MathF.Cos(t), OutputTop + 20 - 7 * MathF.Sin(t), 36 - 7 * MathF.Cos(u), OutputTop + 20 - 7 * MathF.Sin(u), text);
                    }
                    c.Add(Shape.Outline, new(29, OutputTop+20, 3, 6), 1, text); c.Add(Shape.Outline, new(40, OutputTop+20, 3, 6), 1, text);
                }
                else if (form is 8 or 9)
                {
                    c.Add(Shape.Outline, new(27, OutputTop+13, 18, 12), 2, text); c.Line(32, OutputTop+28, 40, OutputTop+28, text);
                }
                else if(form==0||form==4){
                    c.Add(Shape.Outline,new(26,OutputTop+13,20,14),3,text);
                    Dot(ref c,32,OutputTop+20,2,text);Dot(ref c,40,OutputTop+20,2,text);
                }
                else Sound(ref c, 36, OutputTop+20, false, text);
                if (expanded)
                {
                    c.Add(Shape.Fill,new(22,169,288,1),.5f,sub,.30f);
                    c.Label($"Назначение  ·  Сессий {a.Count}",new(24,176,284,18),sub);
                    c.Label(a.Preference == null ? "Выбор выхода недоступен" : state.DeviceName(a.Preference),new(24,195,284,21),text,Font.Device);
                    string selected = a.Preference == "" ? state.Default : a.Preference ?? "";
                    if (a.Playing && selected != "" && a.Devices.Any(d => d != selected))
                    {
                        c.Label("Звук пока идёт на другой выход.", new(24, 217, 284, 16), sub);
                        c.Label("Может потребоваться перезапуск приложения.", new(24, 233, 284, 16), sub);
                    }
                    else if (!a.Playing)
                    {
                        c.Label("Фактический выход будет виден после", new(24, 217, 284, 16), sub);
                        c.Label("начала воспроизведения.", new(24, 233, 284, 16), sub);
                    }
                    for(int i=0;i<ChannelCount;i++){
                        var stream=a.Channels[channelOffset+i];
                        int y=ChannelTop+i*48;
                        c.Add(Shape.Fill,new(22,y-4,288,1),.5f,sub,.24f);
                        c.Label($"Сессия {channelOffset+i+1}  ·  PID {stream.Pid}",new(23,y,179,18),sub);
                        c.Label(Percent[stream.Level],new(204,y,48,18),text,Font.Value);
                        Sound(ref c,295,y+21,stream.Muted,text);
                        VolumePill(ref c,new(14,y+16,248,28),y+30,stream.Level,stream.Muted,true,false,
                            text,accent,inset,Hover==100+2*i);
                    }
                }
            }
        }
        foreach (var item in controls)
        {
            if(item.Id is 8 or 9){
                Chevron(ref c,item.Bounds.X+15,30,item.Id==8,item.Enabled?text:sub);
            }
            if(shift!=0&&item.Bounds.Y>=58)continue;
            if (item.Id == Focus) c.Add(Shape.Outline, item.Bounds, 8, accent);
            if(item.Role!=Role.Slider && (item.Id==Hover||item.Id==Pressed) && (!Inspector||item.Id<20||item.Id%3==1))
                c.Add(Shape.Fill,item.Bounds,8,accent,item.Id==Pressed?.21f:.12f);
            if (item.Id == Tip)
            {
                var name = item.Name;
                if (name.Length > 192) name = name[..191] + "…";
                int lines = (name.Length + 31) / 32;
                int y = item.Bounds.Y > Height / 2 ? 10 : Height - 26 - 16 * lines;
                c.Add(Shape.Fill,new(12,y,Width-24,16*lines+12),10,colors.Base);
                for(int i=0;i<lines;i++)c.Label(name.Substring(i*32,Math.Min(32,name.Length-i*32)),
                    new(22,y+6+i*16,Width-44,16),text);
            }
        }
    }
}
