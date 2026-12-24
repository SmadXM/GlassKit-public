namespace GlassKit.Dock;

// Explorer owns its flyout. Keep our normal anchor fixed and temporarily yield
// only our overlapping ordinary tray. Never move or rehost the native HWND.
static class OverflowPlacement{
    internal static bool Suspends(int center,int bottom,int width,int height,double scale,Rect? popup){
        if(popup is not {} p||p.Width<=0||p.Height<=0||width<=0||height<=0||scale<=0||!double.IsFinite(scale))return false;
        int w=(int)Math.Ceiling(width*scale),h=(int)Math.Ceiling(height*scale),left=center-w/2;
        var t=new Rect(left,bottom-h,left+w,bottom);
        return t.R>p.L&&t.L<p.R&&t.B>p.T&&t.T<p.B;
    }
    internal static bool WakeCollides(int center,int width,double scale,Rect screen,Rect? popup){
        if(popup is not {} p||p.Width<=0||p.Height<=0||width<=0||scale<=0||!double.IsFinite(scale))return false;
        int half=(int)Math.Round(width*scale/2),left=Math.Max(screen.L,center-half),right=Math.Min(screen.R,center+half);
        return right>left&&screen.B>screen.T&&right>p.L&&left<p.R&&screen.B>p.T&&screen.B-1<p.B;
    }
    internal static void Review(Action<string,bool> check){
        var fly=new Rect(1550,798,1870,1064);
        check("ordinary tray suspends only on verified overlapping native bounds",Suspends(1740,1060,240,52,1,fly));
        check("close, adjacent and off-monitor native bounds do not suspend",
            !Suspends(1740,1060,240,52,1,null)&&!Suspends(1740,1060,240,52,1,new(1300,600,1620,1010))&&!Suspends(1740,1060,240,52,1,new(-420,800,-100,1070)));
        var leftPopup=new Rect(-500,650,-12,951);
        check("negative-origin monitor at 175 percent; overlapping native bounds suspend",Suspends(-260,940,240,52,1.75,leftPopup));
        check("enormous popup still yields only our tray",Suspends(1740,1060,240,52,1,new(0,0,1920,1080)));
        check("edge contact, invalid sizes and invalid DPI do not suspend",
            !Suspends(1740,1060,240,52,1,new(1500,800,1620,1064))&&!Suspends(1740,1060,240,52,1,new(1550,800,1550,1064))&&
            !Suspends(1740,1060,0,52,1,fly)&&!Suspends(1740,1060,240,52,double.NaN,fly));
        var screen=new Rect(0,0,1920,1080);
        var below=new Rect(1600,1064,1870,1080);
        check("native popup covering only the bottom pixel sensor leaves pill at normal anchor but blocks wake",
            !Suspends(1740,1060,240,52,1,below)&&WakeCollides(1740,240,1,screen,below));
        check("sensor stays available when native popup is elsewhere or closes",
            !WakeCollides(1740,240,1,screen,null)&&!WakeCollides(1740,240,1,screen,new(1550,798,1870,1064))&&
            !WakeCollides(1740,240,1,screen,new(-500,1064,-12,1080)));
        check("foreign or unidentified window cannot become an overflow action target",
            Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",103,103)&&
            !Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",104,103)&&
            !Overflow.MatchesIdentity("UnrelatedWindow",103,103)&&!Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",0,0));
    }
}
