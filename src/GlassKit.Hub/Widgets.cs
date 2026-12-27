using System.Net.Http;
using System.Text.Json;

namespace GlassKit.Hub;

sealed partial class Hub
{
    static readonly HttpClient geocoder=new(){Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=65536};
    FrameworkElement WidgetsPage(){
        var o=WidgetOptions.Load(SharedLook.Root);
        var results=Stack();
        void Save(WidgetOptions next){
            try{
                o=next.Save(SharedLook.Root,o);CenterLink.Signal(CenterLink.WidgetChange);RenderPage();
            }catch(Exception){MessageBox.Show(this,"Не удалось сохранить параметры виджетов.");}
        }
        TextBox Input(string label,string text)=>new(){Text=text,ToolTip=label,MaxLength=80,FontSize=14,
            VerticalContentAlignment=VerticalAlignment.Center,Height=34,Foreground=kit.Text,Background=kit.Inset,
            CaretBrush=kit.Text,Padding=new(8,0,8,0),BorderBrush=kit.Edge};
        var city=Input("Населённый пункт",o.City);
        var point=Input("Широта, долгота",o.Point??"");
        async void Find(){
            string term=city.Text.Trim();if(term.Length<2)return;
            results.Children.Clear();results.Children.Add(T("Поиск…",13,kit.Muted));
            try{
                var buffer=await geocoder.GetByteArrayAsync("https://geocoding-api.open-meteo.com/v1/search?count=4&language=ru&name="+Uri.EscapeDataString(term));
                if(term!=city.Text.Trim())return;
                using var doc=JsonDocument.Parse(buffer);
                results.Children.Clear();
                if(doc.RootElement.TryGetProperty("results",out var matches))
                    foreach(var place in matches.EnumerateArray()){
                        string name=place.GetProperty("name").GetString()!;
                        var latitude=place.GetProperty("latitude").GetDouble();
                        var longitude=place.GetProperty("longitude").GetDouble();
                        string coords=FormattableString.Invariant($"{latitude:F2},{longitude:F2}");
                        string region=place.TryGetProperty("admin1",out var area)?area.GetString()??"":"";
                        results.Children.Add(kit.Button($"{name} · {region} · {coords}",()=>Save(o with{City=name,Point=coords}),"Ghost",32));
                    }
                if(results.Children.Count==0)results.Children.Add(T("Место не найдено"));
            }catch(Exception){results.Children.Clear();results.Children.Add(T("Поиск недоступен. Можно указать координаты вручную."));}
        }
        var weather=Stack(T("Погода",16,null,600),kit.WeatherCredits(),Gap(8),
            T("Название города отправляется при поиске, координаты — при обновлении прогноза.",12,kit.Secondary),
            Gap(10),Row((105,T("Город")),(0,city),(8,Gap(1)),(110,kit.Button("Найти",Find))),results,kit.WeatherCredits(geocoding:true),Gap(7),
            Row((105,T("Координаты")),(0,point),(8,Gap(1)),(110,kit.Button("Применить",()=>{
                string coords=point.Text.Trim();
                if(coords!=""&&Forecast.Url(coords)==null){MessageBox.Show(this,"Формат координат — 55.03,82.92");return;}
                Save(o with{Point=coords,City=city.Text.Trim()});
            }))),Gap(9),Toggle("Фаренгейт вместо Цельсия",o.Fahrenheit,v=>Save(o with{Fahrenheit=v})),
            Toggle("Ощущаемая температура",o.Feels,v=>Save(o with{Feels=v})));
        var compact=Toggle("Компактная погода",!o.Wide.Contains("weather"),small=>Save(o with{Wide=small?o.Wide.Except(["weather"]).ToArray():o.Wide.Append("weather").Distinct().ToArray()}));
        weather.Children.Add(Gap(7));weather.Children.Add(compact);
        var choices=Stack();
        string[] labels=["Погода","Процессор","Видеокарта","Память","Видеопамять","Сеть","Накопители","Батарея при наличии"];
        foreach(var key in o.Order){
            choices.Children.Add(Toggle(labels[Array.IndexOf(WidgetOptions.Keys,key)],!o.Hidden.Contains(key),on=>
                Save(o with{Hidden=on?o.Hidden.Except([key]).ToArray():o.Hidden.Append(key).ToArray()})));
        }
        var dock=Stack(Toggle("Glass Widgets",o.Enabled,v=>Save(o with{Enabled=v})),
            Toggle("Температура в Widget Dock",o.DockTemperature,v=>Save(o with{DockTemperature=v})),
            Toggle("Подпись в Widget Dock",o.CompactDescription,v=>Save(o with{CompactDescription=v})));
        return Stack(Box(dock,14),Gap(12),Box(weather,14),Gap(12),Box(choices,14),Gap(12),
            Row((0,kit.Button("Расположение Dock",()=>Navigate(7))),(8,Gap(1)),(0,kit.Button("Сбросить настройки",()=>Save(new())))));
    }
}
