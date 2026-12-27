using System;
using System.Collections.Generic;

namespace GlassKit.Workspace;

/// <summary>Source-only policy and thumbnail-lifetime tests. No desktop or real previews.</summary>
internal static class OverviewReview
{
    internal static void Checks(Action<string,bool> check)
    {
        check("overview invocation is explicit and preserves --show",
            OverviewPolicy.IsOverview(["--overview"])&&!OverviewPolicy.IsOverview(["--show"])&&
            !OverviewPolicy.IsOverview([])&&!OverviewPolicy.IsOverview(["--overview","extra"]));
        check("adaptive 1-5 columns and wide content cap",
            OverviewPolicy.Columns(360)==1&&OverviewPolicy.Columns(770)==3&&OverviewPolicy.Columns(1480)==5&&
            OverviewPolicy.Columns(3440)==5&&OverviewPolicy.Columns(double.NaN)==1);
        check("balanced 8 windows on ultrawide uses four equal-width columns, not 5+3",OverviewPolicy.LayoutColumns(1480,8)==4&&OverviewPolicy.LayoutColumns(1480,12)==4&&OverviewPolicy.LayoutColumns(1480,9)==5);
        var roomy=OverviewPolicy.Metrics(1480,8);var compact=OverviewPolicy.Metrics(300,8);var single=OverviewPolicy.Metrics(1480,1);
        check("responsive preview/card dimensions preserve 12 DIP spacing and cap single width",roomy is {Columns:4,GridWidth:1480,PreviewHeight:187,CardHeight:256}&&compact is {Columns:1,GridWidth:300,PreviewHeight:147,CardHeight:216}&&single.GridWidth==372);
        check("neutral icon monograms do not use fake application identity",OverviewPolicy.Monogram("Code.exe")=="CO"&&OverviewPolicy.Monogram("Music.exe")=="MU"&&OverviewPolicy.Monogram("---.exe")=="?");
        check("arrow focus remains in same row or nearest column of partial last row",
            OverviewPolicy.Next(7,3,3,1,0)==4&&OverviewPolicy.Next(7,2,3,1,0)==2&&
            OverviewPolicy.Next(7,5,3,0,1)==6&&OverviewPolicy.Next(7,6,3,0,-1)==3&&
            OverviewPolicy.Next(0,0,3,1,0)==-1&&OverviewPolicy.Next(7,-1,3,0,1)==0);
        var wide=new OverviewRect(0,30,3440,1400);
        check("3440x1440 work area exactly centered at 100/150/200 simulated DPI",
            OverviewPolicy.Center(wide,1)==new OverviewRect(945,255,2495,1175)&&
            OverviewPolicy.Center(wide,1.5)==new OverviewRect(557,54,2882,1376)&&
            OverviewPolicy.Center(wide,2)==new OverviewRect(170,62,3270,1368));
        check("mixed-DPI secondary negative coordinates fit its own work area",
            OverviewPolicy.Center(new(-1920,40,0,1080),1.5)==new OverviewRect(-1896,64,-24,1056));
        check("invalid monitor scale refuses placement",!OverviewPolicy.Center(wide,double.NaN).Valid);
        check("Esc only restores a still-valid original when Overview owns foreground",
            OverviewPolicy.MayRestore(true,true)&&!OverviewPolicy.MayRestore(false,true)&&!OverviewPolicy.MayRestore(true,false));
        var r=new OverviewRect(100,50,400,250); // a client rect, not screen coordinates
        check("preview fits letterbox without exceeding cell",OverviewPolicy.Aspect(r,1920,1080)==new OverviewRect(100,66,400,234));
        check("only entirely visible cell gets a native thumbnail",
            OverviewPolicy.Visible(r,new(0,0,500,500))&&!OverviewPolicy.Visible(r,new(0,75,500,500))&&
            !OverviewPolicy.Visible(default,new(0,0,500,500)));
        check("invalid source dimensions never get an invented thumbnail",!OverviewPolicy.Aspect(r,0,200).Valid);
        var press=new OverviewPressGate();
        press.Begin(10);
        check("valid pointer press consumed once",!press.RejectUp(10)&&press.Consume(10));
        press.Begin(11);
        check("layout change cancels mouse-up and retained marker rejects late click",press.RejectUp(12)&&!press.Consume(12)&&press.Consume(12));
        press.Begin(13);press.LostCapture(true);
        check("lost capture while pressed invalidates even unchanged layout",press.RejectUp(13)&&!press.Consume(13));
        press.Begin(14);press.LostCapture(true);press.ResetForKeyboard();
        check("explicit keyboard action resets old cancelled press",press.Consume(14));
        var api=new Api();
        using(var lease=new OverviewThumbnail(api))
        {
            check("stale window registration refused",!lease.Present(1,2,r,false)&&api.Registered==0);
            check("one relationship across resize",lease.Present(1,2,r,true)&&lease.Present(1,2,new(0,0,400,180),true)&&lease.Active&&api.Registered==1&&api.Updated==2);
            check("hidden/recycled relationship unregistered exactly once",!lease.Present(1,2,default,true)&&!lease.Active&&api.Released==1);
            lease.Clear();check("clear is idempotent",api.Released==1);
            api.SizeOk=false;
            check("size failure releases newly registered relationship",!lease.Present(1,3,r,true)&&api.Released==2);
            api.SizeOk=true;api.UpdateOk=false;
            check("update failure releases relationship",!lease.Present(1,3,r,true)&&api.Released==3);
            api.UpdateOk=true;api.RegisterOk=false;
            check("native registration refused has no invented relation",!lease.Present(1,3,r,true)&&api.Released==3);
            api.RegisterOk=true;
            check("source identity change replaces old relation",lease.Present(1,3,r,true)&&lease.Present(1,4,r,true)&&api.Released==4);
        }
        check("close releases final relationship",api.Released==5&&api.Active.Count==0);
    }
    sealed class Api:IOverviewThumbnailApi
    {
        internal readonly HashSet<nint> Active=[];
        internal int Registered,Released,Updated;
        internal bool SizeOk=true,UpdateOk=true,RegisterOk=true;
        public bool Register(nint dest,nint source,out nint value)
        {value=RegisterOk?++Registered:0;if(value!=0)Active.Add(value);return RegisterOk;}
        public bool Size(nint handle,out int width,out int height)
        {width=1920;height=1080;return SizeOk&&Active.Contains(handle);}
        public bool Update(nint handle,OverviewRect rect){Updated++;return UpdateOk&&Active.Contains(handle)&&rect.Valid;}
        public void Release(nint handle){if(!Active.Remove(handle))throw new InvalidOperationException("double/unowned unregister");Released++;}
    }
}
