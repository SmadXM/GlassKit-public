using System.Diagnostics;
namespace GlassKit.Dock;

static class ShellKeys
{
    [StructLayout(LayoutKind.Explicit,Size=40)] struct Input{
        [FieldOffset(0)]public uint Type;
        [FieldOffset(8)]public ushort Key;
        [FieldOffset(12)]public uint Flags;
    }
    [DllImport("user32")] static extern uint SendInput(uint count,Input[] inputs,int size);
    public static bool Start()=>Windows(0);
    public static bool Windows(ushort key){
        if(new[]{16,17,18,91,92}.Any(k=>GetAsyncKeyState(k)<0))return false;
        Input Down(ushort k)=>new(){Type=1,Key=k};
        Input Up(ushort k)=>new(){Type=1,Key=k,Flags=2};
        Input[] seq=key==0?[Down(91),Up(91)]:[Down(91),Down(key),Up(key),Up(91)];
        return SendInput((uint)seq.Length,seq,40)==seq.Length;
    }
    public static void Settings(string page){
        try{Process.Start(new ProcessStartInfo("ms-settings:"+page){UseShellExecute=true})?.Dispose();}
        catch(System.ComponentModel.Win32Exception){}
    }
}
record Indicators(string Layout,string Time,string Date,AudioLevel? Sound,string? Temperature=null,bool Unseen=false,int? Code=null,bool Description=true,bool OverflowOpen=false,bool FocusActive=false);
static class Live
{
    [DllImport("user32")] internal static extern nint GetKeyboardLayout(int thread);
    public static string Language(){
        var h=GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(),out _));
        return KeyboardChoice.Code(h);
    }
    public static Indicators Read(){
        var now=DateTime.Now;
        return new(Language(),now.ToShortTimeString(),now.ToShortDateString(),null);
    }
}
record EdgeState(Options Options,Indicators Data,int Width,Control[] Items,int Center,int Bottom,nint FlyoutAbove=0);
sealed class Edge(int kind,Action<int,int,nint> invoke,Action left):Surface
{
    EdgeState state=null!;
    volatile nint live;
    readonly TrayFlyoutOrder? flyoutOrder=kind==4?new(Overflow.IsPopup):null;
    public override void Dispose(){flyoutOrder?.Dispose();base.Dispose();}
    protected override int Height=>Config.Size;
    protected override int Width=>state.Width;
    protected override int SurfaceKind=>kind;
    protected override int RenderingOptions=>base.RenderingOptions|(Math.Min(GlassKit.Design.Tokens.DockRadius,Height/2-3)<<8);
    public bool Contains(Point p)=>live!=0&&IsWindowVisible(live)&&GetWindowRect(live,out var rect)&&rect.Contains(p);
    bool hidden;
    protected override int? Pointer(uint message,int data,float x,float y){
        if(message is 0x2a3 or 0x202 or 0x215)left();
        return null;
    }
    public void Park()=>Ui.BeginInvoke(()=>{hidden=true;Redraw(10);});
    public void Reveal()=>Ui.BeginInvoke(()=>{
        if(state==null)return;
        hidden=false;Show(state.Center,state.Bottom,true);
    });
    public void Update(EdgeState? next,bool fade,bool show=true,bool slide=false)=>Ui.BeginInvoke(()=>{
        flyoutOrder?.Apply(Handle,show?next?.FlyoutAbove??0:0);
        if(next==null){hidden=true;if(Handle!=0)Redraw(fade?8:2);return;}
        bool reset=state==null||state.Options!=next.Options;
        bool move=hidden||reset||!Visible||state!.Width!=next.Width||state.Center!=next.Center||state.Bottom!=next.Bottom;
        hidden=!show;state=next;Config=next.Options;Items=next.Items;
        if(!show){if(reset)SettingsChanged();return;}
        if(reset){SettingsChanged();if(Visible)Redraw(4);}
        if(move)Show(next.Center,next.Bottom,slide);else Redraw();
    });
    public void Quit()=>Ui.BeginInvoke(()=>PostQuitMessage(0));
    protected override void FocusRequested(){
        if(kind==4&&Focus==8)Redraw(12,GetForegroundWindow());
    }
    protected override bool Shortcut(int key){
        if(kind!=4||Focus!=8||key!=27)return false;
        Focus=-1;Redraw(13);return true;
    }
    protected override void Activate(int id){
        if(hidden||Items.FirstOrDefault(c=>c.Id==id) is not {} item)return;
        var b=item.Bounds;
        nint keyboardFrom=id==8&&Focus==id&&GetForegroundWindow()==Handle?Handle:0;
        invoke(id,state.Center+(int)((b.X+b.W/2-Width/2)*DpiScale),keyboardFrom);
    }
    internal static int ReviewOptics(string folder){
        Directory.CreateDirectory(folder);
        int count=0;
        var data=new Indicators("РУС","17:26","24.12",new("fixture",62,false,true,"Фон",null),"−8°C",true,3);
        void Export(GlassStyle material,Theme theme,Effects effects,int dpi=96){
            // No system hooks, foreground, settings, clipboard or time queries.
            var config=new Options{Theme=theme,Effects=effects,Material=material,Motion=0,Pins=[]};
            var (items,traySize)=Dock.TrayGeometry(config.Bar,400,config.Size);
            string tag=$"{material}-{theme}-{effects}-{dpi}";
            void Draw(int kind,int width,Control[] controls,string name){
                using var edge=new Edge(kind,static (_,_,_)=>{},static ()=>{});
                edge.Config=config;edge.Items=controls;edge.Light=theme==Theme.Light;
                edge.Palette=GlassKit.Design.Kit.NativeInk(material,edge.Light,contrast:false);
                edge.state=new(config,data,width,controls,0,0);
                edge.WriteReviewPng(Path.Combine(folder,$"{name}-{tag}.png"),dpi);count++;
            }
            Draw(3,144,Dock.WeatherEdgeControls(144,config.Size,true,true),"Native-Dock-Weather");
            if(material==GlassStyle.Liquid&&effects==Effects.Glass&&dpi==96)
                {Draw(3,96,Dock.WeatherEdgeControls(96,config.Size,true,true),"Native-Dock-WeatherCompact");
                Draw(3,80,Dock.WeatherEdgeControls(80,config.Size,true,true),"Native-Dock-WeatherTinyNoData");}
            Draw(4,traySize,items,"Native-Dock-Tray");
        }
        foreach(var material in Enum.GetValues<GlassStyle>()){
            Export(material,Theme.Light,Effects.Glass);
            Export(material,Theme.Dark,Effects.Glass);
        }
        Export(GlassStyle.Liquid,Theme.Dark,Effects.Balanced,144);
        Export(GlassStyle.Liquid,Theme.Light,Effects.Eco);
        foreach(int percent in new[]{150,175}){
            int dpi=96*percent/100;
            var config=new Options{Theme=Theme.Dark,Effects=Effects.Glass,Material=GlassStyle.Liquid,Motion=0,Pins=[]};
            var (items,width,more)=Dock.PlanTray(config.Bar,Dock.TrayLimit(1366,percent/100d,config.Bar.Margin),config.Size);
            using var edge=new Edge(4,static (_,_,_)=>{},static ()=>{});
            edge.Config=config;edge.Items=items;edge.Light=false;
            edge.Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,false,contrast:false);
            edge.state=new(config,data,width,items,0,0);
            edge.WriteReviewPng(Path.Combine(folder,$"Native-Dock-Tray-1366-{percent}.png"),dpi);count++;
            if(percent==175)Card.ReviewMoreOptics(folder,more,dpi);
        }
        foreach(int limit in new[]{74,100,124,142,143})foreach(var theme in new[]{Theme.Light,Theme.Dark}){
            var config=new Options{Theme=theme,Effects=Effects.Glass,Material=GlassStyle.Liquid,Motion=0,Pins=[]};
            var (items,width,_)=Dock.PlanTray(config.Bar,limit,config.Size);
            using var edge=new Edge(4,static (_,_,_)=>{},static ()=>{});
            edge.Config=config;edge.Items=items;edge.Light=theme==Theme.Light;
            edge.Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,edge.Light,contrast:false);
            edge.state=new(config,data,width,items,0,0);
            edge.WriteReviewPng(Path.Combine(folder,$"Native-Dock-Compact-{limit}-{theme}-168.png"),168);count++;
        }
        foreach(int width in new[]{96,144})foreach(int height in new[]{48,52,60}){
            var controls=Dock.WeatherEdgeControls(width,height,true,true);
            var widget=controls[0];var source=controls[1];
            if(controls.Length!=2||widget.Id!=1||source.Id!=Dock.WeatherSourceId||!source.Name.Contains("CC BY 4.0")||
                widget.Bounds.Y+widget.Bounds.H>=source.Bounds.Y||source.Bounds.X<0||source.Bounds.X+source.Bounds.W>width||source.Bounds.Y+source.Bounds.H>height||
                Dock.WeatherEdgeControls(width,height,false,true).Length!=1||Dock.WeatherEdgeControls(80,height,true,true).Length!=1)return 6;
        }
        var links=new List<Uri>();
        if(Dock.WeatherSourceAction(1,links.Add)||!Dock.WeatherSourceAction(Dock.WeatherSourceId,links.Add)||links.Count!=1||
            links[0].AbsoluteUri!="https://open-meteo.com/en/license")return 6;
        File.WriteAllText(Path.Combine(folder,"WeatherAttribution.txt"),"PASS wide/compact weather distinct source and widget hitboxes 96/144 × 48/52/60 DIP; 80-DIP tiny widget has no unattributed forecast; explicit provider/license URI route only; no weather data or link without attributed display; synthetic native D2D.");
        Console.WriteLine($"{count} production Edge.Paint PNG layers; synthetic data, no desktop backdrop.");
        return 0;
    }
    static (Box Time,Box? Date,float MarkerX,float MarkerY) ClockLines(Box cell,bool showDate){
        float x=cell.X+15,w=cell.W-23,mid=cell.Y+cell.H*.5f;
        return (new(x,mid-(showDate?19:13),w,showDate?20:26),
            showDate?new Box(x,mid+1,w,17):null,cell.X+7,mid-10);
    }
    internal static bool ReviewClock(){
        var plan=new BarPlan();
        var narrow=Dock.TrayGeometry(plan,267,48);
        var wide=Dock.TrayGeometry(plan,400,60);
        bool Axis((Control[] Items,int Width) tray,float scale){
            var cell=tray.Items.Single(i=>i.Id==9).Bounds;
            var (time,date,marker,markerY)=ClockLines(cell,true);
            var plain=ClockLines(cell,false);
            if(date is not {} d)return false;
            float CenterFromRight(Box b)=>(tray.Width-b.X-b.W*.5f)*scale;
            return CenterFromRight(time)==CenterFromRight(d)&&CenterFromRight(time)==CenterFromRight(plain.Time)&&
                plain.Date==null&&time.X>=cell.X&&time.X+time.W<=cell.X+cell.W&&time.W>=66&&
                marker+2.4f<time.X&&markerY-2.4f>=cell.Y&&time.Y>=cell.Y&&d.Y+d.H<=cell.Y+cell.H;
        }
        var line1=ClockLines(narrow.Items[^1].Bounds,true).Time;
        var line2=ClockLines(wide.Items[^1].Bounds,true).Time;
        return Axis(narrow,1)&&Axis(narrow,1.5f)&&Axis(wide,1)&&Axis(wide,1.5f)&&
            narrow.Width-line1.X-line1.W*.5f==wide.Width-line2.X-line2.W*.5f;
    }
    protected override void Paint(ref Canvas c){
        // First paint supplies the HWND on first creation. Review PNGs have no handle.
        if(live!=Handle){
            live=Handle;
            if(!hidden&&state.FlyoutAbove!=0)flyoutOrder?.Apply(Handle,state.FlyoutAbove);
        }
        var data=state.Data;
        float mid=Height/2f;
        foreach(var item in Items){
            var box=item.Bounds;float x=box.X+box.W/2,y=mid;
            var target=new Box(box.X+2,box.Y+3,box.W-4,box.H-6);
            bool overflowOpen=item.Id==2&&data.OverflowOpen;
            if(item.Id==Hover||Focus==item.Id||overflowOpen)
                c.Add(Shape.Fill,target,10,Accent,item.Id==Pressed?.25f:overflowOpen?.22f:.15f);
            if(Focus==item.Id)c.Add(Shape.Outline,target,11,Accent,.8f);
            var color=Ink;
            switch(item.Id){
                case 1:
                    bool compact=Width<144,attributed=Items.Any(i=>i.Id==Dock.WeatherSourceId);
                    var temperature=attributed?data.Temperature:null;
                    var codeValue=attributed?data.Code:null;
                    x=compact?(temperature==null?40:19):24;
                    if(attributed)y=box.Y+box.H/2;
                    float halo=attributed?10:16;
                    c.Add(Shape.Fill,new(x-halo,y-halo,2*halo,2*halo),halo,Accent,.10f);
                    if(codeValue==null){
                        for(int i=0;i<4;i++)c.Add(Shape.Outline,new(x-9+i%2*11,y-9+i/2*11,7,7),2,Ink);
                    }else if(codeValue>1){
                        c.Add(Shape.Fill,new(x-10,y-4,20,9),4.5f,Ink);
                        c.Add(Shape.Fill,new(x-5,y-8,11,10),5,Ink);
                        if(codeValue>=45)for(int i=-1;i<=1;i++)c.Line(x+i*5,y+7,x+i*5-1,y+10,Accent,1.2f);
                    }else{
                    c.Add(Shape.Outline,new(x-4.5f,y-4.5f,9,9),4.5f,Ink);
                    for(int i=0;i<8;i++){
                        float a=i*MathF.PI/4;
                        c.Line(x+MathF.Cos(a)*7,y+MathF.Sin(a)*7,x+MathF.Cos(a)*10,y+MathF.Sin(a)*10,Ink,1.4f);
                    }
                    }
                    if(compact){
                        if(temperature is string temp)c.Label(temp.TrimEnd('C','F'),new(36,y-13,40,26),Ink,Font.Title);
                    }else if(temperature is string digits){
                        c.Label(digits,new(45,y-13,53,26),Ink,Font.Title);
                        if(data.Description&&codeValue is int code)c.Label(Forecast.Condition(code),new(101,y-11,Width-108,22),Sub);
                    }else c.Label("Виджеты",new(45,y-13,Width-56,26),Ink,Font.Title);
                    break;
                case Dock.WeatherSourceId:
                    string credit=Width<144?"Open-Meteo":"Open-Meteo · CC BY 4.0";
                    c.Label(credit,box,Accent,Font.CenterCaption);
                    float underline=Width<144?27:55;
                    c.Line(x-underline,box.Y+box.H-1,x+underline,box.Y+box.H-1,Accent,.8f);
                    break;
                case 2:
                    float arm=overflowOpen?-3:3;
                    c.Line(x-5,y+arm,x,y-arm,color,1.75f);c.Line(x,y-arm,x+5,y+arm,color,1.75f);break;
                case 3:
                    c.Label(data.Layout,new(x-12,y-11,29,22),Ink,Font.Device);break;
                case 5:
                    for(int i=0;i<2;i++){
                        float dy=y+(i==0?-4:4),cx=x+(i==0?4:-4);
                        c.Line(x-9,dy,cx-3,dy,color,1.6f);c.Line(cx+3,dy,x+9,dy,color,1.6f);
                        c.Add(Shape.Outline,new(cx-3,dy-3,6,6),3,color);
                    }
                    break;
                case 6:
                    c.Line(x-9,y-3,x-5,y-3,color);c.Line(x-9,y+3,x-5,y+3,color);c.Line(x-9,y-3,x-9,y+3,color);
                    c.Line(x-5,y-3,x,y-7,color);c.Line(x-5,y+3,x,y+7,color);c.Line(x,y-7,x,y+7,color);
                    if(data.Sound is {Muted:true} or {Level:0}){c.Line(x+4,y-3,x+10,y+3,color);c.Line(x+10,y-3,x+4,y+3,color);}
                    else for(int i=0;i<(data.Sound?.Level<45?1:2);i++){
                        c.Line(x+4+i*3,y-3-i*2,x+6+i*3,y,color);c.Line(x+6+i*3,y,x+4+i*3,y+3+i*2,color);
                    }
                    break;
                case 8:
                    bool combined=Items.Length==1;
                    if(combined)c.Label(data.Time,new(box.X+2,y-18,box.W-4,23),Ink,Font.CenterCaption);
                    for(int i=-1;i<=1;i++)Dot(ref c,x+i*5,y+(combined?11:0),1.35f,Ink);
                    break;
                case 9:
                    var (time,date,markerX,markerY)=ClockLines(box,Config.Bar.Date);
                    if(box.X>15)c.Add(Shape.Fill,new(box.X,y-11,1,22),.5f,Sub,.30f);
                    if(data.FocusActive)c.Label("☾",new(markerX-6,markerY-7,12,14),Accent,Font.CenterCaption);
                    else if(data.Unseen)Dot(ref c,markerX,markerY,2.4f,Accent);
                    c.Label(data.Time,time,Ink,Font.CenterValue);
                    if(date is {} line)c.Label(data.Date,line,Sub,Font.CenterCaption);
                    break;
            }
        }
        if(Tip>=0&&Items.FirstOrDefault(b=>b.Id==Tip) is {} tip){
            c.Add(Shape.Fill,new(9,Height-22,Width-18,19),8,Palette.Base,.98f);
            c.Label(tip.Name,new(17,Height-22,Width-34,19),Ink);
        }
    }
}
