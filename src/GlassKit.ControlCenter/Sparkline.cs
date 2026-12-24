namespace GlassKit.ControlCenter;

sealed class History
{
    internal readonly double?[] Values=new double?[48];
    internal int Index;
    internal void Add(double? sample){Values[Index]=sample;Index=(Index+1)%Values.Length;}
}

sealed class Sparkline(History history,Brush color,Brush track,bool adaptive,bool bar):FrameworkElement
{
    readonly Pen pen=new(color,2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
    internal void Refresh()=>InvalidateVisual();
    protected override void OnRender(DrawingContext dc){
        double w=ActualWidth,h=ActualHeight;
        if(w<6||h<5)return;
        var a=history.Values;
        if(bar){
            double thickness=Math.Min(6,h),top=(h-thickness)/2;
            dc.DrawRoundedRectangle(track,null,new Rect(0,top,w,thickness),thickness/2,thickness/2);
            if(a[(history.Index+a.Length-1)%a.Length] is double pct&&double.IsFinite(pct))
                dc.DrawRoundedRectangle(color,null,new Rect(0,top,w*Math.Clamp(pct/100,0,1),thickness),thickness/2,thickness/2);
            return;
        }
        double baseline=h-2,max=adaptive?Math.Max(1024,a.Max()??0):100;
        dc.DrawRectangle(track,null,new Rect(0,baseline,w,1));
        var trace=new StreamGeometry();var area=new StreamGeometry();
        Point? last=null,start=null;
        using(var line=trace.Open())
        using(var fill=area.Open()){
            void Close(){
                if(last is Point l&&start is Point s){fill.LineTo(new(l.X,baseline),false,false);fill.LineTo(new(s.X,baseline),false,false);}
                start=null;
            }
            for(int i=0;i<a.Length;i++){
                if(a[(history.Index+i)%a.Length] is not double val||!double.IsFinite(val)){Close();continue;}
                Point pt=new(2+(w-4)*i/(a.Length-1),baseline-(baseline-2)*Math.Clamp(val/max,0,1));
                if(start==null){start=pt;line.BeginFigure(pt,false,false);fill.BeginFigure(pt,true,true);}
                else{line.LineTo(pt,true,false);fill.LineTo(pt,true,false);}
                last=pt;
            }
            Close();
        }
        dc.PushOpacity(.18);dc.DrawGeometry(color,null,area);dc.Pop();
        dc.DrawGeometry(null,pen,trace);
        if(a[(history.Index+a.Length-1)%a.Length]!=null&&last is Point p)dc.DrawEllipse(color,null,p,2,2);
    }
}
