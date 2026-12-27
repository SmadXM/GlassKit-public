using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace GlassKit.Hub;
record Manifest(string Id,string Version,string Architecture,string MinimumHub,string Entry,string Runtime,Dictionary<string,string> Files);
record Selection(string Current,string? Previous);
record Package(Manifest Info,byte[] ManifestBytes,Dictionary<string,byte[]> Bytes);

static class Packages
{
    internal static bool SupportsMinimumHub(string? required)=>Version.TryParse(required,out var min)&&min<=typeof(Packages).Assembly.GetName().Version;
    static string location=Path.Combine(SharedLook.Root,"Hub","location.txt");
    public static string Root=>File.Exists(location)?File.ReadAllText(location):Path.Combine(SharedLook.Root,"Managed");
    public static void Choose(){
        if(new[]{"Dock","Audio"}.Any(id=>File.Exists(Index(id))))throw new IOException("Сначала удалите управляемые установки.");
        var dialog=new OpenFolderDialog{Title="Выберите родительскую папку установок"};
        if(dialog.ShowDialog()!=true)return;
        var path=Path.Combine(dialog.FolderName,"GlassKit.Managed");
        if(Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any())throw new IOException("Выберите пустое расположение");
        Directory.CreateDirectory(path);Check(path);
        Directory.CreateDirectory(Path.GetDirectoryName(location)!);
        File.WriteAllText(location,path);
    }
    static string Index(string id)=>Path.Combine(Root,id+".json");
    public static Selection? Read(string id){
        if(!File.Exists(Index(id)))return null;
        return JsonSerializer.Deserialize<Selection>(File.ReadAllText(Index(id)),JsonSerializerOptions.Strict)??throw new InvalidDataException("Повреждён индекс установок");
    }
    public static string Folder(string id,string version){
        if(id is not ("Audio" or "Dock")||!Version.TryParse(version,out var v)||v.ToString()!=version)
            throw new InvalidDataException("Недопустимый модуль или версия");
        return Path.Combine(Root,id,version);
    }
    public static string? Active(string id)=>Read(id) is {} s?Path.Combine(Folder(id,s.Current),"GlassKit."+id+".exe"):null;
    static void Check(string path){
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent)
            if(dir.Exists&&dir.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("Ссылки в пути установки запрещены");
    }
    static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static Manifest Parse(byte[] bytes){
        var info=JsonSerializer.Deserialize<Manifest>(bytes,JsonSerializerOptions.Strict)??throw new InvalidDataException("Нет манифеста");
        Folder(info.Id,info.Version);
        string name="GlassKit."+info.Id;
        if(info.Architecture!="x64"||info.Runtime!="Microsoft.WindowsDesktop.App 10.0"||info.Entry!=name+".exe"||
           !SupportsMinimumHub(info.MinimumHub))
            throw new InvalidDataException("Пакет несовместим с этой версией GlassKit x64");
        string[] files=[info.Entry,name+".dll",name+".runtimeconfig.json",name+".deps.json","GlassKit.Core.dll",
            "GlassKit.Design.dll","GlassKit.Rendering.Native.dll","GlassKit.Rendering.Interop.dll"];
        // Legacy Dock and Audio use eight payload files. Current Dock also bundles this exact WinRT pair.
        if(info.Id=="Dock"&&info.Files?.Count==10)files=[..files,"Microsoft.Windows.SDK.NET.dll","WinRT.Runtime.dll"];
        if(info.Files==null||files.Length!=info.Files.Count||!files.All(info.Files.ContainsKey))
            throw new InvalidDataException("Состав или пути файлов не разрешены");
        // Digests are distributed with Hub separately from the imported archives.
        var catalog=Path.Combine(AppContext.BaseDirectory,"trusted.txt");
        if(!File.Exists(catalog)||!File.ReadLines(catalog).Contains(Hash(bytes)))
            throw new InvalidDataException("Манифест отсутствует в доверенном каталоге этой сборки");
        return info;
    }
    static byte[] Unpack(ZipArchiveEntry entry,int limit){
        if(entry.Length<=0||entry.Length>limit)throw new InvalidDataException("Недопустимый размер файла");
        using var stream=entry.Open();
        var bytes=new byte[(int)entry.Length];stream.ReadExactly(bytes);
        if(stream.ReadByte()!=-1)throw new InvalidDataException("Повреждённый архив");
        return bytes;
    }
    // Discovery validates the same bytes as import, but does not keep an installation payload.
    public static Package Inspect(string zip)=>InspectCore(zip,true,CancellationToken.None);
    internal static Manifest InspectOffer(string zip,CancellationToken cancel)=>InspectCore(zip,false,cancel).Info;
    static Package InspectCore(string zip,bool retain,CancellationToken cancel){
        cancel.ThrowIfCancellationRequested();
        if(new FileInfo(zip).Length>32*1024*1024)throw new InvalidDataException("Пакет слишком большой");
        using var archive=ZipFile.OpenRead(zip);
        if(archive.Entries.Count is not (9 or 11)||archive.GetEntry("manifest.json") is not {} header)
            throw new InvalidDataException("Ожидается ZIP модуля с манифестом и штатным набором файлов");
        var bytes=Unpack(header,16384);
        var info=Parse(bytes);
        if(archive.Entries.Count!=info.Files.Count+1)throw new InvalidDataException("Состав архива не соответствует манифесту");
        var files=new Dictionary<string,byte[]>();
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var scratch=retain?null:new byte[32*1024];
        foreach(var entry in archive.Entries){
            cancel.ThrowIfCancellationRequested();
            if(entry==header)continue;
            if(!info.Files.TryGetValue(entry.FullName,out var digest)||!seen.Add(entry.FullName))
                throw new InvalidDataException("Посторонний путь или повтор файла");
            int limit=info.Id=="Dock"&&entry.FullName=="Microsoft.Windows.SDK.NET.dll"?32*1024*1024:8*1024*1024;
            string actual;
            if(retain){
                var data=Unpack(entry,limit);actual=Hash(data);files.Add(entry.FullName,data);
            }else{
                // Read exactly the declared and bounded size, then ensure there is no trailing data.
                long remaining=entry.Length;if(remaining<=0||remaining>limit)throw new InvalidDataException("Недопустимый размер файла");
                using var input=entry.Open();
                using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                while(remaining>0){
                    cancel.ThrowIfCancellationRequested();
                    int count=(int)Math.Min(scratch!.Length,remaining);
                    input.ReadExactly(scratch,0,count);hash.AppendData(scratch,0,count);remaining-=count;
                }
                if(input.ReadByte()!=-1)throw new InvalidDataException("Повреждённый архив");
                actual=Convert.ToHexString(hash.GetHashAndReset());
            }
            if(actual!=digest)throw new InvalidDataException("Неверная контрольная сумма файла "+entry.FullName);
        }
        return new(info,bytes,files);
    }
    public static void Install(Package package){
        var m=package.Info;var dir=Folder(m.Id,m.Version);
        Check(dir);
        if(Directory.Exists(dir)){Verify(m.Id,m.Version);return;}
        var temp=dir+"."+Guid.NewGuid();
        Directory.CreateDirectory(temp);
        try{
            foreach(var (name,bytes) in package.Bytes)File.WriteAllBytes(Path.Combine(temp,name),bytes);
            File.WriteAllBytes(Path.Combine(temp,"manifest.json"),package.ManifestBytes);
            Directory.Move(temp,dir);
        }finally{
            if(Directory.Exists(temp)){
                foreach(var name in package.Bytes.Keys.Append("manifest.json"))File.Delete(Path.Combine(temp,name));
                Directory.Delete(temp);
            }
        }
        Verify(m.Id,m.Version);
    }
    public static void Verify(string id,string version){
        var dir=Folder(id,version);Check(dir);
        var files=Directory.GetFileSystemEntries(dir);
        if(files.Length is not (9 or 11)||files.Any(f=>File.GetAttributes(f).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("Содержимое установки изменено");
        var m=Parse(File.ReadAllBytes(Path.Combine(dir,"manifest.json")));
        if(m.Id!=id||m.Version!=version)throw new InvalidDataException("Подмена версии");
        if(files.Length!=m.Files.Count+1)throw new InvalidDataException("Состав установки не соответствует манифесту");
        foreach(var (name,hash) in m.Files){
            using var stream=File.OpenRead(Path.Combine(dir,name));
            if(Convert.ToHexString(SHA256.HashData(stream))!=hash)throw new InvalidDataException("Файлы установки изменены");
        }
    }
    public static void Select(string id,Selection? next){
        Check(Root);
        var file=Index(id);
        if(next==null){File.Delete(file);return;}
        var temp=file+"."+Guid.NewGuid();
        File.WriteAllText(temp,JsonSerializer.Serialize(next));File.Move(temp,file,true);
    }
    public static void Remove(string id,string version){
        Verify(id,version);
        var dir=Folder(id,version);
        var file=Path.Combine(dir,"manifest.json");
        foreach(var name in Parse(File.ReadAllBytes(file)).Files.Keys)File.Delete(Path.Combine(dir,name));
        File.Delete(file);Directory.Delete(dir);
    }
}
