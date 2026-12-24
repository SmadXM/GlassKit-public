namespace GlassKit.Dock.Search;

sealed class Catalog:IDisposable
{
    static readonly Environment.SpecialFolder[] Roots=[Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms,
        Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory];
    readonly List<FileSystemWatcher> watchers=[];
    readonly object gate=new();
    Task<Hit[]>? cache;
    DateTime expires;
    int generation;
    public void Prepare(){
        lock(gate){
            if(watchers.Count==0){
                foreach(var folder in Roots)try{
                    var watch=new FileSystemWatcher(Environment.GetFolderPath(folder),"*.lnk"){
                        IncludeSubdirectories=folder is Environment.SpecialFolder.Programs or Environment.SpecialFolder.CommonPrograms};
                    watch.Created+=Changed;watch.Deleted+=Changed;watch.Changed+=Changed;watch.Renamed+=Changed;
                    watch.EnableRaisingEvents=true;watchers.Add(watch);
                }catch(Exception){}
            }
            if(cache!=null&&DateTime.UtcNow<expires)return;
            expires=DateTime.UtcNow.AddMinutes(3);
            int version=generation;
            cache=Task.Run(()=>Read(version));
        }
    }
    void Changed(object sender,FileSystemEventArgs e){lock(gate){expires=DateTime.MinValue;}}
    public Task<Hit[]> Apps(){Prepare();lock(gate)return cache!;}
    public void Dispose(){
        Interlocked.Increment(ref generation);
        foreach(var w in watchers)w.Dispose();
        watchers.Clear();
    }
    static Hit App(string name,string path,string alias="")=>new("apps",name,"Приложение",path,"\uECAA",alias);
    Hit[] Read(int version){
        Dictionary<string,Hit> apps=new(StringComparer.OrdinalIgnoreCase);
        void Add(Hit hit){
            string key=hit.Title.Trim();
            if(key.Length>0)apps.TryAdd(key,hit);
        }
        foreach(var root in Roots){
            bool deep=root is Environment.SpecialFolder.Programs or Environment.SpecialFolder.CommonPrograms;
            try{
                var options=new EnumerationOptions{RecurseSubdirectories=deep,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
                foreach(string file in Directory.EnumerateFiles(Environment.GetFolderPath(root),"*.lnk",options)){
                    if(version!=generation)return [];
                    string name=Path.GetFileNameWithoutExtension(file);
                    if(!name.StartsWith("uninstall",StringComparison.OrdinalIgnoreCase))Add(App(name,file));
                }
            }catch(Exception){}
        }
        object? shell=null,folder=null,items=null;
        try{
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            folder=((dynamic)shell!).NameSpace("shell:AppsFolder");
            items=((dynamic)folder!).Items();
            int count=((dynamic)items!).Count;
            for(int i=0;i<count&&version==generation;i++){
                object? item=null;
                try{
                    item=((dynamic)items).Item(i);
                    string name=((dynamic)item!).Name,path=((dynamic)item).Path;
                    if(string.IsNullOrWhiteSpace(path)||path.Contains('"'))continue;
                    if(Path.IsPathFullyQualified(path)){
                        if(Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk")Add(App(name,path,Path.GetFileNameWithoutExtension(path)));
                    }else Add(App(name,@"shell:AppsFolder\"+path));
                }catch(Exception){}finally{Release(item);}
            }
        }catch(Exception){}finally{Release(items);Release(folder);Release(shell);}
        return apps.Values.ToArray();
    }
    internal static void Release(object? obj){if(obj!=null&&Marshal.IsComObject(obj))Marshal.FinalReleaseComObject(obj);}
}

static class FileProvider
{
    static readonly SemaphoreSlim gate=new(1,1);
    public static async Task<(Hit[] Items,bool Unavailable)> Find(string term,CancellationToken cancel){
        await Task.Delay(170,cancel);
        await gate.WaitAsync(cancel);
        try{return await Task.Run(()=>Query(term,cancel),cancel);}
        finally{gate.Release();}
    }
    static (Hit[],bool) Query(string term,CancellationToken cancel){
        object? connection=null,rows=null;
        var hits=new List<Hit>();
        try{
            connection=Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection")!);
            dynamic db=connection!;
            db.ConnectionTimeout=2;db.CommandTimeout=2;
            db.Open("Provider=Search.CollatorDSO.1;Extended Properties=\"Application=Windows\"");
            cancel.ThrowIfCancellationRequested();
            string pattern=term.Replace("'","''").Replace("[","[[]").Replace("%","[%]").Replace("_","[_]");
            rows=db.Execute("SELECT TOP 32 System.ItemPathDisplay, System.FileName, System.ItemType FROM SYSTEMINDEX "+
                $"WHERE System.ItemUrl LIKE 'file:%' AND System.FileName LIKE '%{pattern}%'");
            dynamic r=rows!;
            while(!r.EOF){
                cancel.ThrowIfCancellationRequested();
                string path=Convert.ToString(r.Fields[0].Value)??"",name=Convert.ToString(r.Fields[1].Value)??"";
                if(name.Length>0&&path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&Path.IsPathFullyQualified(path)&&
                    !path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)){
                    bool folder=Convert.ToString(r.Fields[2].Value)=="Directory";
                    hits.Add(new("files",name,Path.GetDirectoryName(path)??path,path,folder?"\uE8B7":"\uE8A5",IsDirectory:folder));
                }
                r.MoveNext();
            }
            return (hits.ToArray(),false);
        }catch(OperationCanceledException){throw;}
        catch(Exception){return ([],true);}
        finally{
            try{if(rows!=null)((dynamic)rows).Close();}catch(Exception){}
            try{if(connection!=null)((dynamic)connection).Close();}catch(Exception){}
            Catalog.Release(rows);Catalog.Release(connection);
        }
    }
}
