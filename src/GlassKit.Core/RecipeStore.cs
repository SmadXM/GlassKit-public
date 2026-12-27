using System.Security.Cryptography;

namespace GlassKit.Core;

public enum RecipeEditOperation { Create, Save, Rename, Delete }
public enum RecipeEditStatus { Committed, Unchanged, Cancelled, Expired, NotCurrent, Conflict, Unavailable }

public sealed class RecipeStoreSnapshot{
    internal RecipeStore Owner{get;}
    public string Revision{get;}
    public IReadOnlyList<ActionRecipe> Recipes{get;}
    internal RecipeStoreSnapshot(RecipeStore owner,string revision,IEnumerable<ActionRecipe> recipes){
        Owner=owner;Revision=revision;Recipes=Array.AsReadOnly(recipes.ToArray());
    }
}

public sealed class RecipeEditPreview{
    internal long CreatedAt{get;}
    readonly byte[] data;
    internal ReadOnlySpan<byte> Data=>data;
    public RecipeEditOperation Operation{get;}
    public RecipeStoreSnapshot Before{get;}
    public IReadOnlyList<ActionRecipe> After{get;}
    public string? OldName{get;}
    public string? NewName{get;}
    internal RecipeEditPreview(RecipeEditOperation operation,RecipeStoreSnapshot before,ActionRecipe[] after,
        string? oldName,string? newName,byte[] data,long createdAt){
        Operation=operation;Before=before;After=Array.AsReadOnly(after.ToArray());OldName=oldName;NewName=newName;
        this.data=data.ToArray();CreatedAt=createdAt;
    }
}

public sealed record RecipeEditResult(RecipeEditStatus Status,RecipeStoreSnapshot? Snapshot,string Detail);

// Only a dedicated, local, pre-existing trusted settings directory is accepted.
// No directory creation/fallback, import paths, free-form filenames or shell.
// Cooperating instances use an exclusive fixed sidecar lock for compare/commit.
// Exact raw-byte revisions and a final re-read protect cooperating writers, not
// arbitrary hostile filesystem actors between path checks and same-dir move.
public sealed class RecipeStore{
    public const string DataFileName="actions-v1.json",LockFileName="actions-v1.lock";
    const string Missing="missing";
    const long Lifetime=30000;
    readonly string root,file,lockFile;
    readonly Func<long> time;
    readonly Func<Guid> nonce;
    readonly Action? postMoveFixture;
    readonly object gate=new();
    RecipeEditPreview? active;
    public RecipeStore(string root,Func<long>? monotonicMilliseconds=null)
        :this(root,monotonicMilliseconds,Guid.NewGuid){}
    // Internal deterministic fixture seams only: unique temp collision and
    // external mutation/failure between publication and mandatory readback.
    internal RecipeStore(string root,Func<long>? monotonicMilliseconds,Func<Guid> tempNonce,Action? postMoveFixture=null){
        this.root=ValidateRawRoot(root);
        file=Path.Combine(this.root,DataFileName);lockFile=Path.Combine(this.root,LockFileName);
        time=monotonicMilliseconds??(()=>Environment.TickCount64);
        nonce=tempNonce??throw new ArgumentNullException(nameof(tempNonce));
        this.postMoveFixture=postMoveFixture;
    }
    static string ValidateRawRoot(string root){
        ArgumentNullException.ThrowIfNull(root);
        // Inspect literal components before GetFullPath can collapse traversal,
        // device or trailing dot/space aliases. Only a dedicated directory
        // inside a local drive is eligible, never the drive root itself.
        string raw=root.Replace(Path.AltDirectorySeparatorChar,Path.DirectorySeparatorChar);
        if(raw.Length<4||!char.IsAsciiLetter(raw[0])||raw[1]!=':'||
           raw[2]!=Path.DirectorySeparatorChar||!Path.IsPathFullyQualified(raw))
            throw new ArgumentException("Local settings directory required",nameof(root));
        foreach(string part in raw[3..].Split(Path.DirectorySeparatorChar)){
            if(part.Length==0||part is "." or ".."||part.EndsWith(' ')||part.EndsWith('.')||
               part.IndexOfAny(Path.GetInvalidFileNameChars())>=0||ReservedDevice(part))
                throw new ArgumentException("Noncanonical or reserved settings directory",nameof(root));
        }
        var canonical=Path.GetFullPath(raw);
        if(!string.Equals(canonical,raw,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Noncanonical settings directory",nameof(root));
        return canonical;
    }
    static bool ReservedDevice(string part){
        int dot=part.IndexOf('.');
        string stem=(dot>=0?part[..dot]:part).TrimEnd(' ').ToUpperInvariant();
        if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")return true;
        return stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
            (stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }
    enum PathKind { Missing, File, Directory, Unsupported }
    static PathKind Kind(string name){
        try{
            var flags=File.GetAttributes(name);
            if((flags&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Device))!=0)
                return PathKind.Unsupported;
            return (flags&FileAttributes.Directory)!=0?PathKind.Directory:PathKind.File;
        }catch(FileNotFoundException){return PathKind.Missing;}
        catch(DirectoryNotFoundException){return PathKind.Missing;}
    }
    void RequireRoot(){
        var drive=new DriveInfo(Path.GetPathRoot(root)!);
        if(drive.DriveType!=DriveType.Fixed||!string.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Recipe store requires local fixed NTFS");
        for(DirectoryInfo? directory=new(root);directory!=null;directory=directory.Parent)
            if(Kind(directory.FullName)!=PathKind.Directory)throw new IOException("Unsafe or missing recipe settings directory");
    }
    static string Revision(ReadOnlySpan<byte> data)=>"sha256:"+Convert.ToHexString(SHA256.HashData(data));
    static byte[] ReadBytes(string path){
        if(Kind(path)!=PathKind.File)throw new IOException("Recipe data is not a regular local file");
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        long length=stream.Length;
        if(length<=0||length>RecipeJson.MaximumBytes)throw new InvalidDataException("Recipe file size");
        var data=new byte[(int)length];stream.ReadExactly(data);
        if(stream.Length!=length||Kind(path)!=PathKind.File)throw new IOException("Recipe data changed");
        return data;
    }
    static IReadOnlyList<ActionRecipe> Parse(byte[] data){
        try{return RecipeJson.Read(data);}
        catch(Exception e) when(e is InvalidOperationException or ArgumentException){throw new InvalidDataException("Invalid recipe data",e);}
    }
    RecipeStoreSnapshot ReadCore(){
        RequireRoot();
        if(Kind(file)==PathKind.Missing)return new(this,Missing,[]);
        var data=ReadBytes(file);RequireRoot();
        return new(this,Revision(data),Parse(data));
    }
    /// <summary>Fail closed on unreadable/unsupported content. Never create or repair on read.</summary>
    public RecipeStoreSnapshot Read()=>ReadCore();

    RecipeEditPreview Plan(RecipeStoreSnapshot snapshot,RecipeEditOperation operation,string? oldName,
        string? newName,ActionRecipe? recipe){
        ArgumentNullException.ThrowIfNull(snapshot);
        lock(gate){
            active=null;
            if(!ReferenceEquals(snapshot.Owner,this))throw new InvalidDataException("Foreign recipe snapshot");
            var list=snapshot.Recipes.ToList();
            int selected=oldName==null?-1:list.FindIndex(x=>string.Equals(x.Name,oldName,StringComparison.Ordinal));
            bool Taken(string name,int omit=-1)=>list.Where((_,i)=>i!=omit)
                .Any(x=>StringComparer.OrdinalIgnoreCase.Equals(x.Name,name));
            switch(operation){
                case RecipeEditOperation.Create:
                    if(recipe==null||Taken(recipe.Name))throw new InvalidDataException("Recipe name already exists or missing");
                    list.Add(recipe);break;
                case RecipeEditOperation.Save:
                    if(selected<0||recipe==null||!string.Equals(recipe.Name,oldName,StringComparison.Ordinal))
                        throw new InvalidDataException("Save requires exact existing recipe name");
                    list[selected]=recipe;break;
                case RecipeEditOperation.Rename:
                    if(selected<0||newName==null||!RecipeJson.LegalName(newName)||Taken(newName,selected))
                        throw new InvalidDataException("Invalid or duplicate new recipe name");
                    list[selected]=new ActionRecipe(newName,list[selected].Steps);break;
                case RecipeEditOperation.Delete:
                    if(selected<0)throw new InvalidDataException("Exact recipe not found");
                    list.RemoveAt(selected);break;
                default:throw new InvalidDataException("Unsupported recipe edit");
            }
            byte[] data=RecipeJson.Write(list); // validates complete result, order and all existing limits
            var roundTrip=Parse(data);
            if(roundTrip.Count!=list.Count||list.Where((x,i)=>x.Name!=roundTrip[i].Name||!x.Steps.SequenceEqual(roundTrip[i].Steps)).Any())
                throw new InvalidDataException("Recipe cannot be stored exactly");
            return active=new(operation,snapshot,roundTrip.ToArray(),oldName,newName,data,time());
        }
    }
    public RecipeEditPreview PreviewCreate(RecipeStoreSnapshot snapshot,ActionRecipe recipe){
        ArgumentNullException.ThrowIfNull(recipe);return Plan(snapshot,RecipeEditOperation.Create,null,recipe.Name,recipe);
    }
    public RecipeEditPreview PreviewSave(RecipeStoreSnapshot snapshot,string exactName,ActionRecipe recipe){
        ArgumentNullException.ThrowIfNull(recipe);return Plan(snapshot,RecipeEditOperation.Save,exactName,recipe.Name,recipe);
    }
    public RecipeEditPreview PreviewRename(RecipeStoreSnapshot snapshot,string exactName,string newName)=>
        Plan(snapshot,RecipeEditOperation.Rename,exactName,newName,null);
    public RecipeEditPreview PreviewDelete(RecipeStoreSnapshot snapshot,string exactName)=>
        Plan(snapshot,RecipeEditOperation.Delete,exactName,null,null);
    public void Dismiss(RecipeEditPreview preview){lock(gate){if(ReferenceEquals(active,preview))active=null;}}
    static bool Failed(Exception e)=>e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    static RecipeEditResult Conflict()=>new(RecipeEditStatus.Conflict,null,"Рецепты изменились. Обновите список и предпросмотр.");
    static RecipeEditResult Unavailable()=>new(RecipeEditStatus.Unavailable,null,"Не удалось подтвердить запись. Обновите список; не повторяйте автоматически.");
    public RecipeEditResult Confirm(RecipeEditPreview preview,bool confirmed){
        ArgumentNullException.ThrowIfNull(preview);
        lock(gate){
            if(!ReferenceEquals(active,preview))return new(RecipeEditStatus.NotCurrent,null,"Предпросмотр больше не актуален");
            active=null;
            if(!confirmed)return new(RecipeEditStatus.Cancelled,null,"Изменение отменено");
            bool Expired(){long now=time();return now<preview.CreatedAt||unchecked((ulong)(now-preview.CreatedAt))>(ulong)Lifetime;}
            RecipeEditResult Expiry()=>new(RecipeEditStatus.Expired,null,"Предпросмотр устарел");
            if(Expired())return Expiry();
            string? owned=null;
            string next=Revision(preview.Data);
            try{
                var current=ReadCore(); // no lock file creation for a known stale revision
                if(current.Revision!=preview.Before.Revision)return Conflict();
                if(current.Revision==next)return new(RecipeEditStatus.Unchanged,current,"Рецепты не изменились");
                if(Expired())return Expiry();
                if(Kind(lockFile) is not (PathKind.File or PathKind.Missing))return Unavailable();
                // Presence is not the lock. FileShare.None serializes cooperative
                // writers, also if they are in separate Windows sessions.
                using var writer=new FileStream(lockFile,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                RequireRoot();
                if(Kind(lockFile)!=PathKind.File)return Unavailable();
                current=ReadCore();
                if(current.Revision!=preview.Before.Revision)return Conflict();
                if(Expired())return Expiry();
                string temp=file+"."+nonce().ToString("N")+".tmp";
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    owned=temp;
                    output.Write(preview.Data);output.Flush(true);
                }
                // Compare exact raw bytes again: other programs may ignore the
                // sidecar. Do not claim immunity to external path races.
                RequireRoot();
                if(Kind(lockFile)!=PathKind.File||Kind(owned)!=PathKind.File||Revision(ReadBytes(owned))!=next)
                    return Unavailable();
                current=ReadCore();
                if(current.Revision!=preview.Before.Revision)return Conflict();
                if(Expired())return Expiry();
                File.Move(owned,file,current.Revision!=Missing); // same directory; if initially missing, never overwrite
                owned=null; // publication may have succeeded even if verification fails
                postMoveFixture?.Invoke();
                var persisted=ReadCore();
                if(persisted.Revision!=next)return Unavailable();
                return new(RecipeEditStatus.Committed,persisted,"Рецепты сохранены");
            }catch(Exception e) when(Failed(e)){return Unavailable();}
            finally{
                if(owned!=null){
                    // Never remove a pre-existing colliding path. If an owned
                    // temporary file cannot be verified after failure, preserve it.
                    try{RequireRoot();if(Kind(owned)==PathKind.File&&Revision(ReadBytes(owned))==next)File.Delete(owned);}
                    catch(Exception e) when(Failed(e)){}
                }
            }
        }
    }
}
