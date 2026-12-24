namespace GlassKit.Dock;

sealed partial class Card
{
    internal static void ReviewQuickOptics(string folder){
        const string app=@"C:\Fixtures\Demo.exe",other=@"D:\Fixtures\Demo.exe";
        var active=new AudioLevel(app,62,false,true,"Тестовый выход",null);
        var master=new AudioLevel(":master:",46,false,true,"Общий выход","fixture-output");
        var mic=new MicrophoneControl("fixture-id","Тестовый микрофон",true);
        var tile=new Tile(new(app,"Тестовое приложение",app),[new(0,20,"Окно",app,0,WindowPresence.Open)],true);
        var mixed=tile with{Windows=[tile.Windows[0],new(1,21,"Другое",other)]};
        var result=new List<string>();
        static void Require(bool good,string message){if(!good)throw new InvalidOperationException(message);}
        foreach(var theme in new[]{Theme.Light,Theme.Dark}){
            using var card=new Card(null!,static (_,_)=>{},static _=>{});
            card.actions=false;card.Light=theme==Theme.Light;
            card.Config=new(){Theme=theme,Effects=Effects.Glass,Material=GlassStyle.Liquid,Motion=0,Pins=[]};
            card.Palette=GlassKit.Design.Kit.NativeInk(GlassStyle.Liquid,card.Light,contrast:false);
            card.tile=tile;card.state=new([active],[],Master:master,QuickControls:true,Microphone:mic);card.Layout();
            Require(!card.Items.Any(i=>i.Id is 1 or 2 or 3 or 44 or 45 or 40 or 41 or 42 or 43),
                "Ordinary app must not contain mixer, generic mute, microphone or unmatched playback controls");
            Require(card.Items.Any(i=>i.Id==20&&i.Enabled)&&card.Items.Any(i=>i.Id==30&&i.Enabled),"Window preview and close remain");
            int plainHeight=card.Height;
            card.WriteReviewPng(Path.Combine(folder,$"Native-Dock-AppPreview-{theme}.png"),96);
            card.media=Flags(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused,false,true,true,false,false);
            card.Layout();
            Require(!card.Items.Any(i=>i.Id is >=40 and <=43)&&card.Height==plainHeight,"Ordinary non-Spotify application must not gain generic transport despite synthetic capability flags");
            string spotify=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Spotify","Spotify.exe");
            card.tile=new(new(spotify,"Spotify",app),[tile.Windows[0] with{Path=spotify}],true);
            card.Layout();
            Require(card.Items.Where(i=>i.Id is >=40 and <=43).Select(i=>i.Id).OrderBy(i=>i).SequenceEqual(new[]{41,42}),
                "Verified media row must have exactly the supported Play and Next commands; unsupported Previous is absent");
            Require(card.Height>plainHeight,"Supported media has its own row");
            card.WriteReviewPng(Path.Combine(folder,$"Native-Dock-AppMedia-{theme}.png"),96);
            card.mediaFailed=true;card.Layout();
            Require(!card.Items.Any(i=>i.Id is >=40 and <=43)&&card.Height==plainHeight,"Failed transport hides the row instead of opening a generic player");
            card.mediaFailed=false;card.media=Flags(Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed,true,true,true,true,true);card.Layout();
            Require(!card.Items.Any(i=>i.Id is >=40 and <=43)&&card.Height==plainHeight,"Closed media sessions expose no commands despite stale capability bits");
            card.media=new(false,true,false,false,false,false);card.mediaReady=true;card.Layout();
            Require(!card.Items.Any(i=>i.Id is >=40 and <=44)&&card.Height==plainHeight,"Ambiguous matches must not render generic fallback");
            card.media=default;card.tile=mixed;card.Layout();
            Require(!card.Items.Any(i=>i.Id is 1 or 2 or 3 or >=40 and <=45)&&card.Items.Count(i=>i.Id is 20 or 21)==2,"Mixed window app cannot expose audio controls");
            card.tile=tile;card.actions=true;card.Layout();
            Require(!card.Items.Any(i=>i.Id is 1 or 2 or 3 or >=40 and <=45)&&card.Items.Any(i=>i.Id==13)&&card.Items.Any(i=>i.Id==14),"Context card retains window actions without app mixer");
            card.actions=false;card.tile=tile with{Windows=[]};card.backgroundRunning=true;card.Layout();
            Require(!card.Items.Any(i=>i.Id is 1 or 2 or 3 or >=40 and <=45),"Windowless app has no unverified audio actions");
            card.backgroundRunning=false;card.tile=new(new(":master:","Микшер",""),[],false);card.Layout();
            Require(card.Items.Any(i=>i.Id==1)&&card.Items.Any(i=>i.Id==2)&&card.Items.Any(i=>i.Id==3)&&card.Items.Any(i=>i.Id==11),
                "Separate global mixer remains available");
            card.WriteReviewPng(Path.Combine(folder,$"Native-Dock-MasterMixer-{theme}.png"),96);
            result.Add($"PASS {theme} ordinary/context/windowless/mixed app no generic mixer; exact supported media row; ambiguous no fallback; separate master; native synthetic canvas");
        }
        File.WriteAllLines(Path.Combine(folder,"QuickAudio.txt"),result.Append("LIMIT: no user app, device, recording or account used; media row injected to verify policy/render, not live Spotify."));
    }
}
