using System.Collections.Immutable;
using System.Text;
using System.Text.Json.Nodes;
using GlassKit.Core.Studio;

static class Program
{
    static int checks;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);checks++;}
    static void Reject<T>(Action attempt,string label) where T:Exception
    { try{attempt();}catch(T){Check(true,label);return;}Check(false,label); }
    static StudioState AddNight(StudioState state){
        var profile=new StudioProfile("night","Ночной профиль", StudioLayout.Default(StudioMode.Windows),
            StudioLayout.Default(StudioMode.MacOS) with{CenterHidden=["brightness"]});
        return state with{Profiles=state.Profiles.Add(profile.Id,profile),Assignments=state.Assignments.Add("desk-a",profile.Id)};
    }
    static StudioState Rename(StudioState s,string name)=>s with{Profiles=s.Profiles.SetItem("night",s.Profiles["night"] with{Name=name})};
    static StudioPlan Change(StudioStoredSnapshot first,StudioState next)=>StudioPlanner.Diff(new(first.State,next));
    static int Main(){
        var parent=Path.GetFullPath(Path.GetTempPath());
        var root=Path.Combine(parent,"GlassKit-StudioStore-"+Guid.NewGuid().ToString("N"));
        var dir=Path.Combine(root,"studio");
        var store=new StudioProfileStore(dir);
        var before=store.Read();
        Check(before.IsMissing&&before.Generation==Guid.Empty&&before.State.IsValid&&!Directory.Exists(root),
            "Missing read returns valid defaults without creating any directory or file");
        var now=DateTimeOffset.UtcNow;
        var empty=store.Commit(before,Change(before,before.State),now);
        Check(empty.Accepted&&empty.Snapshot.IsMissing&&empty.Undo==null&&!Directory.Exists(root),"Empty plan never writes or creates lock");
        var added=store.Commit(before,Change(before,AddNight(before.State)),now);
        Check(added.Accepted&&!added.Snapshot.IsMissing&&added.Undo!=null&&File.Exists(store.FilePath)&&!File.Exists(store.BackupPath),"First explicit commit writes only primary plus lock");
        var disk=store.Read();
        Check(disk.Generation==added.Snapshot.Generation&&disk.Digest==added.Snapshot.Digest&&disk.State.IsValid,"Roundtrip pins exact content and generation");
        Check(StudioPlanner.Diff(new(disk.State,added.Snapshot.State)).Changes.IsEmpty,"Roundtripped immutable typed profile and assignment");
        var monitor=new StudioMonitor("desk-a","Ultrawide",3440,1440,1.5);
        Check(disk.State.Preview([monitor],"desk-a",StudioMode.MacOS).Layout.CenterHidden.Contains("brightness")&&
            !disk.State.Preview([monitor],"desk-a",StudioMode.Windows).Layout.CenterHidden.Contains("brightness"),"Stored monitor assignment preserves separate modes");
        Check(disk.State.Preview([],"desk-a",StudioMode.MacOS).Resolution==StudioResolution.DefaultUnknownMonitor,"Unknown persisted monitor does not leak assignment");
        var pristine=File.ReadAllBytes(store.FilePath);
        var stale=store.Commit(before,Change(before,AddNight(before.State)),now);
        Check(!stale.Accepted&&stale.Conflict!=null&&File.ReadAllBytes(store.FilePath).SequenceEqual(pristine),"Old missing snapshot cannot overwrite saved profile");
        var renamed=store.Commit(disk,Change(disk,Rename(disk.State,"Завтра")),now);
        Check(renamed.Accepted&&renamed.Undo!=null&&File.ReadAllBytes(store.BackupPath).SequenceEqual(pristine),"Atomic replace preserves previous primary in backup");
        Check(store.ReadBackupPreview() is { } preview&&StudioPlanner.Diff(new(preview,disk.State)).Changes.IsEmpty,"Backup is a read-only prior state preview");
        var afterRename=File.ReadAllBytes(store.FilePath);
        var staleUndo=store.Undo(added.Undo!,now.AddSeconds(1));
        Check(!staleUndo.Accepted&&File.ReadAllBytes(store.FilePath).SequenceEqual(afterRename),"Undo refuses newer generation");
        var expired=store.Undo(renamed.Undo!,now.AddMinutes(6));
        Check(!expired.Accepted&&File.ReadAllBytes(store.FilePath).SequenceEqual(afterRename),"Expired undo cannot write");
        var wrongClock=store.Undo(renamed.Undo!,now.AddSeconds(-1));
        Check(!wrongClock.Accepted&&File.ReadAllBytes(store.FilePath).SequenceEqual(afterRename),"Clock rollback cannot extend receipt");
        var undone=store.Undo(renamed.Undo!,now.AddSeconds(1));
        Check(undone.Accepted&&undone.Undo==null&&undone.Snapshot.Generation!=disk.Generation&&
            StudioPlanner.Diff(new(undone.Snapshot.State,disk.State)).Changes.IsEmpty,"Undo restores owned exact fields but new generation prevents ABA");
        Check(File.ReadAllBytes(store.BackupPath).SequenceEqual(afterRename),"Undo itself keeps replaced bytes in backup");
        Check(!store.Undo(renamed.Undo!,now.AddSeconds(2)).Accepted,"Undo receipt not replayable");
        Check(!store.Commit(disk,Change(disk,Rename(disk.State,"Новая")),now).Accepted,"ABA original state cannot authorize stale write");
        var other=new StudioProfileStore(Path.Combine(root,"other"));
        Check(!other.Commit(disk,Change(disk,Rename(disk.State,"Другой")),now).Accepted&&!Directory.Exists(Path.Combine(root,"other")),"Snapshot tied to its exact store path");
        Check(!other.Undo(renamed.Undo!,now).Accepted&&!Directory.Exists(Path.Combine(root,"other")),"Undo tied to its exact store");
        var latest=store.Read();
        var primary=File.ReadAllBytes(store.FilePath);
        var backup=File.ReadAllBytes(store.BackupPath);
        var json=Encoding.UTF8.GetString(primary);
        void Invalid(byte[] payload,string label){
            File.WriteAllBytes(store.FilePath,payload);
            Reject<InvalidDataException>(()=>store.Read(),label);
            Reject<InvalidDataException>(()=>store.Commit(latest,Change(latest,Rename(latest.State,"Risk")),now),label+" cannot overwrite");
            Check(File.ReadAllBytes(store.FilePath).SequenceEqual(payload)&&File.ReadAllBytes(store.BackupPath).SequenceEqual(backup),label+" primary/backup bytes unchanged");
        }
        Invalid(Encoding.UTF8.GetBytes("{"),"Malformed JSON");
        Invalid(new byte[]{0xff,0xfe,0,0},"Invalid UTF8");
        Invalid(Encoding.UTF8.GetBytes(json.Replace("\"version\":1","\"version\":99")),"Unknown schema version");
        Invalid(Encoding.UTF8.GetBytes("{\"version\":1,"+json[1..]),"Duplicate root field");
        Invalid(Encoding.UTF8.GetBytes("{\"unexpected\":true,"+json[1..]),"Unknown root field");
        var duplicate=JsonNode.Parse(json)!.AsObject();
        duplicate["profiles"]!.AsArray().Add(duplicate["profiles"]![0]!.DeepClone());
        Invalid(Encoding.UTF8.GetBytes(duplicate.ToJsonString()),"Duplicate exact profile ID");
        var duplicateAssignment=JsonNode.Parse(json)!.AsObject();
        duplicateAssignment["assignments"]!.AsArray().Add(duplicateAssignment["assignments"]![0]!.DeepClone());
        Invalid(Encoding.UTF8.GetBytes(duplicateAssignment.ToJsonString()),"Duplicate exact monitor assignment");
        Invalid(Encoding.UTF8.GetBytes(json.Replace("\"mode\":\"Windows\"","\"mode\":\"Windows\",\"mode\":\"Windows\"")),"Duplicate nested mode property");
        var badAssignment=JsonNode.Parse(json)!.AsObject();
        badAssignment["assignments"]![0]!["profileId"]="missing";
        Invalid(Encoding.UTF8.GetBytes(badAssignment.ToJsonString()),"Dangling assignment");
        var mode=JsonNode.Parse(json)!.AsObject();
        mode["profiles"]![0]!["macos"]!["mode"]="Windows";
        Invalid(Encoding.UTF8.GetBytes(mode.ToJsonString()),"Mode mismatch");
        var traversal=JsonNode.Parse(json)!.AsObject();
        traversal["assignments"]![0]!["monitorId"]="../outside";
        Invalid(Encoding.UTF8.GetBytes(traversal.ToJsonString()),"Invalid pathlike identity");
        Invalid(new byte[StudioProfileStore.MaxBytes+1],"Bounded payload");
        File.WriteAllBytes(store.FilePath,primary);
        using(var held=new FileStream(store.LockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Reject<IOException>(()=>store.Commit(latest,Change(latest,Rename(latest.State,"Locked")),now),"Exclusive writer contention fails closed");
        Check(File.ReadAllBytes(store.FilePath).SequenceEqual(primary)&&File.ReadAllBytes(store.BackupPath).SequenceEqual(backup),"Lock failure preserves bytes");
        Reject<ArgumentException>(()=>new StudioProfileStore("relative/path"),"Relative root rejected");
        Reject<ArgumentException>(()=>new StudioProfileStore(Path.Combine(root,"..","outside")),"Traversal root rejected");
        if(OperatingSystem.IsWindows()){
            Reject<ArgumentException>(()=>new StudioProfileStore(@"\\server\share\Studio"),"UNC root rejected");
            Reject<ArgumentException>(()=>new StudioProfileStore(Path.Combine(root,"NUL")),"Windows device root rejected");
        }
        Check(!Directory.EnumerateFiles(dir,"*.tmp").Any(),"No abandoned temporary files from transactions");
        Check(Path.GetFullPath(root).StartsWith(parent.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&
            Path.GetFileName(root).StartsWith("GlassKit-StudioStore-",StringComparison.Ordinal),"Temporary cleanup targets only own unique root");
        Directory.Delete(root,true);
        Console.WriteLine($"PASS {checks} Studio store checks; temporary directory removed; no live settings touched.");
        return 0;
    }
}
