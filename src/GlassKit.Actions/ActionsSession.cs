using GlassKit.Core;
using System.IO;

namespace GlassKit.Actions;

// Serialized by the pane. No route dispatch outside ConfirmRun; no file write
// outside ConfirmEdit. Both phases check real persisted library identity.
internal sealed class ActionsSession{
    readonly RecipeStore store;readonly RecipeRunner runner;readonly Func<long> time;
    internal ActionsSession(RecipeStore store,IRecipeRoutes routes,Func<long> time){
        this.store=store;this.time=time;runner=new RecipeRunner(routes,time);
    }
    public RecipeStoreSnapshot? Snapshot{get;private set;}
    public bool NeedsRefresh{get;private set;}=true;
    public string Notice{get;private set;}="";
    public RecipeEditPreview? Edit{get;private set;}
    public RecipePreview? Run{get;private set;}
    SavedRecipeReference? reference;
    public RecipeExecution? Result{get;private set;}
    public long OfferedAt{get;private set;}
    public bool HasOffer=>Edit!=null||Run!=null;
    public long Remaining{
        get{long now=time();return HasOffer&&now>=OfferedAt&&unchecked((ulong)(now-OfferedAt))<=30000?30000-(now-OfferedAt):-1;}
    }
    public bool Available=>Snapshot!=null&&!NeedsRefresh;
    public IReadOnlyList<ActionRecipe> Recipes=>Snapshot?.Recipes??Array.Empty<ActionRecipe>();
    static bool Failed(Exception e)=>e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;
    void Stale(string detail){NeedsRefresh=true;Notice=detail;}
    public void Dismiss(){
        if(Edit!=null)store.Dismiss(Edit);
        if(Run!=null)runner.Dismiss(Run);
        Edit=null;Run=null;reference=null;
    }
    public void Cancel(){Dismiss();Notice="Предпросмотр отменён. Ничего не выполнялось.";}
    public void Back(){Result=null;Notice="";}
    public bool Refresh(){
        Dismiss();Result=null;
        try{
            Snapshot=store.Read();NeedsRefresh=false;Notice=Snapshot.Recipes.Count==0?"Пока нет сохранённых сценариев.":"";
            return true;
        }catch(Exception e) when(Failed(e)){
            Snapshot=null;Stale("Библиотека недоступна или неизвестного формата. Файл не изменён.");return false;
        }
    }
    public bool BeginEdit(RecipeEditOperation operation,string? exactName,ActionRecipe? recipe,string? renamed){
        Dismiss();Result=null;
        if(!Available||Snapshot is not {} snapshot)return false;
        try{
            Edit=operation switch{
                RecipeEditOperation.Create when recipe!=null=>store.PreviewCreate(snapshot,recipe),
                RecipeEditOperation.Save when exactName!=null&&recipe!=null=>store.PreviewSave(snapshot,exactName,recipe),
                RecipeEditOperation.Rename when exactName!=null&&renamed!=null=>store.PreviewRename(snapshot,exactName,renamed),
                RecipeEditOperation.Delete when exactName!=null=>store.PreviewDelete(snapshot,exactName),
                _=>throw new InvalidDataException("Invalid edit")
            };
            OfferedAt=time();Notice="";return true;
        }catch(Exception e) when(Failed(e)){Notice="Проверьте имя, порядок и число шагов. Изменения не сохранены.";return false;}
    }
    public RecipeEditResult? ConfirmEdit(){
        if(Edit is not {} offer)return null;
        Edit=null;var result=store.Confirm(offer,true);
        if((result.Status is RecipeEditStatus.Committed or RecipeEditStatus.Unchanged)&&result.Snapshot is {} actual){
            Snapshot=actual;NeedsRefresh=false;
        }else if(result.Status is RecipeEditStatus.Conflict or RecipeEditStatus.Unavailable)NeedsRefresh=true;
        Notice=result.Detail;
        return result;
    }
    public SavedRecipeReference? Selected(string exactName)=>Available?
        SavedRecipeCatalog.List(Snapshot!).SingleOrDefault(x=>string.Equals(x.Name,exactName,StringComparison.Ordinal)):null;
    public bool BeginRun(SavedRecipeReference offered){
        Dismiss();Result=null;
        if(!Available||SavedRecipeCatalog.Resolve(Snapshot!,offered)==null)return false;
        try{
            var fresh=store.Read();
            if(SavedRecipeCatalog.Resolve(fresh,offered) is not {} recipe){
                Stale("Библиотека изменилась. Обновите список до предпросмотра.");return false;
            }
            reference=offered;Run=runner.Preview(recipe);OfferedAt=time();Notice="";return true;
        }catch(Exception e) when(Failed(e)){Stale("Не удалось прочитать сценарий. Выполнение не начато.");return false;}
    }
    public RecipeExecution? ConfirmRun(CancellationToken cancel=default){
        if(Run is not {} preview||reference is not {} offered)return null;
        Run=null;reference=null;
        RecipeExecution Refused(){
            runner.Dismiss(preview);
            return new(RecipeOutcome.NotCurrent,Array.AsReadOnly(preview.Rows.Select(x=>new RecipeStepResult(
                x.Step,RecipeStepStatus.NotRun,"Сохранённый сценарий изменился")).ToArray()));
        }
        try{
            if(SavedRecipeCatalog.Resolve(store.Read(),offered)==null){
                Stale("Библиотека изменилась после предпросмотра. Ничего не запущено.");return Result=Refused();
            }
        }catch(Exception e) when(Failed(e)){
            Stale("Не удалось подтвердить сохранённый сценарий. Ничего не запущено.");return Result=Refused();
        }
        Notice="";
        return Result=runner.Execute(preview,true,cancel);
    }
}
