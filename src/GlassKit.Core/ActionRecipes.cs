using System.Collections.ObjectModel;
using System.Text.Json;

namespace GlassKit.Core;

public enum RecipeKind { OpenDrop, OpenWorkspace, OpenMixer, OpenHub, SelectWorkspace }
public enum RecipeFailure { Abort, Skip }
public sealed record RecipeStep(RecipeKind Kind,RecipeFailure Failure,string? Layout=null);
public sealed class ActionRecipe{
    public string Name{get;}
    public IReadOnlyList<RecipeStep> Steps{get;}
    public ActionRecipe(string name,IEnumerable<RecipeStep> steps){
        if(!RecipeJson.LegalName(name))throw new InvalidDataException("Invalid recipe name");
        var copy=steps.Take(RecipeJson.MaximumSteps+1).ToArray();
        if(copy.Length is <1 or >RecipeJson.MaximumSteps||!copy.All(RecipeJson.LegalStep)||
            copy.Count(x=>x.Kind==RecipeKind.SelectWorkspace)>1)throw new InvalidDataException("Invalid recipe steps");
        Name=name;Steps=Array.AsReadOnly(copy);
    }
}
public static class RecipeJson{
    public const int MaximumSteps=6,MaximumRecipes=16,MaximumBytes=32768;
    internal static bool LegalName(string? value)=>value is {Length:>0 and <=48}&&value.Trim()==value&&
        value.All(c=>!char.IsControl(c)&&char.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.Format);
    internal static bool LegalStep(RecipeStep? step)=>step!=null&&Enum.IsDefined(step.Kind)&&Enum.IsDefined(step.Failure)&&
        (step.Kind==RecipeKind.SelectWorkspace?LegalName(step.Layout):step.Layout==null);
    static RecipeKind Kind(string name)=>name switch{
        "open-drop"=>RecipeKind.OpenDrop,"open-workspace"=>RecipeKind.OpenWorkspace,
        "open-mixer"=>RecipeKind.OpenMixer,"open-hub"=>RecipeKind.OpenHub,
        "select-workspace"=>RecipeKind.SelectWorkspace,_=>throw new InvalidDataException("Unsupported recipe kind")};
    static string Kind(RecipeKind kind)=>kind switch{
        RecipeKind.OpenDrop=>"open-drop",RecipeKind.OpenWorkspace=>"open-workspace",
        RecipeKind.OpenMixer=>"open-mixer",RecipeKind.OpenHub=>"open-hub",
        RecipeKind.SelectWorkspace=>"select-workspace",_=>throw new InvalidDataException("Unsupported recipe kind")};
    static void Exact(JsonElement item,params string[] keys){
        if(item.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Object required");
        var found=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in item.EnumerateObject())if(!keys.Contains(p.Name,StringComparer.Ordinal)||!found.Add(p.Name))
            throw new InvalidDataException("Unknown or duplicate property");
        if(found.Count!=keys.Length)throw new InvalidDataException("Missing property");
    }
    static string String(JsonElement item,string key){
        if(!item.TryGetProperty(key,out var v)||v.ValueKind!=JsonValueKind.String)throw new InvalidDataException("String required");
        return v.GetString()!;
    }
    static JsonElement[] ArrayOf(JsonElement item,string key,int min,int max){
        var value=item.GetProperty(key);
        if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()<min||value.GetArrayLength()>max)
            throw new InvalidDataException("Invalid list");
        return value.EnumerateArray().ToArray();
    }
    static ActionRecipe[] Validated(IEnumerable<ActionRecipe> recipes){
        var list=recipes.Take(MaximumRecipes+1).ToArray();
        if(list.Length>MaximumRecipes||list.Any(x=>x==null)||list.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Length)
            throw new InvalidDataException("Invalid or duplicate recipe names");
        return list;
    }
    public static IReadOnlyList<ActionRecipe> Read(ReadOnlyMemory<byte> data){
        if(data.Length==0||data.Length>MaximumBytes)throw new InvalidDataException("Recipe file size");
        try{
            using var doc=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=8});
            var root=doc.RootElement;Exact(root,"version","recipes");
            var version=root.GetProperty("version");
            if(version.ValueKind!=JsonValueKind.Number||!version.TryGetInt32(out int v)||v!=1)throw new InvalidDataException("Recipe version");
            var all=new List<ActionRecipe>();
            foreach(var item in ArrayOf(root,"recipes",0,MaximumRecipes)){
                Exact(item,"name","steps");var steps=new List<RecipeStep>();
                foreach(var node in ArrayOf(item,"steps",1,MaximumSteps)){
                    if(node.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Step object");
                    var kind=Kind(String(node,"kind"));
                    if(kind==RecipeKind.SelectWorkspace)Exact(node,"kind","failure","layout");else Exact(node,"kind","failure");
                    var policy=String(node,"failure") switch{"abort"=>RecipeFailure.Abort,"skip"=>RecipeFailure.Skip,_=>throw new InvalidDataException("Unknown failure policy")};
                    steps.Add(new(kind,policy,kind==RecipeKind.SelectWorkspace?String(node,"layout"):null));
                }
                all.Add(new(String(item,"name"),steps));
            }
            return Array.AsReadOnly(Validated(all));
        }catch(JsonException e){throw new InvalidDataException("Malformed recipe data",e);}
    }
    public static byte[] Write(IEnumerable<ActionRecipe> recipes){
        var list=Validated(recipes);
        using var buffer=new MemoryStream();
        using(var json=new Utf8JsonWriter(buffer)){
            json.WriteStartObject();json.WriteNumber("version",1);json.WriteStartArray("recipes");
            foreach(var recipe in list){
                json.WriteStartObject();json.WriteString("name",recipe.Name);json.WriteStartArray("steps");
                foreach(var step in recipe.Steps){
                    json.WriteStartObject();json.WriteString("kind",Kind(step.Kind));
                    json.WriteString("failure",step.Failure==RecipeFailure.Abort?"abort":"skip");
                    if(step.Kind==RecipeKind.SelectWorkspace)json.WriteString("layout",step.Layout);
                    json.WriteEndObject();
                }
                json.WriteEndArray();json.WriteEndObject();
            }
            json.WriteEndArray();json.WriteEndObject();
        }
        if(buffer.Length>MaximumBytes)throw new InvalidDataException("Recipe file size");
        return buffer.ToArray();
    }
}

// Probe may read local facts. It must not launch, select, place, toggle, or write.
// Proof is a bounded stable identity of the offered action, not an arbitrary command.
public sealed record RecipeProbe(bool Available,string Description,string Proof){
    public static RecipeProbe Ready(string description,string proof)=>new(true,description,proof);
    public static RecipeProbe Missing(string description)=>new(false,description,"");
}
public enum RecipeDispatchStatus { RequestSent, LayoutSelected, Unavailable, Unconfirmed }
public sealed record RecipeDispatch(RecipeDispatchStatus Status,string Detail);
public interface IRecipeRoutes{
    RecipeProbe Probe(RecipeStep step);
    RecipeDispatch Dispatch(RecipeStep step,string expectedProof);
}
public sealed record RecipePreviewRow(RecipeStep Step,RecipeProbe Probe);
public sealed class RecipePreview{
    internal long CreatedAt{get;}
    public string Name{get;}
    public IReadOnlyList<RecipePreviewRow> Rows{get;}
    public bool CanExecute=>Rows.Any(x=>x.Probe.Available)&&Rows.All(x=>x.Probe.Available||x.Step.Failure==RecipeFailure.Skip);
    internal RecipePreview(string name,RecipePreviewRow[] rows,long created){
        Name=name;Rows=Array.AsReadOnly(rows.ToArray());CreatedAt=created;
    }
}
public enum RecipeStepStatus { NotRun, RequestSent, LayoutSelected, Skipped, Blocked, Unconfirmed }
public enum RecipeOutcome { Completed, CompletedWithSkips, Blocked, Partial, Cancelled, Expired, NotCurrent }
public sealed record RecipeStepResult(RecipeStep Step,RecipeStepStatus Status,string Detail);
public sealed record RecipeExecution(RecipeOutcome Outcome,IReadOnlyList<RecipeStepResult> Rows);

// Explicit, short-lived, single-use preview on an instance. A second preview
// supersedes the first. Routes are re-probed before any dispatch and again per step.
// A partial/unconfirmed write never causes an automatic retry or undo.
public sealed class RecipeRunner(IRecipeRoutes routes,Func<long>? monotonicMilliseconds=null){
    readonly object gate=new();
    readonly Func<long> time=monotonicMilliseconds??(()=>Environment.TickCount64);
    RecipePreview? active;bool executing;
    const long Lifetime=30000;
    static bool Text(string? s)=>s is {Length:>0 and <=256}&&s.All(c=>!char.IsControl(c));
    RecipeProbe Probe(RecipeStep step){
        try{
            var value=routes.Probe(step);
            if(value==null||!Text(value.Description)||value.Available&&(value.Proof is not {Length:>0 and <=512}||value.Proof.Any(char.IsControl))||!value.Available&&value.Proof!="")
                return RecipeProbe.Missing("Не подтверждена доступность");
            return value;
        }catch(Exception){return RecipeProbe.Missing("Не удалось проверить доступность");}
    }
    public RecipePreview Preview(ActionRecipe recipe){
        ArgumentNullException.ThrowIfNull(recipe);
        lock(gate){
            if(executing)throw new InvalidOperationException("Recipe already executing");
            active=null;
            var rows=recipe.Steps.Select(step=>new RecipePreviewRow(step,Probe(step))).ToArray();
            return active=new RecipePreview(recipe.Name,rows,time());
        }
    }
    public void Dismiss(RecipePreview preview){lock(gate){if(ReferenceEquals(active,preview))active=null;}}
    public RecipeExecution Execute(RecipePreview preview,bool confirmed,CancellationToken cancel=default){
        ArgumentNullException.ThrowIfNull(preview);
        var results=preview.Rows.Select(x=>new RecipeStepResult(x.Step,RecipeStepStatus.NotRun,"Не выполнялось")).ToArray();
        RecipeExecution Done(RecipeOutcome state)=>new(state,Array.AsReadOnly(results));
        bool Expired(){long now=time();return now<preview.CreatedAt||unchecked((ulong)(now-preview.CreatedAt))>(ulong)Lifetime;}
        void Row(int i,RecipeStepStatus state,string detail)=>results[i]=new(preview.Rows[i].Step,state,detail);
        lock(gate){
            if(executing||!ReferenceEquals(active,preview))return Done(RecipeOutcome.NotCurrent);
            active=null;
            if(!confirmed||cancel.IsCancellationRequested)return Done(RecipeOutcome.Cancelled);
            if(Expired())return Done(RecipeOutcome.Expired);
            executing=true;
        }
        bool ran=false,skipped=false;
        RecipeOutcome Interrupted()=>ran?RecipeOutcome.Partial:RecipeOutcome.Blocked;
        bool Skip(int i,string reason){
            if(preview.Rows[i].Step.Failure==RecipeFailure.Skip){Row(i,RecipeStepStatus.Skipped,reason);skipped=true;return true;}
            Row(i,RecipeStepStatus.Blocked,reason);return false;
        }
        try{
            // Preflight all rows before dispatch so a required unavailable/stale
            // step cannot surprise the user after earlier steps have run.
            bool blocked=false;
            for(int i=0;i<preview.Rows.Count;i++){
                if(cancel.IsCancellationRequested)return Done(RecipeOutcome.Cancelled);
                if(Expired())return Done(RecipeOutcome.Expired);
                var offered=preview.Rows[i];
                if(!offered.Probe.Available){if(!Skip(i,offered.Probe.Description))blocked=true;continue;}
                if(Probe(offered.Step)!=offered.Probe&&!Skip(i,"Условия изменились; обновите предпросмотр"))blocked=true;
            }
            if(blocked||!preview.CanExecute||results.All(x=>x.Status!=RecipeStepStatus.NotRun))return Done(RecipeOutcome.Blocked);
            for(int i=0;i<preview.Rows.Count;i++){
                if(results[i].Status!=RecipeStepStatus.NotRun)continue;
                if(cancel.IsCancellationRequested)return Done(ran?RecipeOutcome.Partial:RecipeOutcome.Cancelled);
                if(Expired())return Done(ran?RecipeOutcome.Partial:RecipeOutcome.Expired);
                var offered=preview.Rows[i];
                if(Probe(offered.Step)!=offered.Probe){if(Skip(i,"Условия изменились; обновите предпросмотр"))continue;return Done(Interrupted());}
                if(cancel.IsCancellationRequested)return Done(ran?RecipeOutcome.Partial:RecipeOutcome.Cancelled);
                if(Expired())return Done(ran?RecipeOutcome.Partial:RecipeOutcome.Expired);
                RecipeDispatch result;
                try{result=routes.Dispatch(offered.Step,offered.Probe.Proof);}
                catch(Exception){result=new(RecipeDispatchStatus.Unconfirmed,"Не подтверждено исполнителем");}
                if(result!=null&&Text(result.Detail)){
                    if(result.Status==RecipeDispatchStatus.Unavailable){
                        if(Skip(i,result.Detail))continue;return Done(Interrupted());
                    }
                    bool selection=offered.Step.Kind==RecipeKind.SelectWorkspace;
                    if(!selection&&result.Status==RecipeDispatchStatus.RequestSent||selection&&result.Status==RecipeDispatchStatus.LayoutSelected){
                        Row(i,selection?RecipeStepStatus.LayoutSelected:RecipeStepStatus.RequestSent,result.Detail);ran=true;continue;
                    }
                }
                Row(i,RecipeStepStatus.Unconfirmed,"Действие не подтверждено; следующие шаги остановлены");
                return Done(RecipeOutcome.Partial); // provider may already have acted
            }
            return Done(skipped?(ran?RecipeOutcome.CompletedWithSkips:RecipeOutcome.Blocked):RecipeOutcome.Completed);
        }finally{lock(gate){executing=false;}}
    }
}
