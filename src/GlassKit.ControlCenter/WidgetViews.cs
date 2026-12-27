using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    FrameworkElement Sky(int code,int size){
        var group=new DrawingGroup();
        using(var dc=group.Open()){
            var line=new Pen(PanelLink,1.65){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,24,24));
            if(code<=2){
                double x=code==0?12:8;
                dc.DrawEllipse(null,line,new(x,x),4,4);
                for(int i=0;i<8;i++){
                    var d=new Vector(Math.Cos(i*Math.PI/4),Math.Sin(i*Math.PI/4));
                    dc.DrawLine(line,new Point(x,x)+d*6,new Point(x,x)+d*7.5);
                }
            }
            if(code>0){
                dc.DrawGeometry(kit.Inset,line,Geometry.Parse("M 6,16 C 0,16 0,8 6,8 C 8,1 18,3 18,9 C 24,9 24,16 18,16 Z"));
                if(code is 45 or 48)dc.DrawLine(line,new(6,20),new(18,20));
                else if(code>=95)dc.DrawGeometry(PanelLink,null,Geometry.Parse("M 12,13 L 8,20 12,20 10,24 17,17 13,17 16,13 Z"));
                else if(code>=50)for(int i=6;i<=18;i+=6){
                    if(code is >=71 and <=77 or 85 or 86)dc.DrawEllipse(PanelLink,null,new(i,20),1.4,1.4);
                    else dc.DrawLine(line,new(i,19),new(i-1,22));
                }
            }
        }
        return new Image{Source=new DrawingImage(group),Width=size,Height=size};
    }
    // Decorative vector artwork, independent of forecast values. The physical
    // weather code is shown by Sky. Keep the text side clear even on a busy desktop.
    Brush WeatherScene(){
        if(kit.Solid)return kit.Raised;
        if(MacMode)return PanelPlate;
        var art=new DrawingGroup();
        using(var dc=art.Open()){
            dc.DrawRectangle(PanelPlate,null,new Rect(0,0,400,128));
            // Terrain is ambient artwork, not a local blue theme. Every layer takes
            // its colour from the selected material, and never backs dense labels.
            dc.PushOpacity(.16);
            dc.DrawGeometry(kit.Secondary,null,Geometry.Parse("M 65,128 C 145,116 215,52 283,69 S 371,89 400,79 L 400,128 Z"));
            dc.Pop();dc.PushOpacity(.12);
            dc.DrawGeometry(kit.Accent,null,Geometry.Parse("M 0,128 C 126,123 170,74 238,89 S 341,132 400,107 L 400,128 Z"));
            dc.Pop();dc.PushOpacity(.10);
            dc.DrawGeometry(kit.Muted,null,Geometry.Parse("M 0,128 C 83,88 165,98 207,115 S 325,137 400,115 L 400,128 Z"));
            dc.Pop();dc.PushOpacity(.36);
            for(int i=0;i<17;i++){
                double x=150+(i*53)%247,y=8+(i*37)%57;
                dc.DrawEllipse(kit.Text,null,new Point(x,y),.8,.8);
            }
            dc.Pop();
        }
        var brush=new DrawingBrush(art){Stretch=Stretch.Fill};brush.Freeze();return brush;
    }
    FrameworkElement ForecastCredit(bool compact=false){
        var links=kit.WeatherCredits(compact:compact,navigate:reviewMode?(reviewWeatherOpen??(_=>{})):null);
        foreach(var button in links.Children.OfType<Button>()){
            button.Foreground=PanelTextLink;
            if(button.Content is TextBlock label)label.Foreground=PanelTextLink;
        }
        links.Margin=compact?new(4,2,4,0):new(12,2,12,0);return links;
    }
    FrameworkElement WeatherTile(bool compact=false){
        if(weather is not {} f)return kit.GlassCard(Entry("\uE706","Погода",WidgetSettings,
            weatherLoading?"Читаем сохранённый прогноз…":Forecast.Url(layout.Point)==null?"Выбрать город в GlassKit Hub":"Нет прогноза · настройки погоды"));
        var city=string.IsNullOrWhiteSpace(layout.City)?"Погода":layout.City;
        var condition=Forecast.Condition(f.Code);
        var temperature=layout.Degrees(f.Temperature);
        if(compact){
            var compactTile=WidgetButton("Прогноз погоды",new Border{Padding=new(12,8,12,8),CornerRadius=new(12),Background=WeatherScene(),
                Child=Stack(kit.Label(city,13,kit.Text,550),Row((0,kit.Label(temperature,30,kit.Text,550)),(32,Sky(f.Code,28))),kit.Label(condition,13,kit.Text))},()=>VisitWidget("weather"));
            System.Windows.Automation.AutomationProperties.SetHelpText(compactTile,$"{city}, {temperature}, {condition}. Открыть подробный прогноз.");
            return Stack(compactTile,ForecastCredit(true));
        }
        var heading=kit.Label(city,MacMode?15:17,kit.Text,600);
        var reading=kit.Label(temperature,MacMode?42:48,kit.Text,450);
        var description=kit.Label(condition,15,kit.Text,550);
        var summary=Stack(heading,reading,description);
        var daily=f.Days.Length>0?$"Мин. {layout.Degrees(f.Days[0].Low)}   Макс. {layout.Degrees(f.Days[0].High)}":"";
        var supporting=string.Join("   ·   ",new[]{layout.Feels?"Ощущается "+layout.Degrees(f.Feels):"",daily}.Where(x=>x.Length!=0));
        var hero=Stack(Row((0,summary),(8,Gap(1)),(72,Sky(f.Code,64))));
        if(supporting.Length!=0){hero.Children.Add(Gap(4));hero.Children.Add(kit.Label(supporting,13,kit.Secondary));}
        var tileBody=Stack();
        var scene=new Border{Child=hero,Padding=new(MacMode?9:14),CornerRadius=new(16),Background=MacMode&&detail!="weather"?Brushes.Transparent:WeatherScene(),BorderBrush=kit.Edge};
        scene.BorderThickness=new Thickness(kit.Contrast?1:0);tileBody.Children.Add(scene);
        if(f.Hours.Any()){tileBody.Children.Add(Gap(8));tileBody.Children.Add(HourStrip(f.Hours.Take(6)));}
        bool stale=DateTimeOffset.UtcNow-f.Updated>TimeSpan.FromMinutes(45);
        if(stale||detail=="weather"){
            tileBody.Children.Add(Gap(8));
            tileBody.Children.Add(kit.Label($"Обновлено: {f.Updated.LocalDateTime:g}",12,stale?kit.Warning:kit.Secondary));
        }
        tileBody.ToolTip=kit.Tip($"Open-Meteo · {f.Updated.LocalDateTime:g}");
        if(detail=="weather"){tileBody.Children.Add(ForecastCredit());tileBody.Children.Add(kit.Label("Единицы и подписи адаптированы GlassKit.",11,kit.Secondary));return tileBody;}
        UIElement surface=MacMode?new Border{CornerRadius=new(16),Background=PanelPlate,
            BorderBrush=kit.Edge,BorderThickness=new(kit.Contrast?1:0),Padding=new(0,0,0,8),Child=tileBody}:tileBody;
        var tile=WidgetButton("Прогноз погоды",surface,()=>VisitWidget("weather"));
        System.Windows.Automation.AutomationProperties.SetHelpText(tile,$"{city}, {temperature}, {condition}. {supporting}");
        return Stack(tile,ForecastCredit());
    }
    UniformGrid HourStrip(IEnumerable<WeatherHour> hours){
        var strip=new UniformGrid{Columns=6};
        foreach(var h in hours){
            var cell=Stack(kit.Label(h.Time.ToString("HH:mm"),12,kit.Text),Gap(5),Sky(h.Code,17),Gap(4),
                kit.Label(layout.Degrees(h.Degrees),14,null,550));
            foreach(TextBlock text in cell.Children.OfType<TextBlock>())text.TextAlignment=TextAlignment.Center;
            cell.ToolTip=kit.Tip(Forecast.Condition(h.Code));strip.Children.Add(cell);
        }
        return strip;
    }
    void ForecastDetails(StackPanel panel){
        panel.Children.Add(Gap(10));panel.Children.Add(WeatherTile());
        if(weather is not {} f)return;
        panel.Children.Add(kit.GlassCard(HourStrip(f.Hours.Skip(6))));
        var rain=f.Rain is double p?$"{p:0}%":"—";
        panel.Children.Add(Stack(Gap(12),kit.Label($"Осадки в ближайший час  {rain}     Влажность  {f.Humidity}%",13),
            Gap(6),kit.Label($"Ветер  {f.Wind:0.#} км/ч     Восход  {f.Sunrise:t}     Закат  {f.Sunset:t}",13),Gap(14)));
        foreach(var d in f.Days){
            var row=Row((55,kit.Label(d.Time.ToString("ddd"),14,null,560)),(34,Sky(d.Code,17)),
                (0,kit.Label(Forecast.Condition(d.Code),13,kit.Secondary)),
                (46,kit.Label(layout.Degrees(d.Low),14,kit.Secondary)),(42,kit.Label(layout.Degrees(d.High),14,null,600)));
            row.Height=36;panel.Children.Add(row);
        }
        panel.Children.Add(Entry("\uE707","Место и единицы",WidgetSettings));
    }
    void EditWidgets(StackPanel panel){
        var rows=Stack();
        var cards=new List<FrameworkElement>();
        void Move(int from,int to){
            if(to<0||to>=layout.Order.Length||from==to)return;
            var order=layout.Order.ToList();var key=order[from];order.RemoveAt(from);order.Insert(to,key);
            SaveWidgets(layout with{Order=order.ToArray()});
        }
        foreach(string key in layout.Order){
            int index=cards.Count;
            string name=key=="weather"?"Погода":indicators[key].Title;
            bool show=!layout.Hidden.Contains(key),wide=layout.Wide.Contains(key);
            var grip=IconButton("Перетащить","\uE700",()=>{},14);
            grip.Cursor=Cursors.SizeNS;
            var turn=IconButton(show?"Убрать":"Добавить",show?"\uE738":"\uE710",
                ()=>SaveWidgets(layout with{Hidden=show?layout.Hidden.Append(key).ToArray():layout.Hidden.Except([key]).ToArray()}));
            var size=kit.Button(wide?"Широкий":"Малый",()=>SaveWidgets(layout with{
                Wide=wide?layout.Wide.Except([key]).ToArray():layout.Wide.Append(key).ToArray()}),"Ghost",30);
            System.Windows.Automation.AutomationProperties.SetHelpText(size,"Изменить размер: "+name);
            var up=IconButton("Выше","\uE70E",()=>Move(index,index-1),12);
            var down=IconButton("Ниже","\uE70D",()=>Move(index,index+1),12);
            up.IsEnabled=index>0;down.IsEnabled=index<layout.Order.Length-1;
            var row=kit.GlassCard(Row((32,grip),(32,turn),(0,kit.Label(name,13,show?kit.Text:kit.Muted)),(84,size),(31,up),(31,down)),4);
            row.Height=44;row.Margin=new(0,6,0,0);
            cards.Add(row);rows.Children.Add(row);
            int destination=index;double origin=0;
            void Reset(){
                foreach(var c in cards)c.RenderTransform=Transform.Identity;
                row.Background=kit.Inset;Panel.SetZIndex(row,0);
            }
            grip.PreviewMouseLeftButtonDown+=(_,e)=>{
                e.Handled=true;origin=e.GetPosition(rows).Y;destination=index;
                grip.CaptureMouse();Panel.SetZIndex(row,1);row.Background=kit.Raised;
            };
            grip.MouseMove+=(_,e)=>{
                if(!grip.IsMouseCaptured)return;
                double shift=Math.Clamp(e.GetPosition(rows).Y-origin,-index*50,(cards.Count-index-1)*50);
                row.RenderTransform=new TranslateTransform(0,shift);
                int to=index+(int)Math.Round(shift/50);
                if(to==destination)return;
                destination=to;
                for(int i=0;i<cards.Count;i++){
                    if(i==index)continue;
                    double delta=i>index&&i<=to?-50:i<index&&i>=to?50:0;
                    var transform=new TranslateTransform(0,delta);
                    double old=cards[i].RenderTransform.Value.OffsetY;
                    cards[i].RenderTransform=transform;
                    if(kit.Motion)transform.BeginAnimation(TranslateTransform.YProperty,Curve(old,delta,135));
                }
            };
            grip.LostMouseCapture+=(_,_)=>Reset();
            grip.PreviewMouseLeftButtonUp+=(_,e)=>{
                if(!grip.IsMouseCaptured)return;
                e.Handled=true;grip.ReleaseMouseCapture();Move(index,destination);
            };
        }
        panel.Children.Add(rows);panel.Children.Add(Gap(12));
        panel.Children.Add(Row((0,kit.Button("Настройки в Hub",WidgetSettings)),(10,Gap(1)),(0,kit.Button("Стандартный набор",()=>
            SaveWidgets(layout with{Order=WidgetOptions.Keys,Wide=new WidgetOptions().Wide,Hidden=new WidgetOptions().Hidden})))));
    }
}
