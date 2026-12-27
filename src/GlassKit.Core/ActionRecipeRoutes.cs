namespace GlassKit.Core;

// A provider may expose a verified local module or be absent. Its proof identifies
// the offered target; the bool opener only means its known launch/show route
// accepted the request. No fallback to a query, process name, or arbitrary shell.
public sealed class RecipeOpenRoute(Func<string?> identity,Func<string,RecipeDispatch> open,string title){
    public RecipeProbe Probe(){
        try{
            var proof=identity();
            return string.IsNullOrEmpty(proof)?RecipeProbe.Missing(title+" недоступен"):RecipeProbe.Ready("Открыть "+title,proof);
        }catch(Exception){return RecipeProbe.Missing(title+" недоступен");}
    }
    public RecipeDispatch Dispatch(string expectedProof){
        var offer=Probe();
        if(!offer.Available||!string.Equals(offer.Proof,expectedProof,StringComparison.Ordinal))
            return new(RecipeDispatchStatus.Unavailable,"Модуль недоступен или изменился");
        try{
            var result=open(expectedProof);
            return result is {Status:RecipeDispatchStatus.RequestSent or RecipeDispatchStatus.Unavailable or RecipeDispatchStatus.Unconfirmed}?
                result:new(RecipeDispatchStatus.Unconfirmed,"Открытие не подтверждено: "+title);
        }catch(Exception){return new(RecipeDispatchStatus.Unconfirmed,"Открытие не подтверждено: "+title);}
    }
}
public interface IRecipeWorkspaceSelection{
    RecipeProbe Probe(string layout);
    RecipeDispatch Select(string layout,string expectedProof);
}
public sealed class ActionRecipeRoutes(RecipeOpenRoute? drop=null,RecipeOpenRoute? workspace=null,
    RecipeOpenRoute? mixer=null,RecipeOpenRoute? hub=null,IRecipeWorkspaceSelection? workspaceSelection=null):IRecipeRoutes{
    RecipeOpenRoute? Module(RecipeKind kind)=>kind switch{
        RecipeKind.OpenDrop=>drop,RecipeKind.OpenWorkspace=>workspace,RecipeKind.OpenMixer=>mixer,RecipeKind.OpenHub=>hub,_=>null};
    public RecipeProbe Probe(RecipeStep step){
        if(!RecipeJson.LegalStep(step))return RecipeProbe.Missing("Действие не поддерживается");
        if(step.Kind==RecipeKind.SelectWorkspace)
            return workspaceSelection?.Probe(step.Layout!)??RecipeProbe.Missing("Выбор набора недоступен в этом модуле");
        return Module(step.Kind)?.Probe()??RecipeProbe.Missing("Модуль не предоставил это действие");
    }
    public RecipeDispatch Dispatch(RecipeStep step,string expectedProof){
        if(!RecipeJson.LegalStep(step))return new(RecipeDispatchStatus.Unavailable,"Действие не поддерживается");
        if(step.Kind==RecipeKind.SelectWorkspace)return workspaceSelection?.Select(step.Layout!,expectedProof)
            ??new(RecipeDispatchStatus.Unavailable,"Выбор набора недоступен");
        return Module(step.Kind)?.Dispatch(expectedProof)??new(RecipeDispatchStatus.Unavailable,"Модуль недоступен");
    }

    // Existing co-shipped locators and launch method only. Probe acquires a short
    // read lease and closes it. Dispatch re-acquires the identical proof and keeps
    // the file/ancestor handles in scope until the existing opener has returned.
    // The launcher still uses a pathname; do not promise atomic image identity.
    static string? LocalLocate(Func<string,Func<string,bool>,string?> locate,string origin,Func<string,bool> exists)=>
        FeatureModuleLink.LocalNtfsOrigin(origin)?locate(origin,exists):null;
    static RecipeOpenRoute KnownModule(Func<string,Func<string,bool>,string?> locate,string title)=>
        new(()=>{
            using var pinned=PinnedRecipeFile.Open(LocalLocate(locate,AppContext.BaseDirectory,File.Exists));
            return pinned?.Proof;
        },expected=>{
            using var pinned=PinnedRecipeFile.Open(LocalLocate(locate,AppContext.BaseDirectory,File.Exists));
            if(pinned==null||!string.Equals(pinned.Proof,expected,StringComparison.Ordinal))
                return new(RecipeDispatchStatus.Unavailable,"Локальный модуль изменился или недоступен");
            bool pathRefused=false;
            bool launched=WorkspaceLink.ShowStandalone((origin,exists)=>{
                var path=LocalLocate(locate,origin,exists);
                if(pinned.VerifySamePath(path))return pinned.PathName;
                pathRefused=true;return null;
            });
            return pathRefused?new(RecipeDispatchStatus.Unavailable,"Путь модуля изменился"):
                launched?new(RecipeDispatchStatus.RequestSent,"Запрос открытия отправлен: "+title):
                new(RecipeDispatchStatus.Unconfirmed,"Открытие не подтверждено: "+title);
        },title);
    public static ActionRecipeRoutes Bundled(IRecipeWorkspaceSelection? selection=null,RecipeOpenRoute? mixer=null,RecipeOpenRoute? hub=null)=>
        new(KnownModule(DropLink.Locate,"Glass Drop"),KnownModule(WorkspaceLink.Locate,"Glass Workspace"),
            mixer,hub,selection);
}
