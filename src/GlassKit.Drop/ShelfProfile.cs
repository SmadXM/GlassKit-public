using System.Text.Json;
namespace GlassKit.Drop;
// Existence of this separate current-user profile is the affirmative preference.
// It records ordered paths + pin flags, never files, previews or data in appearance settings.
internal sealed class ShelfProfile(string file)
{
    internal string FileName=>file;
    string Parent=>Path.GetDirectoryName(file)!;
    internal bool UserItem(string p)=>!Shelf.Match.Equals(p,Parent)&&!p.StartsWith(Parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    bool SafeParent()=>Shelf.Status(Parent) is ShelfState.Missing or ShelfState.Folder;
    internal bool Load(Shelf model){
        try{
            if(!SafeParent()||Shelf.Status(file)!=ShelfState.File)return false;
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(stream.Length>1048576)return false;
            var data=JsonSerializer.Deserialize<Doc>(stream);if(data is not {Version:1,Items:not null}||data.Items.Length>Shelf.Limit)return false;
            var seen=new HashSet<string>(Shelf.Match);
            foreach(var e in data.Items)if(e is not null&&Shelf.Local(e.Path) is {} p&&UserItem(p)&&seen.Add(p))model.Items.Add(new(p,e.Pinned));
            return true;
        }catch(Exception e) when(e is JsonException or IOException or UnauthorizedAccessException or ArgumentException){return false;}
    }
    private sealed record Doc(int Version,Entry[] Items);
    internal bool Save(Shelf shelf){
        if(!SafeParent())return false;
        string? tmp=null;
        try{
            Directory.CreateDirectory(Parent);
            if(Shelf.Status(Parent)!=ShelfState.Folder||Shelf.Status(file) is not (ShelfState.File or ShelfState.Missing))return false;
            byte[] data=JsonSerializer.SerializeToUtf8Bytes(new Doc(1,shelf.Items.ToArray()));
            if(data.Length>1048576)return false;
            string name=Path.Combine(Parent,Guid.NewGuid().ToString("N")+".tmp");
            using(var output=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None)){tmp=name;output.Write(data);}
            File.Move(tmp,file,true);tmp=null;return true;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return false;}
        finally{if(tmp!=null){try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}}}
    }
    internal bool Forget(){
        if(!SafeParent())return false;var s=Shelf.Status(file);
        if(s==ShelfState.Missing)return true;if(s!=ShelfState.File)return false;
        try{File.Delete(file);return true;}catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
}