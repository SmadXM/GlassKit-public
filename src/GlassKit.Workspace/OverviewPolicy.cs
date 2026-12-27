using System;
using System.IO;

namespace GlassKit.Workspace;

/// <summary>Geometry is in physical client pixels; never convert viewport coordinates into desktop capture.</summary>
internal readonly record struct OverviewRect(int L,int T,int R,int B)
{
    internal int W=>R-L;
    internal int H=>B-T;
    internal bool Valid=>R>L&&B>T&&L is >=-65536 and <=65536&&T is >=-65536 and <=65536&&W is >0 and <=65536&&H is >0 and <=65536;
}
internal readonly record struct OverviewMetrics(int Columns,double GridWidth,double CardHeight,double PreviewHeight);
internal static class OverviewPolicy
{
    internal static bool IsOverview(string[] args)=>args is ["--overview"];
    internal const int MaxWindows=120;
    internal const double MaxContentDip=1480;
    internal static int Columns(double width)=>!double.IsFinite(width)||width<0?1:Math.Clamp((int)Math.Floor((Math.Min(width,MaxContentDip)+12)/248),1,5);
    internal static int LayoutColumns(double width,int count)
    {
        if(count<=0)return 1;
        int max=Columns(width),n=Math.Min(count,MaxWindows),rows=(n+max-1)/max;
        return Math.Clamp((n+rows-1)/rows,1,max);
    }
    internal static OverviewMetrics Metrics(double width,int count)
    {
        double available=double.IsFinite(width)&&width>0?Math.Min(width,MaxContentDip):248;
        int columns=LayoutColumns(available,count);
        double grid=Math.Min(available,columns*372d),cell=grid/columns;
        double preview=Math.Clamp(Math.Round((cell-38)*9/16),104,188);
        return new(columns,grid,preview+69,preview);
    }
    internal static string Monogram(string appName)
    {
        string name=Path.GetFileNameWithoutExtension(appName)??string.Empty;string mark="";
        foreach(char c in name)if(char.IsLetterOrDigit(c)){mark+=char.ToUpperInvariant(c);if(mark.Length==2)break;}
        return mark.Length==0?"?":mark;
    }
    internal static int Next(int count,int current,int columns,int dx,int dy)
    {
        if(count<=0)return -1;
        if(current<0||current>=count)return 0;
        columns=Math.Max(1,columns);int row=current/columns,col=current%columns;
        if(dx is -1 or 1)
        {
            int target=current+dx;
            return target>=0&&target<count&&target/columns==row?target:current;
        }
        if(dy is -1 or 1)
        {
            int start=(row+dy)*columns;
            return start>=0&&start<count?Math.Min(start+col,count-1):current;
        }
        return current;
    }
    internal static bool MayRestore(bool ownForeground,bool originalEligible)=>ownForeground&&originalEligible;
    internal static OverviewRect Center(OverviewRect work,double scale)
    {
        if(!work.Valid||!double.IsFinite(scale)||scale<.5||scale>8)return default;
        int gap=(int)Math.Ceiling(16*scale);
        int w=Math.Min(Math.Max(1,work.W-gap*2),(int)Math.Ceiling((MaxContentDip+70)*scale));
        int h=Math.Min(Math.Max(1,work.H-gap*2),(int)Math.Ceiling(920*scale));
        int x=work.L+(work.W-w)/2,y=work.T+(work.H-h)/2;
        return new(x,y,x+w,y+h);
    }
    internal static bool Visible(OverviewRect cell,OverviewRect viewport)=>cell.Valid&&viewport.Valid&&cell.L>=viewport.L&&cell.T>=viewport.T&&cell.R<=viewport.R&&cell.B<=viewport.B;
    internal static OverviewRect Aspect(OverviewRect bounds,int width,int height)
    {
        if(!bounds.Valid||width<=0||height<=0)return default;
        double scale=Math.Min((double)bounds.W/width,(double)bounds.H/height);
        int w=Math.Min(bounds.W,(int)Math.Floor(width*scale)),h=Math.Min(bounds.H,(int)Math.Floor(height*scale));
        if(w<=0||h<=0)return default;
        int x=bounds.L+(bounds.W-w)/2,y=bounds.T+(bounds.H-h)/2;
        return new(x,y,x+w,y+h);
    }
}
// A cancelled gesture remains invalid until its possible routed Click is consumed.
internal sealed class OverviewPressGate
{
    bool started,cancelled;
    int epoch;
    internal void Begin(int generation){started=true;cancelled=false;epoch=generation;}
    internal bool RejectUp(int generation){if(started&&(cancelled||epoch!=generation)){cancelled=true;return true;}return false;}
    internal void LostCapture(bool stillPressed){if(started&&stillPressed)cancelled=true;}
    internal void ResetForKeyboard(){started=cancelled=false;}
    internal bool Consume(int generation)
    {
        bool accepted=!started||(!cancelled&&epoch==generation);started=cancelled=false;return accepted;
    }
}
internal interface IOverviewThumbnailApi
{
    bool Register(nint dest,nint source,out nint value);
    bool Size(nint handle,out int width,out int height);
    bool Update(nint handle,OverviewRect rect);
    void Release(nint handle);
}
/// <summary>Owned relation only; never owns or changes either HWND.</summary>
internal sealed class OverviewThumbnail(IOverviewThumbnailApi api):IDisposable
{
    nint handle,dest,source;
    internal bool Active=>handle!=0;
    internal bool Present(nint destination,nint target,OverviewRect cell,bool eligible)
    {
        if(!eligible||destination==0||target==0||destination==target||!cell.Valid){Clear();return false;}
        if(destination!=dest||target!=source)Clear();
        if(handle==0)
        {
            if(!api.Register(destination,target,out var value)||value==0)return false;
            handle=value;dest=destination;source=target;
        }
        if(!api.Size(handle,out int w,out int h)){Clear();return false;}
        var rect=OverviewPolicy.Aspect(cell,w,h);
        if(!rect.Valid||!api.Update(handle,rect)){Clear();return false;}
        return true;
    }
    internal void Clear()
    {
        nint owned=handle;handle=dest=source=0;
        if(owned!=0)api.Release(owned);
    }
    public void Dispose()=>Clear();
}
