using System.Collections.Immutable;
using System.IO;
using GlassKit.Core.WorkspacePro;

namespace GlassKit.WorkspacePro;

// Serialized by the editor. All disk mutations require P1 explicit preview and
// confirm; capture is a pure read-only draft, never a request to place or launch.
internal sealed class EditorSession
{
    readonly WorkspaceProStore store;readonly IReadOnlyCaptureSource source;readonly Func<string> freshId;readonly Func<long> time;
    WorkspaceStoredSnapshot? snapshot;WorkspaceStoreUndo? undo;
    readonly HashSet<string> selection=new(StringComparer.Ordinal);
    internal CaptureInventory? Inventory{get;private set;}
    internal WorkspaceStoreEdit? Edit{get;private set;}
    internal string? SelectedId{get;private set;}
    internal string Notice{get;private set;}="";
    internal bool NeedsReload{get;private set;}
    internal bool Fallback{get;private set;}
    internal bool CanEdit=>snapshot!=null&&!NeedsReload;
    internal bool CanUndo=>CanEdit&&undo!=null&&Edit==null;
    internal long RemainingMs{get{long now=time();return Edit is {} edit&&now>=edit.IssuedAt&&unchecked((ulong)(now-edit.IssuedAt))<=(ulong)WorkspaceProStore.PreviewLifetimeMs?WorkspaceProStore.PreviewLifetimeMs-(now-edit.IssuedAt):-1;}}
    internal bool CanConfirm=>RemainingMs>=0;
    internal void ReportError(){Notice="Операция недоступна или итог не подтверждён. Никакого автоматического повтора.";}
    internal int SelectedCount=>selection.Count;
    internal bool Chosen(string id)=>selection.Contains(id);
    internal ImmutableArray<WorkspaceProProfile> Profiles=>snapshot?.Profiles??[];
    internal WorkspaceProProfile? Selected=>Profiles.FirstOrDefault(p=>p.Id==SelectedId);
    internal WorkspaceProProfile? Displayed=>Edit?.After.FirstOrDefault(p=>p.Id==Edit.ProfileId)??Selected;
    internal ImmutableArray<GeometryPreview> GeometryRows{
        get{
            if(Displayed is not {} p)return [];
            return [..p.Slots.Select(s=>{
                WorkspacePlacement? target=null;bool used=false;
                if(Inventory is {} inventory)WorkspaceGeometry.TryTarget(s.Saved,inventory.Monitors,Fallback,out target,out used);
                return new GeometryPreview(s,target,used);
            })];
        }
    }
    internal EditorSession(WorkspaceProStore store,IReadOnlyCaptureSource source,Func<string>? freshId=null,Func<long>? monotonic=null){
        this.store=store;this.source=source;this.freshId=freshId??(()=>"profile-"+Guid.NewGuid().ToString("N"));time=monotonic??(()=>Environment.TickCount64);Reload();
    }
    static bool Failed(Exception e)=>e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException;
    internal void Reload(){
        Cancel();undo=null;
        try{snapshot=store.Read();NeedsReload=false;if(!Profiles.Any(p=>p.Id==SelectedId))SelectedId=Profiles.FirstOrDefault()?.Id;
            Notice=Profiles.IsEmpty?"Библиотека пуста. Обновите список окон и выберите нужные.":"Профили загружены. Никаких действий с окнами.";}
        catch(Exception e) when(Failed(e)){NeedsReload=true;snapshot=null;SelectedId=null;Notice="Локальные данные неизвестного формата или недоступны. Запись заблокирована.";}
    }
    internal void Select(string id){
        if(Edit!=null||!Profiles.Any(p=>p.Id==id))return;SelectedId=id;Notice="Выбрано сохранённое пространство.";
    }
    internal void RefreshWindows(){
        if(Edit!=null)return;
        selection.Clear();Fallback=false;
        try{Inventory=source.Refresh();Notice=Inventory.Notice;}
        catch(Exception e) when(Failed(e)){Inventory=null;Notice="Наблюдение окон не подтверждено; ничего не изменено.";}
    }
    internal void Toggle(string id){
        if(Edit!=null||Inventory?.Candidates.Any(c=>c.Id==id)!=true)return;
        if(!selection.Remove(id)&&selection.Count<WorkspaceProProfile.MaximumSlots)selection.Add(id);
    }
    internal void ToggleFallback(){Fallback=!Fallback;Notice="Изменён только геометрический предпросмотр, без перемещения.";}
    bool CanPrepare=>CanEdit&&Edit==null;
    void Prepare(Func<WorkspaceStoreEdit> plan){
        if(!CanPrepare)return;
        try{Edit=plan();undo=null;Notice="Проверьте точные изменения локальной библиотеки, затем подтвердите.";}
        catch(Exception e) when(Failed(e)){Notice="Черновик не удовлетворяет требованиям профиля. Ничего не записано.";}
    }
    internal void PrepareCapture(string name,bool replace,string? windowsStudio,string? macStudio){
        if(!CanPrepare||snapshot==null||Inventory==null||selection.Count==0||replace&&Selected==null)return;
        string id=replace?Selected!.Id:freshId();if(replace)name=Selected!.Name;
        // CaptureSource must verify this active offer and actual selected readback.
        try{
            var ordered=Inventory.Candidates.Where(c=>selection.Contains(c.Id)).Select(c=>c.Id).ToArray();
            var captured=source.Capture(Inventory,ordered,id,name,windowsStudio,macStudio);
            selection.Clear();
            if(captured.Profile is not {IsValid:true} p||p.Id!=id||p.Name!=name||p.Slots.Any(s=>s.Token!=null||s.LaunchProof!=null)){
                Notice=captured.Notice+" Обновите список; профиль не сохранён.";return;
            }
            Prepare(()=>replace?store.PreviewSave(snapshot,Selected!.Id,p):store.PreviewCreate(snapshot,p));
        }catch(Exception e) when(Failed(e)){selection.Clear();Notice="Не подтверждён повторный захват. Ничего не сохранено.";}
    }
    internal void Rename(string name){if(Selected is {} p&&snapshot!=null)Prepare(()=>store.PreviewRename(snapshot,p.Id,name));}
    internal void Duplicate(string name){if(Selected is {} p&&snapshot!=null)Prepare(()=>store.PreviewImport(snapshot,p with{Id=freshId(),Name=name}));}
    internal void Delete(){if(Selected is {} p&&snapshot!=null)Prepare(()=>store.PreviewDelete(snapshot,p.Id));}
    internal void ChangeRectangle(string slotId,WorkspaceRect rect){
        if(!rect.IsValid||Selected is not {} p||snapshot==null||!p.Slots.Any(s=>s.Id==slotId)){Notice="Неверная геометрия черновика.";return;}
        var replacement=p with{Slots=[..p.Slots.Select(s=>s.Id==slotId?s with{Saved=s.Saved with{Normal=rect}}:s)]};
        Prepare(()=>store.PreviewSave(snapshot,p.Id,replacement));
    }
    internal void Cancel(){if(Edit!=null){store.Dismiss(Edit);Edit=null;Notice="Предпросмотр отменён. Файл не изменён.";}}
    internal void Confirm(){
        if(Edit is not {} edit)return;Edit=null;
        var result=store.Confirm(edit,true);
        if((result.Status is WorkspaceStoreStatus.Committed or WorkspaceStoreStatus.Unchanged)&&result.Snapshot is {} current){
            snapshot=current;undo=result.Undo;SelectedId=Profiles.Any(p=>p.Id==edit.ProfileId)?edit.ProfileId:Profiles.FirstOrDefault()?.Id;
            Notice="Локальный профиль подтверждён. Ни одного окна не перемещено и не запущено.";
        }else{
            undo=null;NeedsReload=result.Status is WorkspaceStoreStatus.Conflict or WorkspaceStoreStatus.Unavailable;
            Notice=NeedsReload?"Запись конфликтует или не подтверждена. Загрузите файл заново; автоматического повтора нет.":"Подтверждение устарело или недоступно.";
        }
    }
    internal void Undo(){
        if(!CanUndo||undo is not {} receipt)return;undo=null;
        var result=store.Undo(receipt,true);
        if(result.Status==WorkspaceStoreStatus.Committed&&result.Snapshot is {} current){snapshot=current;
            if(!Profiles.Any(p=>p.Id==SelectedId))SelectedId=Profiles.FirstOrDefault()?.Id;Notice="Отмена записи подтверждена. Окна не изменены.";}
        else{NeedsReload=result.Status is WorkspaceStoreStatus.Conflict or WorkspaceStoreStatus.Unavailable;Notice="Отмена не подтверждена. Не повторяйте автоматически.";}
    }
}
