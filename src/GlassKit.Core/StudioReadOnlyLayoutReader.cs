using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GlassKit.Core.Studio;

public enum StudioObservedStatus { Available, Unavailable, Malformed, ChangedDuringRead, UnsafePath, IoFailure }
public enum StudioObservedSource { None, CenterV2, WidgetsV1 }
public sealed class StudioObservedLayoutSnapshot
{
    internal StudioObservedLayoutSnapshot(StudioSettingsSnapshot values,string centerHash,string widgetsHash,DateTimeOffset captured)
    {Values=values;CenterSha256=centerHash;WidgetsSha256=widgetsHash;CapturedAtUtc=captured;}
    public StudioSettingsSnapshot Values{get;}
    public string CenterSha256{get;}
    public string WidgetsSha256{get;}
    public DateTimeOffset CapturedAtUtc{get;}
}
public sealed record StudioObservedReadResult(StudioObservedStatus Status,StudioObservedSource Source,StudioObservedLayoutSnapshot? Observed);

// Explicit read-only observer. No fallback to v1 Center, defaults, sample,
// registry, IPC, or settings writes/lock creation. File names never derived
// from profile IDs. A trusted host supplies the exact managed root; the
// production factory is evaluated only after an explicit UI comparison.
public sealed class StudioReadOnlyLayoutReader
{
    public const int MaxBytes=256*1024;
    const string CenterName="control-center-layouts-v2.json",WidgetName="widgets-v1.json";
    readonly string root;
    static readonly UTF8Encoding StrictUtf8=new(false,true);
    public static StudioReadOnlyLayoutReader ForManagedLocalAppData(){
        var local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(string.IsNullOrEmpty(local))throw new IOException("Managed settings root unavailable.");
        return new(Path.Combine(local,"GlassKit"));
    }
    public StudioReadOnlyLayoutReader(string managedRoot){
        if(!OperatingSystem.IsWindows()||string.IsNullOrWhiteSpace(managedRoot)||managedRoot.Length is <4 or >1024||
            !char.IsAsciiLetter(managedRoot[0])||managedRoot[1]!=':'||managedRoot[2]!='\\'||
            managedRoot[3..].IndexOfAny(Path.GetInvalidPathChars())>=0||managedRoot[3..].IndexOfAny([':', '/', '*','?','<','>','"','|'])>=0)
            throw new ArgumentException("Literal local Windows managed root required.");
        foreach(var part in managedRoot[3..].Split('\\'))
            if(part.Length==0||part is "." or ".."||part.EndsWith('.')||part.EndsWith(' ')||ReservedWindowsName(part))
                throw new ArgumentException("Unsafe managed root.");
        root=Path.GetFullPath(managedRoot);
        if(!string.Equals(root,managedRoot,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Canonical managed root required.");
    }
    static bool ReservedWindowsName(string part){
        string stem=part.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"||
            stem.Length==4&&(stem.StartsWith("COM",StringComparison.Ordinal)||stem.StartsWith("LPT",StringComparison.Ordinal))&&
            (stem[3] is >= '1' and <= '9' or '¹' or '²' or '³');
    }
    sealed class UnsafePathException:IOException{internal UnsafePathException():base("Unsafe managed settings path."){}}
    [StructLayout(LayoutKind.Sequential)] struct FileInfoNative
    {public uint Attr;public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;public uint Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo;}
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint disposition,uint flags,nint template);
    [DllImport("kernel32",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle h,out FileInfoNative info);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder path,uint size,uint flags);
    const uint UnsafeAttrs=0x40|0x400|0x1000|0x40000|0x400000; // DEVICE, REPARSE, OFFLINE, RECALL_ON_OPEN/DATA_ACCESS
    static SafeFileHandle OpenPart(string name,bool directory){
        var handle=CreateFileW(name,directory?0x80u:0x80000000u,directory?3u:1u,0,3,
            0x00200000u|0x00100000u|(directory?0x02000000u:0u),0); // OPEN_REPARSE_POINT, OPEN_NO_RECALL
        if(handle.IsInvalid){int error=Marshal.GetLastWin32Error();handle.Dispose();if(error is 2 or 3)throw new FileNotFoundException();throw new IOException("Managed file open failed.");}
        if(!GetFileInformationByHandle(handle,out var attrs)||(attrs.Attr&UnsafeAttrs)!=0||((attrs.Attr&16)!=0)!=directory){handle.Dispose();throw new UnsafePathException();}
        return handle;
    }
    byte[] Read(StudioObservedSource source){
        string drive=root[..3];var info=new DriveInfo(drive);
        // Fixed local NTFS requirement before any ancestor or file IO; never
        // follow mapped/network/removable volumes or cloud/offline placeholders.
        if(info.DriveType!=DriveType.Fixed||!string.Equals(info.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase))throw new UnsafePathException();
        string path=Path.Combine(root,source==StudioObservedSource.CenterV2?CenterName:WidgetName);
        var directories=new List<SafeFileHandle>();
        try{
            directories.Add(OpenPart(drive,true));string current=drive;
            foreach(var segment in root[3..].Split('\\')){current=Path.Combine(current,segment);directories.Add(OpenPart(current,true));}
            using var handle=OpenPart(path,false);
            var resolved=new StringBuilder(2048);uint lengthPath=GetFinalPathNameByHandleW(handle,resolved,(uint)resolved.Capacity,0);
            if(lengthPath==0||lengthPath>=resolved.Capacity||!string.Equals(@"\\?\"+path,resolved.ToString(),StringComparison.OrdinalIgnoreCase))throw new UnsafePathException();
            using var file=new FileStream(handle,FileAccess.Read);
            long length=file.Length;
            if(length is <=0 or >MaxBytes)throw new InvalidDataException("Managed settings size invalid.");
            var bytes=new byte[(int)length];file.ReadExactly(bytes);
            if(file.ReadByte()!=-1)throw new IOException("Managed file grew during capture.");
            return bytes;
        }finally{for(int i=directories.Count-1;i>=0;i--)directories[i].Dispose();}
    }
    static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));
    static StudioObservedReadResult Fail(StudioObservedStatus status,StudioObservedSource source)=>new(status,source,null);

    public StudioObservedReadResult Capture(){
        StudioObservedSource source=StudioObservedSource.CenterV2;
        try{
            byte[] center=Read(source);source=StudioObservedSource.WidgetsV1;byte[] widgets=Read(source);
            var centerHash=Hash(center);var widgetHash=Hash(widgets);
            // Bounded second capture detects observed file changes across our
            // read window. No cross-file atomicity or ABA guarantee; no lock is
            // created. The result is a momentary observed file snapshot only.
            source=StudioObservedSource.CenterV2;
            if(Hash(Read(source))!=centerHash)return Fail(StudioObservedStatus.ChangedDuringRead,source);
            source=StudioObservedSource.WidgetsV1;
            if(Hash(Read(source))!=widgetHash)return Fail(StudioObservedStatus.ChangedDuringRead,source);
            source=StudioObservedSource.CenterV2;var centerValues=ParseCenter(center);
            source=StudioObservedSource.WidgetsV1;var widgetValues=ParseWidgets(widgets);
            var values=new StudioSettingsSnapshot(centerValues,widgetValues);
            if(!values.IsValid)throw new InvalidDataException("Invalid managed layout.");
            return new(StudioObservedStatus.Available,StudioObservedSource.None,new(values,centerHash,widgetHash,DateTimeOffset.UtcNow));
        }
        catch(UnsafePathException){return Fail(StudioObservedStatus.UnsafePath,source);}
        catch(FileNotFoundException){return Fail(StudioObservedStatus.Unavailable,source);}
        catch(DirectoryNotFoundException){return Fail(StudioObservedStatus.Unavailable,source);}
        catch(Exception e) when(e is InvalidDataException or JsonException or DecoderFallbackException or InvalidOperationException)
        {return Fail(StudioObservedStatus.Malformed,source);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {return Fail(StudioObservedStatus.IoFailure,source);}
    }

    static JsonDocument Document(byte[] bytes)=>JsonDocument.Parse(StrictUtf8.GetString(bytes),
        new JsonDocumentOptions{MaxDepth=12,AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow});
    static Dictionary<string,JsonElement> Object(JsonElement element,string[] required,string[]? optional=null){
        if(element.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Settings object expected.");
        var fields=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var p in element.EnumerateObject()){
            if(!required.Contains(p.Name,StringComparer.Ordinal)&&!(optional??[]).Contains(p.Name,StringComparer.Ordinal))
                throw new InvalidDataException("Unknown settings field.");
            if(!fields.TryAdd(p.Name,p.Value))throw new InvalidDataException("Duplicate settings field.");
        }
        if(required.Any(k=>!fields.ContainsKey(k)))throw new InvalidDataException("Required settings field absent.");
        return fields;
    }
    static int Version(JsonElement value,int supported){
        if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out int n)||n!=supported)
            throw new InvalidDataException("Unsupported settings version.");
        return n;
    }
    static ImmutableArray<string> Keys(JsonElement value,int max){
        if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>max)
            throw new InvalidDataException("Settings array invalid.");
        var b=ImmutableArray.CreateBuilder<string>();
        foreach(var item in value.EnumerateArray()){
            if(item.ValueKind!=JsonValueKind.String||item.GetString() is not {} id)throw new InvalidDataException("Settings key invalid.");
            b.Add(id);
        }
        return b.ToImmutable();
    }
    static StudioCenterModeSnapshot ParseCenterMode(JsonElement element){
        var f=Object(element,["Version","Order","Hidden"]);
        var mode=new StudioCenterModeSnapshot(Version(f["Version"],1),Keys(f["Order"],StudioLayout.CenterIds.Length),
            Keys(f["Hidden"],StudioLayout.CenterIds.Length));
        if(!mode.IsValid)throw new InvalidDataException("Invalid center mode layout.");
        return mode;
    }
    static StudioCenterSnapshot ParseCenter(byte[] bytes){
        using var json=Document(bytes);
        var f=Object(json.RootElement,["Version","Windows","Mac"]);
        return new StudioCenterSnapshot(Version(f["Version"],2),ParseCenterMode(f["Windows"]),ParseCenterMode(f["Mac"]));
    }
    static StudioWidgetSnapshot ParseWidgets(byte[] bytes){
        using var json=Document(bytes);
        var f=Object(json.RootElement,["Version","Enabled","Order","Hidden","Wide"],
            ["Point","City","Fahrenheit","Feels","CompactDescription","DockTemperature","Adapter","Video","Drive"]);
        // Only type-check known non-layout scalars; never extract provider
        // string values into the observed model or any diagnostic.
        foreach(var key in new[]{"City","Adapter","Video","Drive"})
            if(f.TryGetValue(key,out var metaString)&&metaString.ValueKind!=JsonValueKind.String)
                throw new InvalidDataException("Invalid widget metadata type.");
        if(f.TryGetValue("Point",out var point)&&point.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            throw new InvalidDataException("Invalid widget metadata type.");
        foreach(var key in new[]{"Fahrenheit","Feels","CompactDescription","DockTemperature"})
            if(f.TryGetValue(key,out var metaBool)&&metaBool.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Invalid widget metadata type.");
        if(f["Enabled"].ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new InvalidDataException("Invalid widget enabled field.");
        var result=new StudioWidgetSnapshot(Version(f["Version"],1),f["Enabled"].GetBoolean(),
            Keys(f["Order"],StudioLayout.WidgetIds.Length),Keys(f["Hidden"],StudioLayout.WidgetIds.Length),Keys(f["Wide"],StudioLayout.WidgetIds.Length));
        if(!result.IsValid)throw new InvalidDataException("Invalid widgets layout.");
        return result;
    }
}
