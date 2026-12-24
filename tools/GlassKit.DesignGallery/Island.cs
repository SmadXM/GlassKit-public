namespace GlassKit.DesignGallery;

partial class Studio
{
    bool paused;
    int track;
    static BitmapSource? Thumb(string path,int size)
    {
        if(!File.Exists(path))return null;
        var image=new BitmapImage();
        image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
        image.DecodePixelWidth=size;image.UriSource=new Uri(path);image.EndInit();image.Freeze();
        return image;
    }
    static string Photo(int n)=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),$"Web/Wallpaper/ThemeC/img{n}.jpg");
    static Brush Picture(int n)=>new ImageBrush((ImageSource?)Thumb(Photo(n),256)??Wallpaper.Create(2)) { Stretch=Stretch.UniformToFill };

    Grid Island()
    {
        if(State is >=4 and <=6)
        {
            string[] glyphs=["head","mic","clock"];
            var text=L("Наушники подключены|Микрофон активен|Таймер   04:32","Headphones connected|Microphone active|Timer   04:32");
            return K.GlassSurface(Row((32,K.Icon(glyphs[State-4],18,K.Accent)),(0,K.Label(text[State-4],13,K.Text,500))),218,14,10);
        }
        var canvas=new Canvas { ClipToBounds=true };
        var background=K.GlassSurface(canvas,332,22,1);
        var shell=new Grid { Width=350,Height=130 };
        background.VerticalAlignment=VerticalAlignment.Top;
        shell.Children.Add(background);
        string[] titles=["Low Tide","Northern Air","Daybreak"];
        var cover=new Border { Background=Picture(29+track),CornerRadius=new CornerRadius(10) };
        var title=K.Label(titles[track],15,K.Text,600);
        var artist=K.Label("Mira Vale",12,K.Secondary);
        var play=K.GlassIconButton(paused?"play":"pause",paused?T("Играть","Play"):T("Пауза","Pause"),()=>{paused=!paused;Refresh();},18);
        var prev=K.GlassIconButton("back",T("Назад","Previous"),()=>{track=(track+2)%3;Refresh();});
        var next=K.GlassIconButton("next",T("Далее","Next"),()=>{track=(track+1)%3;Refresh();});
        var time=K.Label("1:16",11,K.Secondary);
        var left=K.Label("−2:08",11,K.Secondary);
        var bar=new Border { CornerRadius=new CornerRadius(2),Background=K.Track,Height=4,
            Child=new Border { Width=84,HorizontalAlignment=HorizontalAlignment.Left,Background=K.Accent,CornerRadius=new CornerRadius(2) } };
        var volume=Row((30,K.Icon("sound",20)),(0,K.Slider(T("Громкость","Volume"),65,_=>{})),(46,K.Label("  65%",14,K.Text,600)));
        volume.Width=238;
        void At(FrameworkElement element,double x,double y,double opacity=1)
        {
            if(element.Parent==null)canvas.Children.Add(element);
            Canvas.SetLeft(element,x);Canvas.SetTop(element,y);
            element.Opacity=opacity; element.IsHitTestVisible=opacity>.9;
            element.Visibility=opacity<=.001?Visibility.Hidden:Visibility.Visible;
        }
        // A single continuous geometry. Reuse the artwork and controls across poses.
        void Pose(double visible,double music,double expanded,double sound)
        {
            double w=188+88*music+62*expanded+78*sound;
            double h=40+32*music+36*expanded+16*sound;
            background.Width=w;background.Height=h;background.Opacity=visible;
            background.RenderTransform=new TranslateTransform(0,8*(visible-1));
            background.IsHitTestVisible=visible>.95;
            background.Visibility=visible<.001?Visibility.Hidden:Visibility.Visible;
            foreach(Border layer in background.Children.OfType<Border>())layer.CornerRadius=new CornerRadius(14+6*music+4*expanded);
            double size=26+22*music+6*expanded;
            cover.Width=cover.Height=size;
            cover.CornerRadius=new CornerRadius(8+5*music);
            double mediaOpacity=1-Smooth(sound/.45);
            double volumeOpacity=Smooth((sound-.53)/.47);
            At(cover,6+6*music+3*expanded,6+5*music+3*expanded,mediaOpacity);
            title.FontSize=13+2*music;
            At(title,42+30*music+12*expanded,10+5*music+4*expanded,mediaOpacity);
            At(artist,72+12*expanded,38+4*expanded,music*mediaOpacity);
            At(play,w-40-8*music-16*expanded,3+16*music+6*expanded,mediaOpacity);
            At(prev,w-95,24,expanded);At(next,w-33,24,Smooth((expanded-.44)/.56));
            bar.Width=204;
            At(time,18,78,expanded);At(bar,60,84,expanded);At(left,279,78,expanded);
            At(volume,(w-238)/2,(h-32)/2,volumeOpacity);
        }
        duration=6.4;
        timeline=t=>{
            double S(double start,double length)=>Smooth((t-start)/length);
            Pose(S(.15,.32)-S(5.85,.35),S(.86,.42)-S(3.7,.45),
                S(2.0,.48)-S(3.58,.4),S(3.70,.45)-S(4.88,.42));
        };
        Pose(State==7?0:1,State is 0 or 2?1:0,State==2?1:0,State==3?1:0);
        return shell;
    }

    readonly List<int> files=[29,31,28];
    Grid Drop()
    {
        if(State==6)return new Grid();
        if(State==1)
        {
            var pile=new Canvas { Width=66, Height=34 };
            for(int i=0;i<files.Count;i++)
            {
                var thumb=new Border { Width=32,Height=32,Background=Picture(files[i]),BorderBrush=K.Raised,
                    BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7) };
                Canvas.SetLeft(thumb,i*14);pile.Children.Add(thumb);
            }
            return K.GlassSurface(Row((72,pile),(0,K.Label(T("Файлы","Files")+"  ·  "+files.Count,14,K.Text,600)),
                (32,K.GlassIconButton("down",T("Открыть","Open"),()=>{State=0;Refresh();}))),210,18,10);
        }
        var content=Stack(Row((0,K.Label(T("Файловая полка","File shelf"),16,K.Text,600)),
            (32,K.GlassIconButton("down",T("Свернуть","Collapse"),()=>{State=1;Refresh();}))),Gap(8));
        if(State==5)content.Children.Add(K.GlassNotification(T("Файл недоступен","File unavailable"),true));
        else if(State is 2 or 4 || files.Count==0)
        {
            var hint=K.Label(State==2?T("Отпустите, чтобы добавить","Release to add"):T("Перетащите файлы сюда","Drop files here"),14);
            hint.HorizontalAlignment=HorizontalAlignment.Center;
            var zone=K.GlassCard(Stack(Gap(10),K.Icon("drop",24,K.Accent),Gap(8),hint,Gap(10)));
            if(State==2){zone.BorderBrush=K.Accent;zone.BorderThickness=new Thickness(1.5);zone.Background=K.Track;}
            content.Children.Add(zone);
        }
        else
        {
            foreach(var n in files)
            {
                var file=new FileInfo(Photo(n));
                var meta=file.Exists?$"JPEG   ·   {file.Length/1024:N0} "+T("КБ","KB"):T("Нет файла","Missing file");
                var thumb=new Border { Background=Picture(n),Height=40,Width=48,CornerRadius=new CornerRadius(8) };
                var row=Row((48,thumb),(12,Gap(0)),(0,Stack(K.Label(file.Name,14,K.Text,500),K.Label(meta,12,K.Secondary))),
                    (32,K.GlassIconButton("close",T("Убрать ","Remove ")+file.Name,()=>{files.Remove(n);Refresh();},16)));
                content.Children.Add(Stack(Gap(6),row,Gap(6)));
                if(State==3 && n==files[0] && K.Motion)row.Loaded+=(_,_)=>row.BeginAnimation(UIElement.OpacityProperty,Curve(0,1,190));
            }
            if(State==3)content.Children.Add(Stack(Gap(8),K.GlassNotification(T("Файл добавлен","File added"))));
        }
        var surface=K.GlassSurface(content,324);
        var hintText=K.Label(T("Демо · Добавить образец","Demo · Add a sample"),14);
        hintText.HorizontalAlignment=HorizontalAlignment.Center;
        var drag=K.GlassCard(Stack(Gap(12),K.Icon("drop",24,K.Accent),Gap(10),hintText,Gap(12)));
        drag.Background=K.Raised;drag.BorderThickness=new Thickness(1);drag.BorderBrush=K.Accent;
        drag.Margin=new Thickness(8);drag.Visibility=Visibility.Collapsed;drag.IsHitTestVisible=false;
        surface.Children.Add(drag);
        surface.AllowDrop=true;
        surface.PreviewDragOver+=(_,e)=>{
            drag.Visibility=Visibility.Visible;
            e.Effects=DragDropEffects.Copy & e.AllowedEffects;
            e.Handled=true;
        };
        surface.DragLeave+=(_,_)=>drag.Visibility=Visibility.Collapsed;
        surface.Drop+=(_,e)=>{
            e.Handled=true;
            drag.Visibility=Visibility.Collapsed;
            // Deliberately use a local demo thumbnail. Never read or move the dragged file.
            if(State==4)files.Clear();
            int sample=Enumerable.Range(28,4).FirstOrDefault(i=>!files.Contains(i),files.LastOrDefault(29));
            files.Remove(sample);
            files.Insert(0,sample);
            State=3;Refresh();
        };
        return surface;
    }
}
