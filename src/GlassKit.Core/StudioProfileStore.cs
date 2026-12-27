using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GlassKit.Core.Studio;

// A stored snapshot authorizes a single exact revision of one Studio document.
// It is not a token authorizing Windows, other modules, or live shell settings.
public sealed class StudioStoredSnapshot
{
    internal StudioStoredSnapshot(string path,Guid generation,string digest,StudioState state)
    { StorePath=path;Generation=generation;Digest=digest;State=state; }
    internal string StorePath {get;}
    public Guid Generation {get;}
    public string Digest {get;}
    public StudioState State {get;}
    public bool IsMissing=>Generation==Guid.Empty;
}
public sealed class StudioStoreUndo
{
    internal StudioStoreUndo(StudioStoredSnapshot applied,StudioPlan plan,DateTimeOffset at)
    { Applied=applied;Plan=plan;IssuedAt=at; }
    internal StudioStoredSnapshot Applied {get;}
    internal StudioPlan Plan {get;}
    public DateTimeOffset IssuedAt {get;}
    public DateTimeOffset ExpiresAt=>IssuedAt.AddMinutes(5);
}
public sealed record StudioStoreResult(bool Accepted,StudioStoredSnapshot Snapshot,StudioStoreUndo? Undo,string? Conflict);

/// <summary>Explicit, Studio-only profile persistence. No caller-supplied profile
/// file names, registry, module IPC, shell routing, or live settings mutation.
/// Cooperating writers must use the exclusive sibling lock. Path validation
/// rejects traversal and reparse components; this is not a security sandbox
/// against a hostile same-user process racing filesystem operations.</summary>
public sealed class StudioProfileStore
{
    public const int MaxBytes=512*1024;
    public const int Version=1;
    const string Name="profiles.v1.json";
    readonly string directory;
    static readonly StringComparison PathComparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;

    public static StudioProfileStore ForLocalAppData()
    {
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrEmpty(local))throw new IOException("Local AppData unavailable.");
        return new(Path.Combine(local,"GlassKit","Studio"));
    }
    // A trusted host supplies a dedicated absolute directory; profile/monitor IDs
    // are never used as paths. Tests supply a uniquely owned temporary directory.
    public StudioProfileStore(string dedicatedDirectory)
    {
        if(string.IsNullOrWhiteSpace(dedicatedDirectory)||!Path.IsPathFullyQualified(dedicatedDirectory)||
            dedicatedDirectory.StartsWith(@"\\",StringComparison.Ordinal)||dedicatedDirectory.StartsWith("//",StringComparison.Ordinal))
            throw new ArgumentException("Local absolute Studio directory required.");
        string root=Path.GetPathRoot(dedicatedDirectory)!;
        foreach(var part in dedicatedDirectory[root.Length..].Split([Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries))
            if(part is "." or ".."||part.EndsWith('.')||part.EndsWith(' ')||part.Contains(':')||
                part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||OperatingSystem.IsWindows()&&ReservedWindowsName(part))
                throw new ArgumentException("Unsafe Studio directory component.");
        directory=Path.TrimEndingDirectorySeparator(Path.GetFullPath(dedicatedDirectory));
        if(string.Equals(directory,Path.TrimEndingDirectorySeparator(root),PathComparison))
            throw new ArgumentException("A dedicated Studio directory is required.");
    }
    static bool ReservedWindowsName(string part)
    {
        var stem=part.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
            stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
            (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }
    public string FilePath=>Path.Combine(directory,Name);
    public string BackupPath=>FilePath+".bak";
    public string LockPath=>FilePath+".lock";
    static FileAttributes? Attributes(string path)
    {
        try{return File.GetAttributes(path);}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    static void CheckPath(string path,bool directoryExpected)
    {
        var attrs=Attributes(path);
        if(attrs is null)return;
        if(attrs.Value.HasFlag(FileAttributes.ReparsePoint)||
            attrs.Value.HasFlag(FileAttributes.Directory)!=directoryExpected)
            throw new IOException("Unsafe Studio path type.");
    }
    void CheckDirectory()
    {
        for(DirectoryInfo? current=new(directory);current!=null;current=current.Parent)
            CheckPath(current.FullName,true);
    }
    StudioStoredSnapshot Missing()=>new(FilePath,Guid.Empty,"",StudioState.Default);
    static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static byte[] ReadBytes(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
        long length=stream.Length;
        if(length is <=0 or >MaxBytes)throw new InvalidDataException("Invalid Studio document size.");
        var bytes=new byte[(int)length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Studio document grew while reading.");
        return bytes;
    }
    public StudioStoredSnapshot Read()
    {
        CheckDirectory();CheckPath(FilePath,false);
        try{
            var bytes=ReadBytes(FilePath);var (generation,state)=StudioProfileCodec.Decode(bytes);
            return new(FilePath,generation,Hash(bytes),state);
        }
        catch(FileNotFoundException){return Missing();}
        catch(DirectoryNotFoundException){return Missing();}
    }
    // Recovery preview only: backup is never treated as current and is not
    // silently promoted after a malformed current file. A future explicit
    // recovery workflow must inspect and authorize the exact damaged bytes.
    public StudioState? ReadBackupPreview()
    {
        CheckDirectory();CheckPath(BackupPath,false);
        try{return StudioProfileCodec.Decode(ReadBytes(BackupPath)).State;}
        catch(FileNotFoundException){return null;}
        catch(DirectoryNotFoundException){return null;}
    }
    bool Owns(StudioStoredSnapshot snapshot)=>string.Equals(snapshot.StorePath,FilePath,PathComparison);
    bool Match(StudioStoredSnapshot a,StudioStoredSnapshot b)=>Owns(a)&&Owns(b)&&a.Generation==b.Generation&&a.Digest==b.Digest;
    static StudioStoreResult Rejected(StudioStoredSnapshot current,string reason)=>new(false,current,null,reason);
    static StudioStoreResult Unchanged(StudioStoredSnapshot current)=>new(true,current,null,null);
    public StudioStoreResult Commit(StudioStoredSnapshot expected,StudioPlan approvedPlan,DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(expected);ArgumentNullException.ThrowIfNull(approvedPlan);
        if(approvedPlan.IsUndo)throw new ArgumentException("Use an issued undo receipt.");
        if(!Owns(expected))return Rejected(Read(),"Snapshot belongs to another Studio store.");
        var observed=Read();
        if(!Match(expected,observed))return Rejected(observed,"Studio revision changed; reload.");
        // Check the pure planner first. If conflict or no-op, do not create
        // a directory or acquire a lock. A real write repeats under lock.
        var preview=StudioPlanner.PreviewApply(observed.State,approvedPlan);
        if(!preview.Accepted)return Rejected(observed,string.Join("; ",preview.Conflicts.Select(c=>c.Reason)));
        if(preview.Undo!.Changes.IsEmpty)return Unchanged(observed);
        now=now.ToUniversalTime();
        if(now> DateTimeOffset.MaxValue.AddMinutes(-5))throw new ArgumentOutOfRangeException(nameof(now));
        return Write(expected,approvedPlan,false,now);
    }
    public StudioStoreResult Undo(StudioStoreUndo issued,DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(issued);
        var observed=Read();
        if(!Owns(issued.Applied)||!Match(issued.Applied,observed))
            return Rejected(observed,"Undo revision no longer current.");
        if(now<issued.IssuedAt||now>issued.ExpiresAt)
            return Rejected(observed,"Undo receipt outside its five-minute window.");
        return Write(issued.Applied,issued.Plan,true,now);
    }
    StudioStoreResult Write(StudioStoredSnapshot expected,StudioPlan approvedPlan,bool undo,DateTimeOffset now)
    {
        CheckDirectory();Directory.CreateDirectory(directory);CheckDirectory();
        CheckPath(LockPath,false);CheckPath(BackupPath,false);
        using var held=new FileStream(LockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var observed=Read();
        if(!Match(expected,observed))return Rejected(observed,"Studio revision changed; reload.");
        var outcome=undo?StudioPlanner.PreviewUndo(observed.State,approvedPlan):StudioPlanner.PreviewApply(observed.State,approvedPlan);
        if(!outcome.Accepted)return Rejected(observed,string.Join("; ",outcome.Conflicts.Select(c=>c.Reason)));
        if(!undo&&outcome.Undo!.Changes.IsEmpty)return Unchanged(observed);
        var generation=Guid.NewGuid();
        var bytes=StudioProfileCodec.Encode(generation,outcome.Preview);
        var temp=Path.Combine(directory,Name+"."+Guid.NewGuid().ToString("N")+".tmp");
        bool ownedTemp=false;
        try{
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                ownedTemp=true;output.Write(bytes);output.Flush(flushToDisk:true);
            }
            // Second read catches non-cooperating changes seen before replacement.
            // No claim of atomic CAS against arbitrary uncooperative writers.
            CheckDirectory();CheckPath(BackupPath,false);
            var immediatelyBefore=Read();
            if(!Match(observed,immediatelyBefore))return Rejected(immediatelyBefore,"Studio revision changed before replacement.");
            if(observed.IsMissing)File.Move(temp,FilePath,overwrite:false);
            else File.Replace(temp,FilePath,BackupPath,ignoreMetadataErrors:false);
            var saved=Read();
            if(saved.Generation!=generation||saved.Digest!=Hash(bytes))
                throw new IOException("Studio write could not be verified; reload before any retry.");
            CheckPath(BackupPath,false);
            if(!observed.IsMissing&&Hash(ReadBytes(BackupPath))!=observed.Digest)
                throw new IOException("Studio backup could not be verified; inspect before retry.");
            return new(true,saved,undo?null:new StudioStoreUndo(saved,outcome.Undo!,now),null);
        }
        finally{if(ownedTemp&&File.Exists(temp))File.Delete(temp);}
    }
}

static class StudioProfileCodec
{
    static readonly UTF8Encoding StrictUtf8=new(false,true);
    static Dictionary<string,JsonElement> Object(JsonElement element,params string[] exact)
    {
        if(element.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Studio JSON object expected.");
        var named=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var property in element.EnumerateObject())
            if(!exact.Contains(property.Name,StringComparer.Ordinal)||!named.TryAdd(property.Name,property.Value))
                throw new InvalidDataException("Unknown or duplicate Studio JSON property.");
        if(named.Count!=exact.Length)throw new InvalidDataException("Missing Studio JSON property.");
        return named;
    }
    static string String(JsonElement value)=>value.ValueKind==JsonValueKind.String?
        value.GetString()??throw new InvalidDataException("Null Studio string."):
        throw new InvalidDataException("Studio JSON string expected.");
    static ImmutableArray<string> Items(JsonElement value,int max)
    {
        if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>max)
            throw new InvalidDataException("Studio JSON array invalid.");
        return [..value.EnumerateArray().Select(String)];
    }
    static StudioLayout Layout(JsonElement value,StudioMode mode)
    {
        var fields=Object(value,"mode","centerOrder","centerHidden","widgetOrder","widgetHidden","widgetWide");
        if(String(fields["mode"])!=mode.ToString())throw new InvalidDataException("Studio layout mode mismatch.");
        return new(mode,Items(fields["centerOrder"],StudioLayout.CenterIds.Length),Items(fields["centerHidden"],StudioLayout.CenterIds.Length),
            Items(fields["widgetOrder"],StudioLayout.WidgetIds.Length),Items(fields["widgetHidden"],StudioLayout.WidgetIds.Length),
            Items(fields["widgetWide"],StudioLayout.WidgetIds.Length));
    }
    internal static (Guid Generation,StudioState State) Decode(byte[] bytes)
    {
        try{
            if(bytes.Length is <=0 or >StudioProfileStore.MaxBytes)throw new InvalidDataException("Studio JSON size invalid.");
            // Explicit strict UTF-8 before JSON parse: malformed byte sequences
            // cannot be silently decoded to replacement characters.
            var text=StrictUtf8.GetString(bytes);
            using var document=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=12,AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow});
            var top=Object(document.RootElement,"version","generation","profiles","assignments");
            if(top["version"].ValueKind!=JsonValueKind.Number||!top["version"].TryGetInt32(out int version)||version!=StudioProfileStore.Version)
                throw new InvalidDataException("Unsupported Studio document version.");
            if(!Guid.TryParseExact(String(top["generation"]),"N",out var generation)||generation==Guid.Empty)
                throw new InvalidDataException("Studio generation invalid.");
            var profiles=ImmutableDictionary.CreateBuilder<string,StudioProfile>(StringComparer.Ordinal);
            var assignments=ImmutableDictionary.CreateBuilder<string,string>(StringComparer.Ordinal);
            if(top["profiles"].ValueKind!=JsonValueKind.Array||top["profiles"].GetArrayLength() is <1 or >64||
                top["assignments"].ValueKind!=JsonValueKind.Array||top["assignments"].GetArrayLength()>64)
                throw new InvalidDataException("Studio profile/assignment count invalid.");
            foreach(var item in top["profiles"].EnumerateArray()){
                var profile=Object(item,"id","name","windows","macos");
                var id=String(profile["id"]);
                if(profiles.ContainsKey(id))throw new InvalidDataException("Duplicate exact profile ID.");
                profiles.Add(id,new(id,String(profile["name"]),Layout(profile["windows"],StudioMode.Windows),Layout(profile["macos"],StudioMode.MacOS)));
            }
            foreach(var item in top["assignments"].EnumerateArray()){
                var assignment=Object(item,"monitorId","profileId");
                var id=String(assignment["monitorId"]);
                if(assignments.ContainsKey(id))throw new InvalidDataException("Duplicate exact monitor assignment.");
                assignments.Add(id,String(assignment["profileId"]));
            }
            var state=new StudioState(profiles.ToImmutable(),assignments.ToImmutable());
            if(!state.IsValid)throw new InvalidDataException("Studio profile constraints invalid.");
            return (generation,state);
        }
        catch(Exception e) when(e is JsonException or DecoderFallbackException or InvalidOperationException or ArgumentException)
        {throw new InvalidDataException("Invalid Studio JSON.",e);}
    }
    static object EncodeLayout(StudioLayout layout)=>new{
        mode=layout.Mode.ToString(),centerOrder=layout.CenterOrder,centerHidden=layout.CenterHidden,
        widgetOrder=layout.WidgetOrder,widgetHidden=layout.WidgetHidden,widgetWide=layout.WidgetWide};
    internal static byte[] Encode(Guid generation,StudioState state)
    {
        if(generation==Guid.Empty||!state.IsValid)throw new InvalidDataException("Invalid Studio state.");
        var data=new{
            version=StudioProfileStore.Version,generation=generation.ToString("N"),
            profiles=state.Profiles.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new{
                id=p.Key,name=p.Value.Name,windows=EncodeLayout(p.Value.Windows),macos=EncodeLayout(p.Value.MacOS)}),
            assignments=state.Assignments.OrderBy(a=>a.Key,StringComparer.Ordinal).Select(a=>new{monitorId=a.Key,profileId=a.Value})};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(data);
        if(bytes.Length>StudioProfileStore.MaxBytes)throw new InvalidDataException("Studio document exceeds size limit.");
        // Exact roundtrip verification before any filesystem mutation.
        var decoded=Decode(bytes);
        if(decoded.Generation!=generation||!StudioPlanner.Diff(new(state,decoded.State)).Changes.IsEmpty)
            throw new InvalidDataException("Studio JSON roundtrip failed.");
        return bytes;
    }
}
