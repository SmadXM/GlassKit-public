using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GlassKit.Core;

/// <summary>Optimistic field-level update with an exclusive cross-process file lock.
/// Unedited fields (including fields from later versions) remain untouched.
/// Arrays are atomic: conflicting edits require reloading rather than losing items.</summary>
public static class SettingsTransaction
{
    static JsonObject Object<T>(T value)=>JsonSerializer.SerializeToNode(value) as JsonObject??throw new InvalidDataException("Object settings required.");

    static void Patch(JsonObject destination,JsonObject latest,JsonObject original,JsonObject requested,string prefix)
    {
        foreach(var (name,after) in requested){
            original.TryGetPropertyValue(name,out var before);
            if(JsonNode.DeepEquals(before,after))continue;
            latest.TryGetPropertyValue(name,out var now);
            if(before is JsonObject b&&after is JsonObject a&&now is JsonObject c&&destination[name] is JsonObject d)
                Patch(d,c,b,a,prefix+name+".");
            else{
                if(!JsonNode.DeepEquals(now,before)&&!JsonNode.DeepEquals(now,after))
                    throw new IOException("Настройки изменились в другом окне: "+prefix+name+". Откройте настройки заново.");
                if(!JsonNode.DeepEquals(now,after))destination[name]=after?.DeepClone();
            }
        }
    }
    static void FillMissing(JsonObject raw,JsonObject defaults){
        foreach(var (key,value) in defaults){
            if(!raw.ContainsKey(key))raw[key]=value?.DeepClone();
            else if(raw[key] is JsonObject child&&value is JsonObject source)FillMissing(child,source);
        }
    }
    public static T Merge<T>(T current,T original,T requested){
        var latest=Object(current);var result=(JsonObject)latest.DeepClone();
        Patch(result,latest,Object(original),Object(requested),"");
        return result.Deserialize<T>()??throw new InvalidDataException();
    }
    public static bool Confirmed<T>(T current,T original,T requested){
        try{
            var latest=Object(current);var result=(JsonObject)latest.DeepClone();
            Patch(result,latest,Object(original),Object(requested),"");
            return JsonNode.DeepEquals(latest,result);
        }catch(IOException){return false;}
    }
    public static T Locked<T>(string lockPath,Func<T> action){
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockPath))!);
        var timer=Stopwatch.StartNew();
        FileStream held;
        while(true){
            try{held=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);break;}
            catch(IOException) when(timer.ElapsedMilliseconds<1500){Thread.Sleep(15);}
        }
        using(held)return action();
    }
    // Keep the entire exclusive transaction on a worker; never hold part of it across an await.
    public static Task<T> UpdateAsync<T>(string file,T original,T requested,Func<string,T> validate)=>
        Task.Run(()=>Update(file,original,requested,validate));
    public static T Update<T>(string file,T original,T requested,Func<string,T> validate) => Locked(file+".lock",()=>{
        T current;JsonObject raw;
        try{
            string existing=File.ReadAllText(file);
            current=validate(existing);
            raw=JsonNode.Parse(existing) as JsonObject??throw new InvalidDataException();
        }catch(FileNotFoundException){current=original;raw=Object(original);}
        var latest=Object(current);
        FillMissing(raw,latest);
        Patch(raw,latest,Object(original),Object(requested),"");
        string json=raw.ToJsonString();
        T confirmed=validate(json);
        string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var bytes=System.Text.Encoding.UTF8.GetBytes(json);output.Write(bytes);output.Flush(true);
            }
            File.Move(temporary,file,true);
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
        return confirmed;
    });
}
public static class StartupOwnership
{
    public static bool CanChange(string? registered,string expected)=>registered==null||string.Equals(registered,expected,StringComparison.OrdinalIgnoreCase);
    public static bool IsOwned(string? registered,string expected)=>string.Equals(registered,expected,StringComparison.OrdinalIgnoreCase);
}
