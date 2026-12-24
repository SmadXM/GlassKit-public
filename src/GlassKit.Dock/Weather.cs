namespace GlassKit.Dock;

sealed partial class Dock
{
    internal const int WeatherSourceId=20;
    internal static Control[] WeatherEdgeControls(int width,int height,bool data,bool enabled){
        string name=enabled?"Glass Widgets":"Виджеты Windows";
        if(!data||width<96||height<48)return [new(1,Role.Button,name,new(6,5,width-12,height-10))];
        return [new(1,Role.Button,name,new(6,5,width-12,height-27)),
            new(WeatherSourceId,Role.Button,"Open-Meteo — источник прогноза и лицензия CC BY 4.0",new(6,height-21,width-12,16))];
    }
    internal static bool WeatherSourceAction(int id,Action<Uri> open){
        if(id!=WeatherSourceId)return false;
        open(GlassKit.Design.WeatherReferences.Provider);return true;
    }
    readonly EventWaitHandle widgetChange=new(false,EventResetMode.AutoReset,CenterLink.WidgetChange);
    RegisteredWaitHandle? widgetWatch;
    WidgetOptions widgetOptions=WidgetOptions.Load(SharedLook.Root);
    Forecast? forecast;
    void WatchWidgets(){
        widgetWatch=ThreadPool.RegisterWaitForSingleObject(widgetChange,(_,_)=>Ui.BeginInvoke(()=>{
            if(disposed)return;
            widgetOptions=WidgetOptions.Load(SharedLook.Root);
            ResetWeather();foreground=-1;Refresh();
        }),null,-1,false);
    }
    string? weatherKey;
    long nextWeather;
    CancellationTokenSource? weatherStop;
    void ResetWeather(){
        var url=widgetOptions.Enabled&&Config.Bar.Widgets&&(widgetOptions.Has("weather")||widgetOptions.DockTemperature)?Forecast.Url(widgetOptions.Point??Config.WeatherPoint):null;
        if(url==weatherKey)return;
        weatherStop?.Cancel();weatherStop?.Dispose();weatherStop=null;
        weatherKey=url;forecast=null;nextWeather=0;
    }
    void UpdateWeather(){
        ResetWeather();
        if(widgetWidth==0||weatherKey==null||Environment.TickCount64<nextWeather)return;
        nextWeather=Environment.TickCount64+30*60*1000;
        weatherStop?.Dispose();weatherStop=new();
        _=FetchWeather(weatherKey,weatherStop.Token);
    }
    async Task FetchWeather(string url,CancellationToken token){
        var value=await Forecast.Read(SharedLook.Root,url,token).ConfigureAwait(false);
        _=Ui.BeginInvoke(()=> {
            if(disposed||token.IsCancellationRequested)return;
            forecast=value;
            CenterLink.Signal(CenterLink.ForecastReady);
            if(!hiding&&!full)ShowEdges();
        });
    }
}
