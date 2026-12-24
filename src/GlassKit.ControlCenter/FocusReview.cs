using System.IO;
using System.Windows.Automation;

namespace GlassKit.ControlCenter;

sealed partial class Center
{
    // Test only in explicitly isolated artifact directory; never reads the
    // running user's notification permissions, settings or data.
    static void ReviewFocusPolicy(string output){
        static void Require(bool good,string message){if(!good)throw new InvalidOperationException(message);}
        var root=Path.Combine(output,"focus-fixture-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var now=new DateTimeOffset(2026,12,24,12,0,0,TimeSpan.Zero);
        var seen=Path.Combine(root,"notifications-seen.txt");
        File.WriteAllText(seen,"synthetic notification marker");
        Require(FocusOptions.Load(root,now)==FocusOptions.Off,"Focus must default off");
        var fifteen=FocusOptions.Create(FocusMode.Minutes15,now);
        Require(fifteen.IsActive(now)&&fifteen.ExpiresUtc==now.AddMinutes(15),"Focus 15 minute policy");
        Require(fifteen.IsActive(now.AddMinutes(14))&&!fifteen.IsActive(now.AddMinutes(15)),"Strict UTC expiry boundary");
        Require(!fifteen.BadgeVisible(true,now)&&fifteen.BadgeVisible(true,now.AddMinutes(15))&&!fifteen.BadgeVisible(false,now),"Only local badge filtered");
        Require(fifteen.ExpiryDelay(now)==TimeSpan.FromMinutes(1)&&fifteen.ExpiryDelay(now.AddSeconds(899))==TimeSpan.FromSeconds(1)&&fifteen.ExpiryDelay(now.AddMinutes(15))==null,"Timed focus checks exact expiry");
        fifteen.Save(root);
        Require(FocusOptions.Load(root,now.AddMinutes(1))==fifteen,"Focus restart preserves expiry");
        Require(FocusOptions.Load(root,now.AddMinutes(15))==FocusOptions.Off,"Focus expired restart is off");
        var hour=FocusOptions.Create(FocusMode.Hour1,now);hour.Save(root);
        Require(hour.ExpiresUtc==now.AddHours(1)&&FocusOptions.Load(root,now.AddMinutes(59))==hour&&!hour.IsActive(now.AddHours(1)),"One-hour focus expiry");
        var until=FocusOptions.Create(FocusMode.UntilOff,now);until.Save(root);
        Require(until.ExpiresUtc==null&&FocusOptions.Load(root,now.AddYears(1)).IsActive(now.AddYears(1)),"Until off survives restart");
        Require(until.ExpiryDelay(now)==null,"Manual Focus does not need polling");
        FocusOptions.Off.Save(root);Require(FocusOptions.Load(root,now)==FocusOptions.Off,"Manual off persisted");
        var file=Path.Combine(root,"focus-v1.json");
        foreach(var json in new[]{"not json","{}","{\"Version\":9,\"Mode\":\"UntilOff\",\"StartedUtc\":\"2026-12-24T12:00:00Z\",\"ExpiresUtc\":null}","{\"Version\":1,\"Mode\":\"bogus\",\"StartedUtc\":\"2026-12-24T12:00:00Z\",\"ExpiresUtc\":null}","{\"Version\":1,\"Mode\":\"Minutes15\",\"StartedUtc\":\"2026-12-24T12:00:00Z\",\"ExpiresUtc\":null}","{\"Version\":1,\"Mode\":\"UntilOff\",\"StartedUtc\":\"2026-12-24T12:00:00Z\",\"ExpiresUtc\":\"2026-12-24T13:00:00Z\"}"}){
            File.WriteAllText(file,json);Require(FocusOptions.Load(root,now)==FocusOptions.Off,"Invalid focus profile must fail off");
            bool rejected=false;try{FocusOptions.Off.Save(root);}catch(IOException){rejected=true;}catch(UnauthorizedAccessException){rejected=true;}
            Require(rejected&&File.ReadAllText(file)==json,"Unknown Focus profile must be preserved");
        }
        Require(!FocusOptions.Create(FocusMode.UntilOff,now.AddHours(1)).IsActive(now),"Future start is invalid");
        File.WriteAllText(file,"{\"Version\":1,\"Mode\":\"Hour1\",\"StartedUtc\":\"2026-12-24T12:00:00Z\",\"ExpiresUtc\":\"2026-12-25T13:00:00Z\"}");
        Require(FocusOptions.Load(root,now)==FocusOptions.Off,"Corrupt long duration is not valid Focus");
        // The private candidate seam lets a collision be reproduced safely.
        var collision=Path.Combine(output,"focus-collision-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(collision);
        FocusOptions.Off.Save(collision);var existing=Path.Combine(collision,"focus-v1.json");
        var original=File.ReadAllText(existing);var nonce=Guid.NewGuid();var temp=existing+"."+nonce.ToString("N")+".tmp";
        File.WriteAllText(temp,"owned by another creator");
        bool caught=false;try{
            typeof(FocusOptions).GetMethod("SaveWithCandidate",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
                .Invoke(fifteen,[collision,nonce]);
        }catch(System.Reflection.TargetInvocationException e) when(e.InnerException is IOException){caught=true;}
        Require(caught&&File.ReadAllText(existing)==original&&File.ReadAllText(temp)=="owned by another creator","A collided temp must never be overwritten or cleaned up");
        // Windows may require Developer Mode for symlinks. When unavailable,
        // report this specific fixture skipped, without elevating.
        var links=Path.Combine(output,"focus-links-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(links);
        var link=Path.Combine(links,"focus-v1.json");
        hour.Save(collision);var targetBytes=File.ReadAllText(existing);bool linked=false;
        try{File.CreateSymbolicLink(link,existing);linked=true;}
        catch(Exception e) when(e is UnauthorizedAccessException or IOException){
            File.WriteAllText(Path.Combine(output,"focus-reparse-check.txt"),"SKIP symlink not available: "+e.GetType().Name);
        }
        if(linked){
            Require(FocusOptions.Load(links,now)==FocusOptions.Off,"Reparse active profile must not be loaded");
            bool refuse=false;try{fifteen.Save(links);}catch(IOException){refuse=true;}catch(UnauthorizedAccessException){refuse=true;}
            Require(refuse&&File.ReadAllText(existing)==targetBytes&&File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint),"Reparse profile and target must be preserved");
            File.WriteAllText(Path.Combine(output,"focus-reparse-check.txt"),"PASS reparse profile refused");
        }
        // An optional junction prepared by the test harness provides a
        // directory reparse case even when symlink privilege is unavailable.
        string junction=Path.Combine(output,"focus-junction"),junctionSource=Path.Combine(output,"focus-junction-source");
        if(Directory.Exists(junction)&&File.GetAttributes(junction).HasFlag(FileAttributes.ReparsePoint)&&Directory.Exists(junctionSource)){
            hour.Save(junctionSource);var sourceFile=Path.Combine(junctionSource,"focus-v1.json");var bytes=File.ReadAllText(sourceFile);
            Require(FocusOptions.Load(junction,now)==FocusOptions.Off,"Junction root must fail off");
            bool refuse=false;try{FocusOptions.Off.Save(junction);}catch(IOException){refuse=true;}catch(UnauthorizedAccessException){refuse=true;}
            Require(refuse&&File.ReadAllText(sourceFile)==bytes,"Junction root must not replace target profile");
            File.WriteAllText(Path.Combine(output,"focus-junction-check.txt"),"PASS junction root refused");
        }
        Require(File.ReadAllText(seen)=="synthetic notification marker","Focus must not modify notification data");
    }
    void ReviewFocusUi(string directory){
        static void Require(bool good,string message){if(!good)throw new InvalidOperationException(message);}
        inWidgets=inNotifications=false;page="";reviewMacMode=true;Width=410;frame.Child=viewport;options=new CenterOptions();
        focusOptions=FocusOptions.Off;
        StackPanel Home()=>HomeBody(key=>key=="quiet"?FocusTile():SampleBlock(key));
        Fit(Home(),false);UpdateLayout();Record("FocusOff",directory,"Фокус","Выкл.","Сейчас играет");
        var tile=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Фокус GlassKit");
        tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(page=="focus","Focus detail does not open");
        var fifteen=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="На 15 минут");
        fifteen.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(focusOptions.Mode==FocusMode.Minutes15&&focusOptions.IsActive(DateTimeOffset.UtcNow),"Focus UI did not apply chosen duration");
        Record("FocusDetail",directory,"Фокус GlassKit","На 15 минут","На 1 час","До отключения вручную","Не беспокоить Windows");
        page="";Fit(Home(),false);UpdateLayout();
        Record("FocusActive",directory,"Фокус",FocusHint(DateTimeOffset.UtcNow),"Сейчас играет");
        reviewMacMode=false;Fit(Home(),false);UpdateLayout();
        Record("FocusWindows",directory,"Фокус",FocusHint(DateTimeOffset.UtcNow));
        page="focus";Render();UpdateLayout();var off=Children<Button>(frame).First(b=>AutomationProperties.GetName(b)=="Выключить");
        off.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));UpdateLayout();
        Require(focusOptions==FocusOptions.Off,"Focus manual off from real button");
        page="";reviewMacMode=false;
    }
}
