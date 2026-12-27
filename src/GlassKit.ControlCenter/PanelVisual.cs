namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // One ambient optical shell, one level of readable control surfaces. No
    // additional gray backing frame around each child. Native/solid fallback
    // is explicit; the preview uses a synthetic gradient, not DWM refraction.
    bool panelNativeBackdrop;
    Brush PanelPlate=>kit.Solid||kit.Style!=GlassStyle.Liquid?kit.CardFill:
        Ink(kit.Dark?"4D212732":"74FFFFFF");
    Brush PanelBadge=>kit.Contrast?SystemColors.ControlBrush:Ink(kit.Dark?"25FFFFFF":"15324254");
    Brush PanelActive=>kit.Contrast?SystemColors.HighlightBrush:Ink(kit.Dark?"3674C7":"1768D3");
    Brush PanelActiveGlyph=>kit.Contrast?SystemColors.HighlightTextBrush:Brushes.White;
    // Keep progress/glyph/metric color stable. Only text links get the
    // stronger reading ink, not sliders, charts, weather icons or toggles.
    Brush PanelLink=>kit.Contrast?kit.Accent:Ink(kit.Dark?"A5D1FF":"0A56B5");
    Brush PanelTextLink=>ReadingLink(kit);
    internal static Brush ReadingLink(Kit kit)=>kit.Contrast?kit.Accent:
        Ink(kit.LiquidReadingInk?(kit.Dark?"D7E8FC":"143B67"):(kit.Dark?"A5D1FF":"0A56B5"));
    double InboxInset=>frame.Padding.Top+frame.Padding.Bottom+2;
    void ApplyPanelVisual(){
        bool backdrop=(reviewMode||panelNativeBackdrop)&&!kit.Solid;
        kit.SetLiquidReadingInk(MacMode&&backdrop);
        frame.Padding=MacMode?new Thickness(14,11,14,11):new Thickness(18,13,18,13);
        frame.CornerRadius=new(MacMode?20:14);
        frame.BorderBrush=kit.Edge;
        frame.Background=PanelBackground(kit,MacMode,backdrop,PanelTextLink);
    }

    // Reading surfaces must not use Clear optical chrome. DWM's real wallpaper
    // sampling is outside WPF; conservatively increase the Regular film only
    // enough to keep the three bare text roles legible on either extreme.
    // No wallpaper read, no new backdrop layer, no global token change.
    internal static Brush PanelBackground(Kit kit,bool macMode,bool backdrop,Brush link){
        if(!backdrop||kit.Solid||kit.Contrast)return kit.Raised;
        if(!macMode||kit.Style!=GlassStyle.Liquid||kit.Shell is not SolidColorBrush film)return kit.Shell;
        var inks=new[]{kit.Text,kit.Secondary,link}.OfType<SolidColorBrush>().Select(b=>b.Color).ToArray();
        if(inks.Length!=3)return kit.Shell;
        var coverage=MinimumReadingCoverage(film.Color,inks);
        if(coverage==film.Color.A)return kit.Shell;
        var fill=new SolidColorBrush(Color.FromArgb(coverage,film.Color.R,film.Color.G,film.Color.B));
        fill.Freeze();return fill;
    }

    static double RelativeLuminance(Color c){
        static double Linear(byte v){double s=v/255d;return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);}
        return .2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B);
    }
    internal static double ModelContrast(Color a,Color b){
        double x=RelativeLuminance(a),y=RelativeLuminance(b);
        return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    internal static Color ComposeReadingFilm(Color film,Color backdrop,int alpha){
        byte Channel(byte a,byte b)=>(byte)Math.Clamp(Math.Round((a*alpha+b*(255-alpha))/255d),0,255);
        return Color.FromRgb(Channel(film.R,backdrop.R),Channel(film.G,backdrop.G),Channel(film.B,backdrop.B));
    }
    internal static byte MinimumReadingCoverage(Color regular,Color[] inks){
        // Keep Regular as the minimum. The extreme pair bounds any RGB
        // channel's composited brightness for these fixed light/dark inks.
        for(int alpha=regular.A;alpha<=255;alpha++){
            var low=ComposeReadingFilm(regular,Colors.Black,alpha);
            var high=ComposeReadingFilm(regular,Colors.White,alpha);
            double darkL=RelativeLuminance(low),lightL=RelativeLuminance(high);
            double min=double.PositiveInfinity;
            foreach(var ink in inks){
                double l=RelativeLuminance(ink);
                // If the ink's luminance falls inside the possible backdrop
                // interval, some backdrop can have contrast 1:1.
                double ratio=l<darkL?(darkL+.05)/(l+.05):l>lightL?(l+.05)/(lightL+.05):1;
                min=Math.Min(min,ratio);
            }
            if(min>=4.5)return (byte)alpha;
        }
        // A nonstandard unreadable ink can't be fixed by more film. Fall back
        // to the maximum regular coverage; never claim it meets the model.
        return 255;
    }
}
