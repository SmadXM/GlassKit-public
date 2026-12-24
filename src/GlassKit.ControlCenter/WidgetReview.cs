namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // Private visual-review entry point: only fixture state for the real widgets.
    // No disk access, processes, sampling, networking, registry or preference writes.
    internal void PrepareWidgetReview(){
        editing=false;detail=widgetError="";histories.Clear();bindings.Clear();
        layout=new WidgetOptions{Order=["weather","cpu","gpu","ram","vram","net"],Hidden=[],Wide=["weather","net"],
            City="Новосибирск",Point="55.02,82.92"};
        ConfigureIndicators();
        double gib=1073741824d;
        var card=new VideoDevice("RTX 3070","review-gpu",8*gib);
        var port=new NetworkPort("review-adapter","Ethernet");
        latest=new Reading{Cpu=18,Frequency=3500,Gpu=35,Used=20.4*gib,Total=32*gib,VideoUsed=4.1*gib,
            Down=3300,Up=1100,Video=card,Devices=[card],Port=port,Ports=[port]};
        for(int i=0;i<48;i++){
            Series("cpu").Add(i==47?latest.Cpu:18+7*Math.Sin(i*.51)+13*Math.Pow(Math.Max(0,Math.Sin(i*.27)),6));
            Series("gpu").Add(i==47?latest.Gpu:32+10*Math.Sin(i*.43)+16*Math.Pow(Math.Max(0,Math.Cos(i*.31)),4));
            foreach(string k in new[]{"ram","vram","net"})Series(k).Add(indicators[k].Sample(latest));
        }
        var evening=DateTime.Today.AddHours(21);
        weather=new Forecast("review",DateTimeOffset.Now,-14,-19,71,81,8,null,
            DateTime.Today.AddHours(9),DateTime.Today.AddHours(17),
            Enumerable.Range(0,12).Select(i=>new WeatherHour(evening.AddHours(i),-14-Math.Min(i,6),i<6?71:3)).ToArray(),
            [new WeatherDay(evening.Date,-20,-13,71)]);
    }
}
