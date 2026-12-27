namespace GlassKit.Dock;

// Explorer owns its flyout. Keep our normal anchor fixed and temporarily yield
// only our overlapping ordinary tray. Never move or rehost the native HWND.
static class OverflowPlacement{
    internal static bool Intersects(int center,int bottom,int width,int height,double scale,Rect? popup){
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
        OverflowHandoff.Review(check);
        check("Mac ignores queued lower side sensors; Windows retains all three edges",Dock.FloatingEdgeAllowed(true,0)&&!Dock.FloatingEdgeAllowed(true,1)&&!Dock.FloatingEdgeAllowed(true,2)&&Enumerable.Range(0,3).All(i=>Dock.FloatingEdgeAllowed(false,i)));
        var fly=new Rect(1550,798,1870,1064);
        check("ordinary tray intersects only verified overlapping native bounds",Intersects(1740,1060,240,52,1,fly));
        check("close, adjacent and off-monitor native bounds do not overlap",
            !Intersects(1740,1060,240,52,1,null)&&!Intersects(1740,1060,240,52,1,new(1300,600,1620,1010))&&!Intersects(1740,1060,240,52,1,new(-420,800,-100,1070)));
        var leftPopup=new Rect(-500,650,-12,951);
        check("negative-origin monitor at 175 percent; overlap detected in physical pixels",Intersects(-260,940,240,52,1.75,leftPopup));
        check("whole-strip overlap still detected",Intersects(1740,1060,240,52,1,new(0,0,1920,1080)));
        check("edge contact, invalid sizes and invalid DPI do not overlap",
            !Intersects(1740,1060,240,52,1,new(1500,800,1620,1064))&&!Intersects(1740,1060,240,52,1,new(1550,800,1550,1064))&&
            !Intersects(1740,1060,0,52,1,fly)&&!Intersects(1740,1060,240,52,double.NaN,fly));
        var screen=new Rect(0,0,1920,1080);
        var below=new Rect(1600,1064,1870,1080);
        check("native popup covering only the bottom pixel sensor leaves pill at normal anchor but blocks wake",
            !Intersects(1740,1060,240,52,1,below)&&WakeCollides(1740,240,1,screen,below));
        check("sensor stays available when native popup is elsewhere or closes",
            !WakeCollides(1740,240,1,screen,null)&&!WakeCollides(1740,240,1,screen,new(1550,798,1870,1064))&&
            !WakeCollides(1740,240,1,screen,new(-500,1064,-12,1080)));
        check("foreign or unidentified window cannot become an overflow action target",
            Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",103,103)&&
            !Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",104,103)&&
            !Overflow.MatchesIdentity("UnrelatedWindow",103,103)&&!Overflow.MatchesIdentity("TopLevelWindowForOverflowXamlIsland",0,0));
    }
}
