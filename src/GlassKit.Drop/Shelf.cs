namespace GlassKit.Drop;

internal enum ShelfState { File, Folder, Missing, Unavailable, Checking }
internal sealed record Entry(string Path,bool Pinned=false);
internal sealed class Shelf
{
    public const int Limit=256;
    internal readonly List<Entry> Items=[];
    internal static readonly StringComparer Match=StringComparer.OrdinalIgnoreCase;
    // Explicit, local, absolute Windows paths only. Never enumerate directories or open file contents.
    internal static string? Local(string? value){
        if(string.IsNullOrEmpty(value)||value.Length>32760||value.Length<3||!char.IsAsciiLetter(value[0])||
            value[1]!=':'||value[2] is not ('\\' or '/')||value.AsSpan(2).Contains(':')||value.IndexOfAny(['*','?','"','<','>','|'])>=0||
            value.Any(char.IsControl))return null;
        try{
            var path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
            if(Path.GetPathRoot(path) is not {} root||new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))return null;
            return path;
        }catch(Exception e) when(e is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException){return null;}
    }
    internal static ShelfState Status(string path){
        if(Local(path) is not {} p)return ShelfState.Unavailable;
        try{
            var root=Path.GetPathRoot(p)!;var cur=root;FileAttributes a=File.GetAttributes(root);
            // Do not traverse reparse points (including cloud placeholders or links to remote shares).
            foreach(var segment in p[root.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){
                if((a&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return ShelfState.Unavailable;
                cur=Path.Combine(cur,segment);a=File.GetAttributes(cur);
            }
            if((a&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return ShelfState.Unavailable;
            return a.HasFlag(FileAttributes.Directory)?ShelfState.Folder:ShelfState.File;
        }catch(FileNotFoundException){return ShelfState.Missing;}catch(DirectoryNotFoundException){return ShelfState.Missing;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){return ShelfState.Unavailable;}
    }
    internal static bool Available(ShelfState s)=>s is ShelfState.File or ShelfState.Folder;
    internal int Add(IEnumerable<string> paths,Func<string,bool>? allow=null){
        int n=0;foreach(var path in paths.Take(Limit*2)){
            if(Items.Count>=Limit)break;
            if(Local(path) is not {} p||allow?.Invoke(p)==false||Items.Any(e=>Match.Equals(e.Path,p))||!Available(Status(p)))continue;
            Items.Add(new(p));n++;
        }return n;
    }
    internal void Pin(IEnumerable<string> paths){var set=paths.ToHashSet(Match);bool next=Items.Any(e=>set.Contains(e.Path)&&!e.Pinned);
        for(int i=0;i<Items.Count;i++)if(set.Contains(Items[i].Path))Items[i]=Items[i] with{Pinned=next};}
    internal void Remove(IEnumerable<string> paths){var set=paths.ToHashSet(Match);Items.RemoveAll(e=>set.Contains(e.Path));}
    internal void Clear()=>Items.Clear();
    internal static DragDropEffects Effect(DragDropEffects allowed)=>allowed.HasFlag(DragDropEffects.Copy)?DragDropEffects.Copy:DragDropEffects.None;
    internal static string[] Paths(IDataObject data){
        try{return data.GetDataPresent(DataFormats.FileDrop,false)&&data.GetData(DataFormats.FileDrop,false) is string[] files?files:[];}
        catch(Exception e) when(e is System.Runtime.InteropServices.ExternalException or InvalidOperationException or NotSupportedException){return [];}
    }
    internal DataObject? Outgoing(IEnumerable<string> paths){
        var selected=paths.ToHashSet(Match);
        var files=Items.Where(e=>selected.Contains(e.Path)&&Available(Status(e.Path))).Select(e=>e.Path).ToArray();
        if(files.Length==0)return null;var d=new DataObject();d.SetData(DataFormats.FileDrop,files,false);return d;
    }
}