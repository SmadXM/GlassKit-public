using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace GlassKit.Design;

/// <summary>Fixed, reviewable attribution destinations, never provider data or user text.</summary>
public static class WeatherReferences
{
    public static readonly Uri Provider=new("https://open-meteo.com/en/license");
    public static readonly Uri License=new("https://creativecommons.org/licenses/by/4.0/");
    public static readonly Uri GeoNames=new("https://www.geonames.org/");
    // Called only by an explicit accessible link action. No network request or
    // browser process is started by displaying the attribution controls.
    public static bool Open(Uri address){
        if(address!=Provider&&address!=License&&address!=GeoNames)return false;
        try{Process.Start(new ProcessStartInfo(address.AbsoluteUri){UseShellExecute=true})?.Dispose();return true;}
        catch(System.ComponentModel.Win32Exception){return false;}
        catch(InvalidOperationException){return false;}
    }
}

public partial class Kit
{
    // The attribution buttons are deliberately not nested inside the clickable
    // forecast tile, so mouse/keyboard users cannot accidentally launch a URL
    // while trying to open a forecast (or vice versa).
    public WrapPanel WeatherCredits(bool geocoding=false,bool compact=false,Action<Uri>? navigate=null){
        var row=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(row,geocoding?"Источники поиска мест и лицензия":"Источник прогноза и лицензия");
        if(!compact)row.Children.Add(Label(geocoding?"Места:":"Данные:",11,Secondary));
        void Link(string text,Uri address,string description){
            var label=Label(text,11,Accent,500);label.TextDecorations=TextDecorations.Underline;
            var b=Button(text,()=>{if(navigate!=null)navigate(address);else WeatherReferences.Open(address);},"Icon",22,label);
            b.Padding=new Thickness(3,0,3,0);b.Foreground=Accent;b.Cursor=Cursors.Hand;b.Tag=address;
            b.ToolTip=Tip(description+"\n"+address.AbsoluteUri);
            AutomationProperties.SetHelpText(b,description+" "+address.AbsoluteUri);
            row.Children.Add(b);
        }
        string adapted=geocoding?"Поиск мест через Open-Meteo; координаты округлены GlassKit.":"Данные прогноза Open-Meteo; единицы, округление и подписи адаптированы GlassKit.";
        Link("Open-Meteo",WeatherReferences.Provider,adapted);
        if(geocoding){row.Children.Add(Label("·",11,Secondary));Link("GeoNames",WeatherReferences.GeoNames,"Источник базы географических названий GeoNames.");}
        row.Children.Add(Label("·",11,Secondary));
        Link("CC BY 4.0",WeatherReferences.License,"Лицензия данных Creative Commons Attribution 4.0.");
        return row;
    }
}
