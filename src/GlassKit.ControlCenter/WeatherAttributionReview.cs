using System.Windows.Automation;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // Synthetic click injection only in the explicit review path.
    Action<Uri>? reviewWeatherOpen;
    void ReviewWeatherAttribution(string directory){
        static void Require(bool good,string name){if(!good)throw new InvalidOperationException(name);}
        var openedLinks=new List<Uri>();reviewWeatherOpen=openedLinks.Add;
        PrepareWidgetReview();inWidgets=true;inNotifications=false;Width=426;frame.Child=viewport;
        var log=new List<string>();
        try{
            foreach(bool mac in new[]{false,true})foreach(bool compact in new[]{false,true}){
                reviewMacMode=mac;detail="";
                var tile=WeatherTile(compact);Fit(Stack(tile),false);UpdateLayout();
                var links=Children<Button>(tile).Where(b=>b.Tag is Uri).ToArray();
                var provider=links.SingleOrDefault(b=>((Uri)b.Tag).AbsoluteUri=="https://open-meteo.com/en/license");
                var license=links.SingleOrDefault(b=>((Uri)b.Tag).AbsoluteUri=="https://creativecommons.org/licenses/by/4.0/");
                Require(provider!=null&&license!=null&&provider.Focusable&&provider.IsTabStop&&license.Focusable&&license.IsTabStop&&
                    AutomationProperties.GetName(provider).Contains("Open-Meteo",StringComparison.Ordinal)&&AutomationProperties.GetName(license).Contains("CC BY 4.0",StringComparison.Ordinal),"Visible, keyboardable provider and license links beside forecast on every tile");
                var forecast=Children<Button>(tile).Single(b=>AutomationProperties.GetName(b)=="Прогноз погоды");
                Require(!Children<Button>(forecast).Contains(provider!)&&!Children<Button>(forecast).Contains(license!),"Credit controls must be siblings, not nested in forecast navigation button");
                openedLinks.Clear();provider!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));license!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(openedLinks.Select(x=>x.AbsoluteUri).SequenceEqual(["https://open-meteo.com/en/license","https://creativecommons.org/licenses/by/4.0/"])&&detail=="","Explicit links route separately; no external launch in fixture, no unexpected forecast navigation");
                log.Add($"PASS Mac={mac} compact={compact}: provider and license visible, keyboardable, separate routing");
                if(!mac)Record(compact?"WeatherAttributionCompact":"WeatherAttributionWide",directory,"Новосибирск");
            }
            detail="weather";var card=WeatherTile();Fit(Stack(card),false);UpdateLayout();
            Require(Children<Button>(card).Count(b=>b.Tag is Uri)==2,"Detailed forecast credits");Record("WeatherAttributionDetail",directory,"Новосибирск");
            weather=null;var missing=WeatherTile();Fit(Stack(missing),false);UpdateLayout();
            Require(!Children<Button>(missing).Any(b=>b.Tag is Uri),"No invented data or attribution strip when no forecast is displayed");
            openedLinks.Clear();var places=kit.WeatherCredits(geocoding:true,navigate:openedLinks.Add);Fit(Stack(places),false);UpdateLayout();
            var geo=Children<Button>(places).Where(b=>b.Tag is Uri).ToArray();
            Require(geo.Length==3&&geo.All(b=>b.Focusable&&b.IsTabStop)&&geo.Any(b=>((Uri)b.Tag).AbsoluteUri=="https://www.geonames.org/"),"Hub geocoder credits provider, GeoNames and license");
            foreach(var b in geo)b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(openedLinks.Select(x=>x.AbsoluteUri).SequenceEqual(["https://open-meteo.com/en/license","https://www.geonames.org/","https://creativecommons.org/licenses/by/4.0/"]),"Geocoder reference links route only explicit fixed destinations");
            log.Add("PASS shared Hub geocoder credits and fixed explicit links, no geocoder request");
            log.Add("PASS detail and no-data attribution scope");File.WriteAllLines(Path.Combine(directory,"weather-attribution.txt"),log);
        }finally{reviewWeatherOpen=null;reviewMacMode=false;inWidgets=false;detail="";}
    }
}
