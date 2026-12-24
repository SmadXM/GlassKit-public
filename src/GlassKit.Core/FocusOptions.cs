using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlassKit.Core;

/// <summary>Local GlassKit presentation policy. Does not control Windows
/// notification delivery or change notification data.</summary>
public enum FocusMode { Off, Minutes15, Hour1, UntilOff }
public sealed record FocusOptions
{
    [JsonRequired] public int Version {get;init;}=1;
    [JsonRequired] public FocusMode Mode {get;init;}
    [JsonRequired] public DateTimeOffset? StartedUtc {get;init;}
    [JsonRequired] public DateTimeOffset? ExpiresUtc {get;init;}
    public static FocusOptions Off=>new();
    public static FocusOptions Create(FocusMode mode,DateTimeOffset now){
        var start=now.ToUniversalTime();
        return mode switch{
            FocusMode.Minutes15=>new(){Mode=mode,StartedUtc=start,ExpiresUtc=start.AddMinutes(15)},
            FocusMode.Hour1=>new(){Mode=mode,StartedUtc=start,ExpiresUtc=start.AddHours(1)},
            FocusMode.UntilOff=>new(){Mode=mode,StartedUtc=start},
            _=>Off};
    }
    bool ValidProfile(){
        if(Version!=1)return false;
        if(Mode==FocusMode.Off)return StartedUtc==null&&ExpiresUtc==null;
        if(StartedUtc is not {} start)return false;
        // Exact durations prevent malformed profiles from becoming indefinite.
        // UTC timestamps are compared by instant, not wall-clock offset.
        return Mode switch{
            FocusMode.Minutes15=>ExpiresUtc-start==TimeSpan.FromMinutes(15),
            FocusMode.Hour1=>ExpiresUtc-start==TimeSpan.FromHours(1),
            FocusMode.UntilOff=>ExpiresUtc==null,
            _=>false};
    }
    public bool IsActive(DateTimeOffset now)=>Mode!=FocusMode.Off&&ValidProfile()&&StartedUtc<=now&&
        (ExpiresUtc==null||now<ExpiresUtc.Value);
    public bool BadgeVisible(bool unseen,DateTimeOffset now)=>unseen&&!IsActive(now);
    /// <summary>Check exact expiry, also re-evaluate after wall-clock changes
    /// while timed focus is active. No timer for off or manual-only focus.</summary>
    public TimeSpan? ExpiryDelay(DateTimeOffset now)=>IsActive(now)&&ExpiresUtc is {} end?
        TimeSpan.FromMilliseconds(Math.Clamp((end-now).TotalMilliseconds,1,60000)):null;
    static readonly JsonSerializerOptions Json=new(){
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new JsonStringEnumConverter(allowIntegerValues:false)}};
    static string FileName(string root)=>Path.Combine(root,"focus-v1.json");
    enum PathKind { Missing, File, Folder, Reparse }
    static PathKind Kind(string name){
        try{
            var flags=File.GetAttributes(name);
            if((flags&FileAttributes.ReparsePoint)!=0)return PathKind.Reparse;
            return (flags&FileAttributes.Directory)!=0?PathKind.Folder:PathKind.File;
        }catch(FileNotFoundException){return PathKind.Missing;}
        catch(DirectoryNotFoundException){return PathKind.Missing;}
    }
    static FocusOptions? Parse(byte[] data){
        try{
            using var doc=JsonDocument.Parse(data);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return null;
            var names=doc.RootElement.EnumerateObject().Select(x=>x.Name).ToArray();
            if(names.Length!=4||!names.ToHashSet(StringComparer.Ordinal).SetEquals(["Version","Mode","StartedUtc","ExpiresUtc"]))return null;
            var options=JsonSerializer.Deserialize<FocusOptions>(data,Json);
            return options!=null&&options.ValidProfile()?options:null;
        }catch(Exception e) when(e is JsonException or NotSupportedException){return null;}
    }
    sealed record ProfileSnapshot(byte[] Data,FocusOptions Policy);
    static ProfileSnapshot? ReadExisting(string file){
        var kind=Kind(file);if(kind==PathKind.Missing)return null;
        if(kind!=PathKind.File)throw new IOException("Focus profile is not a regular file");
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>4096)throw new IOException("Focus profile is too large");
        var data=new byte[(int)input.Length];input.ReadExactly(data);
        if(Kind(file)!=PathKind.File||input.Length!=data.Length)throw new IOException("Focus profile changed");
        var profile=Parse(data)??throw new IOException("Unknown Focus profile; preserved");
        return new(data,profile);
    }
    static bool Same(ProfileSnapshot? first,ProfileSnapshot? second)=>
        first==null?second==null:second!=null&&first.Data.AsSpan().SequenceEqual(second.Data);
    public static FocusOptions Load(string root,DateTimeOffset now){
        try{
            if(Kind(root)!=PathKind.Folder)return Off;
            var options=ReadExisting(FileName(root))?.Policy;
            return options!=null&&options.IsActive(now)?options:Off;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException){return Off;}
    }
    public void Save(string root)=>SaveWithCandidate(root,Guid.NewGuid());
    // The Guid is injected only by isolated collision tests, not by application UI.
    void SaveWithCandidate(string root,Guid candidate){
        if(!ValidProfile())throw new InvalidOperationException("Invalid Focus policy");
        if(Kind(root) is not (PathKind.Folder or PathKind.Missing))
            throw new IOException("Focus settings directory is not a regular directory");
        var file=FileName(root);var expected=ReadExisting(file);
        Directory.CreateDirectory(root);
        if(Kind(root)!=PathKind.Folder||!Same(expected,ReadExisting(file)))
            throw new IOException("Focus profile changed; preserved");
        string? owned=null;
        try{
            string temp=file+"."+candidate.ToString("N")+".tmp";
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                owned=temp;JsonSerializer.Serialize(output,this,Json);output.Flush(true);
            }
            // Refuse to overwrite unknown/replaced content; valid expired/off
            // v1 is deliberately replaceable. Missing targets use no-overwrite.
            if(Kind(root)!=PathKind.Folder||!Same(expected,ReadExisting(file)))
                throw new IOException("Focus profile changed; preserved");
            File.Move(owned,file,expected!=null);owned=null;
        }finally{
            if(owned!=null)try{if(Kind(owned)==PathKind.File)File.Delete(owned);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
