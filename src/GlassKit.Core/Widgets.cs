using System.Globalization;
using System.Text.Json;

namespace GlassKit.Core;

public record WidgetOptions
{
    public static readonly string[] Keys=["weather","cpu","gpu","ram","vram","net","disk","battery"];
    public int Version {get;init;}=1;
    public bool Enabled {get;init;}=true;
    public string[] Order {get;init;}=Keys;
    public string[] Hidden {get;init;}=["disk"];
    public string[] Wide {get;init;}=["weather","net"];
    public string? Point {get;init;}
    public string City {get;init;}="";
    public bool Fahrenheit {get;init;}
    public bool Feels {get;init;}=true;
    public bool CompactDescription {get;init;}=true;
    public bool DockTemperature {get;init;}=true;
    public string Adapter {get;init;}="";
    public string Video {get;init;}="";
    public string Drive {get;init;}="";
    public bool Has(string key)=>Enabled&&!Hidden.Contains(key);
    static string FileName(string root)=>Path.Combine(root,"widgets-v1.json");
    public static WidgetOptions Load(string root){
        try{
            var o=JsonSerializer.Deserialize<WidgetOptions>(File.ReadAllText(FileName(root)));
            if(o is {Version:1,Order:not null,Hidden:not null,Wide:not null})
                return o with{Order=o.Order.Intersect(Keys).Union(Keys).ToArray()};
        }catch(Exception){}
        return new();
    }
    public WidgetOptions Save(string root,WidgetOptions original)=>SettingsTransaction.Update(FileName(root),original,this,Read);
    static WidgetOptions Read(string text){
        var o=JsonSerializer.Deserialize<WidgetOptions>(text);
        if(o is not {Version:1,Order:not null,Hidden:not null,Wide:not null})throw new InvalidDataException("Invalid widget settings.");
        return o with{Order=o.Order.Intersect(Keys).Union(Keys).ToArray()};
    }
    public void Save(string root){
        Directory.CreateDirectory(root);
        var file=FileName(root);
        string tmp=file+Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp,JsonSerializer.Serialize(this));File.Move(tmp,file,true);
    }
    public string Degrees(double value)=>$"{(Fahrenheit?value*1.8+32:value):0}°";
}

public record WeatherHour(DateTime Time,double Degrees,int Code);
public record WeatherDay(DateTime Time,double Low,double High,int Code);
public record Forecast(string Query,DateTimeOffset Updated,double Temperature,double Feels,int Code,int Humidity,
    double Wind,double? Rain,DateTime Sunrise,DateTime Sunset,WeatherHour[] Hours,WeatherDay[] Days)
{
    public static string Condition(int code)=>code switch{
        0=>"Ясно",1=>"Малооблачно",2=>"Переменная облачность",3=>"Облачно",45 or 48=>"Туман",
        >=51 and <=57=>"Морось",>=61 and <=67=>"Дождь",>=71 and <=77 or 85 or 86=>"Снег",
        >=80 and <=82=>"Ливень",>=95=>"Гроза",_=>"Нет данных"};
    public static string? Url(string? point){
        if(point?.Split(',') is not [var lat,var lon]||
            !decimal.TryParse(lat,NumberStyles.Float,CultureInfo.InvariantCulture,out var y)||Math.Abs(y)>90||
            !decimal.TryParse(lon,NumberStyles.Float,CultureInfo.InvariantCulture,out var x)||Math.Abs(x)>180)return null;
        return FormattableString.Invariant($"https://api.open-meteo.com/v1/forecast?latitude={y:F2}&longitude={x:F2}")+
            "&timezone=auto&current=temperature_2m,apparent_temperature,weather_code,relative_humidity_2m,wind_speed_10m"+
            "&hourly=temperature_2m,weather_code,precipitation_probability&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset";
    }
    static string FileName(string root)=>Path.Combine(root,"forecast-v1.json");
    public static Forecast? Cached(string root,string url){
        try{
            var f=JsonSerializer.Deserialize<Forecast>(File.ReadAllText(FileName(root)));
            return f!=null&&f.Query==url&&f.Days.Length>=5&&f.Hours.Length==12&&f.Days.All(x=>x!=null)&&f.Hours.All(x=>x!=null)?f:null;
        }catch(Exception){return null;}
    }
    static readonly HttpClient Client=new(){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=131072};
    public static async Task<Forecast?> Read(string root,string url,CancellationToken cancel){
        var old=Cached(root,url);
        if(old!=null&&DateTimeOffset.UtcNow-old.Updated<TimeSpan.FromMinutes(30))return old;
        try{
            using var doc=JsonDocument.Parse(await Client.GetByteArrayAsync(url,cancel).ConfigureAwait(false));
            var json=doc.RootElement;
            var c=json.GetProperty("current");var h=json.GetProperty("hourly");var d=json.GetProperty("daily");
            DateTime Date(JsonElement e)=>DateTime.Parse(e.GetString()!,CultureInfo.InvariantCulture);
            var now=Date(c.GetProperty("time"));
            int first=Enumerable.Range(0,h.GetProperty("time").GetArrayLength()).First(i=>Date(h.GetProperty("time")[i])>now);
            var rain=h.GetProperty("precipitation_probability")[first];
            var result=new Forecast(url,DateTimeOffset.UtcNow,c.GetProperty("temperature_2m").GetDouble(),
                c.GetProperty("apparent_temperature").GetDouble(),c.GetProperty("weather_code").GetInt32(),
                c.GetProperty("relative_humidity_2m").GetInt32(),c.GetProperty("wind_speed_10m").GetDouble(),
                rain.ValueKind==JsonValueKind.Number?rain.GetDouble():null,Date(d.GetProperty("sunrise")[0]),Date(d.GetProperty("sunset")[0]),
                Enumerable.Range(first,12).Select(i=>new WeatherHour(Date(h.GetProperty("time")[i]),h.GetProperty("temperature_2m")[i].GetDouble(),
                    h.GetProperty("weather_code")[i].GetInt32())).ToArray(),
                Enumerable.Range(0,7).Select(i=>new WeatherDay(Date(d.GetProperty("time")[i]),d.GetProperty("temperature_2m_min")[i].GetDouble(),
                    d.GetProperty("temperature_2m_max")[i].GetDouble(),d.GetProperty("weather_code")[i].GetInt32())).ToArray());
            cancel.ThrowIfCancellationRequested();
            Directory.CreateDirectory(root);
            string file=FileName(root);
            File.WriteAllText(file+".tmp",JsonSerializer.Serialize(result));File.Move(file+".tmp",file,true);
            return result;
        }catch(Exception){return old;}
    }
}
