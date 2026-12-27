using System.Collections.Immutable;
using System.Text;
using System.Text.Json;

namespace GlassKit.Core.WorkspacePro;

// Closed local data format. No raw target window/session identifiers or path/
// launch authority. A future P3 grant adapter must be separately authorized.
internal static class WorkspaceProCodec
{
    static readonly UTF8Encoding StrictUtf8=new UTF8Encoding(false,true);
    internal static bool Valid(ImmutableArray<WorkspaceProProfile> profiles)=>
        !profiles.IsDefault&&profiles.Length<=WorkspaceProStore.MaximumProfiles&&
        profiles.All(p=>p is {IsValid:true}&&p.Slots.All(s=>s.LaunchProof==null))&&
        profiles.Select(p=>p.Id).Distinct(StringComparer.Ordinal).Count()==profiles.Length&&
        profiles.Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==profiles.Length;
    internal static bool Same(ImmutableArray<WorkspaceProProfile> a,ImmutableArray<WorkspaceProProfile> b)=>
        a.Length==b.Length&&a.Zip(b).All(pair=>pair.First.Same(pair.Second));
    static Dictionary<string,JsonElement> Object(JsonElement value,params string[] exact){
        if(value.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Workspace Pro object required.");
        var fields=new Dictionary<string,JsonElement>(StringComparer.Ordinal);
        foreach(var p in value.EnumerateObject()){
            if(!exact.Contains(p.Name,StringComparer.Ordinal)||!fields.TryAdd(p.Name,p.Value))
                throw new InvalidDataException("Unknown or duplicate Workspace Pro field.");
        }
        if(fields.Count!=exact.Length)throw new InvalidDataException("Missing Workspace Pro field.");
        return fields;
    }
    static string String(JsonElement value)=>value.ValueKind==JsonValueKind.String?
        value.GetString()??throw new InvalidDataException("Null string."):
        throw new InvalidDataException("String required.");
    static string? OptionalString(JsonElement value)=>value.ValueKind==JsonValueKind.Null?null:String(value);
    static int Number(JsonElement value)=>value.ValueKind==JsonValueKind.Number&&value.TryGetInt32(out int n)?n:
        throw new InvalidDataException("Exact integer required.");
    static long? Token(JsonElement value)=>value.ValueKind==JsonValueKind.Null?null:
        value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out long n)&&n>0?n:
        throw new InvalidDataException("Positive opaque token required.");
    static bool Boolean(JsonElement value)=>value.ValueKind switch{
        JsonValueKind.True=>true,JsonValueKind.False=>false,_=>throw new InvalidDataException("Boolean required.")};
    static WorkspaceRect Rect(JsonElement value){
        var d=Object(value,"l","t","r","b");
        var r=new WorkspaceRect(Number(d["l"]),Number(d["t"]),Number(d["r"]),Number(d["b"]));
        return r.IsValid?r:throw new InvalidDataException("Invalid saved rectangle.");
    }
    static WorkspacePlacement Placement(JsonElement value){
        var d=Object(value,"monitorId","work","normal","state","restoreMax");
        var state=String(d["state"]) switch{
            "Normal"=>WorkspaceWindowState.Normal,"Minimized"=>WorkspaceWindowState.Minimized,
            "Maximized"=>WorkspaceWindowState.Maximized,_=>throw new InvalidDataException("Unknown window state.")};
        var p=new WorkspacePlacement(String(d["monitorId"]),Rect(d["work"]),Rect(d["normal"]),state,Boolean(d["restoreMax"]));
        return p.IsValid?p:throw new InvalidDataException("Invalid saved placement.");
    }
    static WorkspaceSlot Slot(JsonElement value){
        var d=Object(value,"id","appProof","token","saved","launchProof");
        if(d["launchProof"].ValueKind!=JsonValueKind.Null)
            throw new InvalidDataException("Launch grant cannot originate from the persisted P1 profile.");
        var slot=new WorkspaceSlot(String(d["id"]),String(d["appProof"]),Token(d["token"]),Placement(d["saved"]));
        return slot.IsValid?slot:throw new InvalidDataException("Invalid slot.");
    }
    static WorkspaceProProfile Profile(JsonElement value){
        var d=Object(value,"id","name","slots","windowsStudio","macStudio");
        var slots=d["slots"];
        if(slots.ValueKind!=JsonValueKind.Array||slots.GetArrayLength() is <1 or >WorkspaceProProfile.MaximumSlots)
            throw new InvalidDataException("Invalid slot count.");
        var p=new WorkspaceProProfile(String(d["id"]),String(d["name"]),[..slots.EnumerateArray().Select(Slot)],
            OptionalString(d["windowsStudio"]),OptionalString(d["macStudio"]));
        return p.IsValid?p:throw new InvalidDataException("Invalid profile.");
    }
    internal static (Guid Generation,ImmutableArray<WorkspaceProProfile> Profiles) Decode(byte[] bytes){
        try{
            if(bytes.Length is <=0 or >WorkspaceProStore.MaxBytes)throw new InvalidDataException("Invalid Workspace Pro size.");
            using var json=JsonDocument.Parse(StrictUtf8.GetString(bytes),new JsonDocumentOptions{
                MaxDepth=12,AllowDuplicateProperties=false,AllowTrailingCommas=false,CommentHandling=JsonCommentHandling.Disallow});
            var d=Object(json.RootElement,"version","generation","profiles");
            if(Number(d["version"])!=WorkspaceProStore.Version||
                !Guid.TryParseExact(String(d["generation"]),"N",out var generation)||generation==Guid.Empty)
                throw new InvalidDataException("Unknown version or generation.");
            var value=d["profiles"];
            if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>WorkspaceProStore.MaximumProfiles)
                throw new InvalidDataException("Invalid profile count.");
            ImmutableArray<WorkspaceProProfile> profiles=[..value.EnumerateArray().Select(Profile)];
            if(!Valid(profiles))throw new InvalidDataException("Duplicate or invalid Workspace Pro profile.");
            return(generation,profiles);
        }catch(Exception e) when(e is JsonException or DecoderFallbackException or InvalidOperationException or ArgumentException){
            throw new InvalidDataException("Invalid Workspace Pro JSON.",e);
        }
    }
    static object EncodeRect(WorkspaceRect r)=>new{l=r.L,t=r.T,r=r.R,b=r.B};
    static object EncodePlacement(WorkspacePlacement p)=>new{
        monitorId=p.MonitorId,work=EncodeRect(p.Work),normal=EncodeRect(p.Normal),state=p.State.ToString(),restoreMax=p.RestoreMax};
    internal static byte[] Encode(Guid generation,ImmutableArray<WorkspaceProProfile> profiles){
        if(generation==Guid.Empty||!Valid(profiles))throw new InvalidDataException("Invalid Workspace Pro data.");
        var document=new{version=WorkspaceProStore.Version,generation=generation.ToString("N"),profiles=profiles.Select(p=>new{
            id=p.Id,name=p.Name,slots=p.Slots.Select(s=>new{id=s.Id,appProof=s.AppProof,token=s.Token,
                saved=EncodePlacement(s.Saved),launchProof=(string?)null}),windowsStudio=p.WindowsStudio,macStudio=p.MacStudio})};
        var bytes=JsonSerializer.SerializeToUtf8Bytes(document);
        var decoded=Decode(bytes); // strict byte bound and semantic exact roundtrip before any write
        if(decoded.Generation!=generation||!Same(profiles,decoded.Profiles))throw new InvalidDataException("Workspace Pro roundtrip failed.");
        return bytes;
    }
}
