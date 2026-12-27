using System.Collections.Immutable;
using System.Security.Cryptography;

namespace GlassKit.Core.WorkspacePro;

public enum WorkspaceEditOperation { Create, Save, Rename, Delete, Import }
public enum WorkspaceStoreStatus { Committed, Unchanged, Cancelled, Expired, NotCurrent, Conflict, Unavailable }
public sealed class WorkspaceStoredSnapshot
{
    internal WorkspaceStoredSnapshot(WorkspaceProStore owner,Guid generation,string digest,ImmutableArray<WorkspaceProProfile> profiles)
    { Owner=owner;Generation=generation;Digest=digest;Profiles=profiles; }
    internal WorkspaceProStore Owner{get;}
    public Guid Generation{get;}
    public string Digest{get;}
    public ImmutableArray<WorkspaceProProfile> Profiles{get;}
    public bool IsMissing=>Generation==Guid.Empty;
}
public sealed class WorkspaceStoreEdit
{
    internal WorkspaceStoreEdit(WorkspaceEditOperation operation,WorkspaceStoredSnapshot before,
        ImmutableArray<WorkspaceProProfile> after,string profileId,long issuedAt)
    { Operation=operation;Before=before;After=after;ProfileId=profileId;IssuedAt=issuedAt; }
    public WorkspaceEditOperation Operation{get;}
    public WorkspaceStoredSnapshot Before{get;}
    public ImmutableArray<WorkspaceProProfile> After{get;}
    public string ProfileId{get;}
    public long IssuedAt{get;}
}
public sealed class WorkspaceStoreUndo
{
    internal WorkspaceStoreUndo(WorkspaceStoredSnapshot applied,ImmutableArray<WorkspaceProProfile> prior,long issuedAt)
    { Applied=applied;Prior=prior;IssuedAt=issuedAt; }
    internal WorkspaceStoredSnapshot Applied{get;}
    internal ImmutableArray<WorkspaceProProfile> Prior{get;}
    public long IssuedAt{get;}
}
public sealed record WorkspaceStoreResult(WorkspaceStoreStatus Status,WorkspaceStoredSnapshot? Snapshot=null,WorkspaceStoreUndo? Undo=null);

/// <summary>Separate Workspace Pro v2 local profile library. No OS placement,
/// desktop, process or Studio/Actions setting action. Cooperating writers share
/// an exclusive sidecar; raw digest/generation and immediate re-read prevent
/// ordinary stale writes, not arbitrary hostile filesystem actors.</summary>
public sealed class WorkspaceProStore
{
    public const int Version=2,MaximumProfiles=32,MaxBytes=512*1024;
    public const long PreviewLifetimeMs=30000,UndoLifetimeMs=300000;
    public const string DataFileName="workspaces-pro-v2.json";
    readonly string root;
    readonly Func<long> time;
    readonly Func<Guid> nonce;
    readonly Action? afterPublishFixture;
    readonly object gate=new();
    WorkspaceStoreEdit? active;
    WorkspaceStoreUndo? activeUndo;
    public WorkspaceProStore(string dedicatedDirectory,Func<long>? monotonicMilliseconds=null)
        :this(dedicatedDirectory,monotonicMilliseconds,Guid.NewGuid){}
    // Internal deterministic fixture seam for failed verification after actual
    // publication and exact temporary collision; public construction never sets it.
    internal WorkspaceProStore(string dedicatedDirectory,Func<long>? monotonicMilliseconds,Func<Guid> tempNonce,Action? afterPublishFixture=null){
        root=ValidateRawRoot(dedicatedDirectory);time=monotonicMilliseconds??(()=>Environment.TickCount64);
        nonce=tempNonce??throw new ArgumentNullException(nameof(tempNonce));this.afterPublishFixture=afterPublishFixture;
    }
    public static WorkspaceProStore ForLocalAppData(){
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrEmpty(local))throw new IOException("Local AppData unavailable.");
        return new(Path.Combine(local,"GlassKit","WorkspacePro"));
    }
    public string FilePath=>Path.Combine(root,DataFileName);
    public string BackupPath=>FilePath+".bak";
    public string LockPath=>FilePath+".lock";
    static string ValidateRawRoot(string value){
        ArgumentNullException.ThrowIfNull(value);
        if(!OperatingSystem.IsWindows())throw new ArgumentException("Windows local dedicated NTFS required.");
        var raw=value.Replace(Path.AltDirectorySeparatorChar,Path.DirectorySeparatorChar);
        if(raw.Length<4||!char.IsAsciiLetter(raw[0])||raw[1]!=':'||raw[2]!=Path.DirectorySeparatorChar||!Path.IsPathFullyQualified(raw))
            throw new ArgumentException("Local dedicated drive directory required.");
        foreach(var part in raw[3..].Split(Path.DirectorySeparatorChar))
            if(part.Length==0||part is "." or ".."||part.EndsWith(' ')||part.EndsWith('.')||
                part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||ReservedDevice(part))
                throw new ArgumentException("Unsafe raw Workspace Pro path component.");
        var full=Path.GetFullPath(raw);
        if(!string.Equals(full,raw,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Noncanonical Workspace Pro path.");
        return full;
    }
    static bool ReservedDevice(string part){
        int dot=part.IndexOf('.');string stem=(dot>=0?part[..dot]:part).TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
            stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
            (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }
    enum PathKind { Missing, File, Directory, Unsupported }
    static PathKind Kind(string name){
        try{
            var flags=File.GetAttributes(name);
            if((flags&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Device))!=0)return PathKind.Unsupported;
            return (flags&FileAttributes.Directory)!=0?PathKind.Directory:PathKind.File;
        }catch(FileNotFoundException){return PathKind.Missing;}
        catch(DirectoryNotFoundException){return PathKind.Missing;}
    }
    void CheckDirectory(bool exists=false){
        var drive=new DriveInfo(Path.GetPathRoot(root)!);
        if(drive.DriveType!=DriveType.Fixed||!string.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Workspace Pro needs local fixed NTFS.");
        for(DirectoryInfo? d=new(root);d!=null;d=d.Parent){
            var kind=Kind(d.FullName);
            if(kind!=PathKind.Directory&&(exists||kind!=PathKind.Missing))throw new IOException("Unsafe Workspace Pro directory.");
        }
    }
    static void CheckFile(string path){
        if(Kind(path) is not (PathKind.File or PathKind.Missing))throw new IOException("Unsafe Workspace Pro file.");
    }
    static string Hash(ReadOnlySpan<byte> bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static byte[] ReadBytes(string path){
        if(Kind(path)!=PathKind.File)throw new IOException("Workspace Pro needs a regular local file.");
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        long length=stream.Length;
        if(length is <=0 or >MaxBytes)throw new InvalidDataException("Invalid Workspace Pro size.");
        var bytes=new byte[(int)length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1||Kind(path)!=PathKind.File)throw new IOException("Workspace Pro file changed while reading.");
        return bytes;
    }
    WorkspaceStoredSnapshot ReadCore(){
        CheckDirectory();CheckFile(FilePath);
        if(Kind(FilePath)==PathKind.Missing){
            // A prior backup is evidence of missing current data, not permission
            // to create an empty profile library. Keep explicit backup read possible.
            if(Kind(BackupPath)!=PathKind.Missing)throw new InvalidDataException("Primary missing while backup exists; review recovery before editing.");
            return new(this,Guid.Empty,"",[]);
        }
        var raw=ReadBytes(FilePath);CheckDirectory();var decoded=WorkspaceProCodec.Decode(raw);
        return new(this,decoded.Generation,Hash(raw),decoded.Profiles);
    }
    public WorkspaceStoredSnapshot Read()=>ReadCore();
    /// <summary>Read-only prior profile preview. Never silently repairs or promotes backup.</summary>
    public ImmutableArray<WorkspaceProProfile>? ReadBackupPreview(){
        CheckDirectory();CheckFile(BackupPath);
        if(Kind(BackupPath)==PathKind.Missing)return null;
        var raw=ReadBytes(BackupPath);CheckDirectory();return WorkspaceProCodec.Decode(raw).Profiles;
    }
    bool Match(WorkspaceStoredSnapshot a,WorkspaceStoredSnapshot b)=>ReferenceEquals(a.Owner,this)&&ReferenceEquals(b.Owner,this)&&
        a.Generation==b.Generation&&a.Digest==b.Digest;
    WorkspaceStoreEdit Plan(WorkspaceStoredSnapshot before,WorkspaceEditOperation operation,string profileId,
        WorkspaceProProfile? profile=null,string? name=null){
        ArgumentNullException.ThrowIfNull(before);
        lock(gate){
            active=null;
            if(!ReferenceEquals(before.Owner,this))throw new InvalidDataException("Foreign Workspace Pro snapshot.");
            if(!WorkspaceContract.Id(profileId))throw new ArgumentException("Invalid exact profile ID.");
            var list=before.Profiles.ToBuilder();int index=-1;
            for(int i=0;i<list.Count;i++)if(list[i].Id==profileId){index=i;break;}
            switch(operation){
                case WorkspaceEditOperation.Create:
                case WorkspaceEditOperation.Import:
                    if(index>=0||profile is not {IsValid:true}||profile.Id!=profileId)throw new InvalidDataException("Invalid or duplicate profile.");
                    if(operation==WorkspaceEditOperation.Import){
                        // Imported data is a layout preference only. The caller
                        // sees the sanitized draft; no import path or file read.
                        profile=profile with{Slots=[..profile.Slots.Select(s=>s with{Token=null,LaunchProof=null})]};
                    }
                    list.Add(profile);break;
                case WorkspaceEditOperation.Save:
                    if(index<0||profile is not {IsValid:true}||profile.Id!=profileId||profile.Name!=list[index].Name)
                        throw new InvalidDataException("Save requires exact selected profile ID and unchanged name.");
                    list[index]=profile;break;
                case WorkspaceEditOperation.Rename:
                    if(index<0||!WorkspaceContract.Text(name,48))throw new InvalidDataException("Invalid exact rename.");
                    list[index]=list[index] with{Name=name!};break;
                case WorkspaceEditOperation.Delete:
                    if(index<0)throw new InvalidDataException("Exact profile not found.");list.RemoveAt(index);break;
                default:throw new InvalidDataException("Unknown edit operation.");
            }
            var after=list.ToImmutable();
            if(!WorkspaceProCodec.Valid(after))throw new InvalidDataException("Invalid/duplicate profile or persisted launch grant.");
            // Validates encoded byte bound and full semantic roundtrip, no storage write.
            _=WorkspaceProCodec.Encode(new Guid("00000000-0000-0000-0000-000000000001"),after);
            activeUndo=null;return active=new(operation,before,after,profileId,time());
        }
    }
    public WorkspaceStoreEdit PreviewCreate(WorkspaceStoredSnapshot before,WorkspaceProProfile profile){
        ArgumentNullException.ThrowIfNull(profile);return Plan(before,WorkspaceEditOperation.Create,profile.Id,profile);}
    public WorkspaceStoreEdit PreviewSave(WorkspaceStoredSnapshot before,string exactId,WorkspaceProProfile profile){
        ArgumentNullException.ThrowIfNull(profile);return Plan(before,WorkspaceEditOperation.Save,exactId,profile);}
    public WorkspaceStoreEdit PreviewRename(WorkspaceStoredSnapshot before,string exactId,string name)=>Plan(before,WorkspaceEditOperation.Rename,exactId,name:name);
    public WorkspaceStoreEdit PreviewDelete(WorkspaceStoredSnapshot before,string exactId)=>Plan(before,WorkspaceEditOperation.Delete,exactId);
    public WorkspaceStoreEdit PreviewImport(WorkspaceStoredSnapshot before,WorkspaceProProfile profile){
        ArgumentNullException.ThrowIfNull(profile);return Plan(before,WorkspaceEditOperation.Import,profile.Id,profile);}
    public void Dismiss(WorkspaceStoreEdit edit){lock(gate){if(ReferenceEquals(active,edit))active=null;}}
    static bool Expired(long issued,long now,long limit)=>issued<0||now<issued||unchecked((ulong)(now-issued))>(ulong)limit;
    public WorkspaceStoreResult Confirm(WorkspaceStoreEdit edit,bool confirmed){
        ArgumentNullException.ThrowIfNull(edit);
        lock(gate){
            if(!ReferenceEquals(active,edit))return new(WorkspaceStoreStatus.NotCurrent);
            active=null;
            if(!confirmed)return new(WorkspaceStoreStatus.Cancelled);
            return Publish(edit.Before,edit.After,edit.IssuedAt,PreviewLifetimeMs,issueUndo:true);
        }
    }
    public WorkspaceStoreResult Undo(WorkspaceStoreUndo receipt,bool confirmed){
        ArgumentNullException.ThrowIfNull(receipt);
        lock(gate){
            if(!ReferenceEquals(activeUndo,receipt))return new(WorkspaceStoreStatus.NotCurrent);
            activeUndo=null;active=null;
            if(!confirmed)return new(WorkspaceStoreStatus.Cancelled);
            return Publish(receipt.Applied,receipt.Prior,receipt.IssuedAt,UndoLifetimeMs,issueUndo:false);
        }
    }
    static bool Failure(Exception e)=>e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException;
    WorkspaceStoreResult Publish(WorkspaceStoredSnapshot expected,ImmutableArray<WorkspaceProProfile> next,long issued,long lifetime,bool issueUndo){
        if(Expired(issued,time(),lifetime))return new(WorkspaceStoreStatus.Expired);
        string? owned=null,digest=null;
        try{
            var observed=ReadCore();
            if(!Match(expected,observed))return new(WorkspaceStoreStatus.Conflict);
            if(WorkspaceProCodec.Same(observed.Profiles,next))return new(WorkspaceStoreStatus.Unchanged,observed);
            var generation=Guid.NewGuid();var bytes=WorkspaceProCodec.Encode(generation,next);digest=Hash(bytes);
            if(Expired(issued,time(),lifetime))return new(WorkspaceStoreStatus.Expired);
            // Only a confirmed, nonempty change can create the directory or lock.
            CheckDirectory();Directory.CreateDirectory(root);CheckDirectory(exists:true);
            CheckFile(LockPath);CheckFile(BackupPath);
            using var writer=new FileStream(LockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            CheckDirectory(exists:true);CheckFile(BackupPath);
            if(Kind(LockPath)!=PathKind.File)return new(WorkspaceStoreStatus.Unavailable);
            var underLock=ReadCore();
            if(!Match(observed,underLock))return new(WorkspaceStoreStatus.Conflict);
            if(Expired(issued,time(),lifetime))return new(WorkspaceStoreStatus.Expired);
            var temp=FilePath+"."+nonce().ToString("N")+".tmp";
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                owned=temp;output.Write(bytes);output.Flush(true);
            }
            CheckDirectory(exists:true);CheckFile(BackupPath);
            if(Kind(LockPath)!=PathKind.File||Kind(owned)!=PathKind.File||Hash(ReadBytes(owned))!=digest)
                return new(WorkspaceStoreStatus.Unavailable);
            var immediatelyBefore=ReadCore();
            if(!Match(underLock,immediatelyBefore))return new(WorkspaceStoreStatus.Conflict);
            if(Expired(issued,time(),lifetime))return new(WorkspaceStoreStatus.Expired);
            if(immediatelyBefore.IsMissing)File.Move(owned,FilePath,overwrite:false);
            else File.Replace(owned,FilePath,BackupPath,ignoreMetadataErrors:false);
            owned=null; // publication may have succeeded; no automatic retry after this point
            afterPublishFixture?.Invoke();
            var saved=ReadCore();
            if(saved.Generation!=generation||saved.Digest!=digest||!WorkspaceProCodec.Same(saved.Profiles,next))
                return new(WorkspaceStoreStatus.Unavailable);
            CheckFile(BackupPath);
            if(!immediatelyBefore.IsMissing&&Hash(ReadBytes(BackupPath))!=immediatelyBefore.Digest)
                return new(WorkspaceStoreStatus.Unavailable);
            long finished=time();
            if(issueUndo&&finished>=issued)activeUndo=new(saved,immediatelyBefore.Profiles,finished);
            return new(WorkspaceStoreStatus.Committed,saved,activeUndo);
        }catch(Exception e) when(Failure(e)){return new(WorkspaceStoreStatus.Unavailable);}
        finally{
            if(owned!=null&&digest!=null){
                // Only an exact byte-for-byte verified owned temporary is removed.
                // Preserve unfamiliar/truncated bytes when ownership is uncertain.
                try{CheckDirectory(exists:true);if(Kind(owned)==PathKind.File&&Hash(ReadBytes(owned))==digest)File.Delete(owned);}
                catch(Exception e) when(Failure(e)){}
            }
        }
    }
}
