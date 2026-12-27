using System.Collections.Immutable;
using System.IO;
using GlassKit.Core.Studio;

namespace GlassKit.Studio;

// A single view owns this session. Profile edits are immutable drafts until a
// reviewed plan is explicitly saved. No route changes active Windows/macOS mode.
internal sealed class StudioEditorSession
{
    readonly StudioProfileStore store;
    StudioStoredSnapshot? baseline;
    StudioPlan? reviewed;
    StudioStoreUndo? undo;
    internal StudioState Draft{get;private set;}=StudioState.Default;
    internal string SelectedProfile{get;private set;}=StudioState.DefaultId;
    internal StudioMode Mode{get;private set;}=StudioMode.MacOS;
    internal string Status{get;private set;}="";
    internal bool Blocked{get;private set;}
    internal bool Conflict{get;private set;}
    internal bool CanEdit=>!Blocked&&!Conflict&&baseline!=null;
    internal StudioPlan Changes=>StudioPlanner.Diff(new(baseline?.State??StudioState.Default,Draft));
    internal bool Dirty=>!Changes.Changes.IsEmpty;
    internal bool ReviewReady=>CanEdit&&reviewed!=null&&Dirty;
    internal bool CanUndo=>CanEdit&&!Dirty&&undo is {} receipt&&DateTimeOffset.UtcNow>=receipt.IssuedAt&&DateTimeOffset.UtcNow<=receipt.ExpiresAt;
    internal StudioLayout Layout=>Draft.Profiles[SelectedProfile].For(Mode);
    internal StudioEditorSession(StudioProfileStore store){this.store=store;Reload();}
    internal StudioResolution MonitorResolution(string id)=>Draft.Preview([],id,Mode).Resolution;
    // Manual IDs are only preference keys, never assigned to actual GDI labels
    // or passed as OS monitor identifiers. Unknown hardware always falls back.
    internal void Reload(){
        reviewed=null;undo=null;
        try{
            baseline=store.Read();Draft=baseline.State;
            if(!Draft.Profiles.ContainsKey(SelectedProfile))SelectedProfile=StudioState.DefaultId;
            Blocked=false;Conflict=false;
            Status=baseline.IsMissing?"Локальный профиль ещё не сохранён.":"Профили загружены. Оболочка не изменена.";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        {Blocked=true;Conflict=false;Status="Хранилище недоступно или повреждено. Запись заблокирована; проверьте резервную копию и обновите.";}
    }
    void RequireEdit(){if(!CanEdit)throw new InvalidOperationException("Reload Studio before editing.");}
    void SetDraft(StudioState value){
        RequireEdit();
        if(!value.IsValid)throw new ArgumentException("Неверные данные профиля.");
        if(StudioPlanner.Diff(new(Draft,value)).Changes.IsEmpty)return;
        Draft=value;reviewed=null;undo=null;Status="Черновик не сохранён.";
    }
    internal void Discard(){
        RequireEdit();
        Draft=baseline!.State;reviewed=null;
        if(!Draft.Profiles.ContainsKey(SelectedProfile))SelectedProfile=StudioState.DefaultId;
        Status="Черновик сброшен. Файл не изменён.";
    }
    internal void Select(string id){
        if(!Draft.Profiles.ContainsKey(id))throw new ArgumentException("Профиль не найден.");
        SelectedProfile=id;
    }
    internal void SetMode(StudioMode mode){
        if(!Enum.IsDefined(mode))throw new ArgumentException("Invalid preview mode.");
        Mode=mode;
    }
    internal void Create(string id,string name){
        RequireEdit();
        if(!StudioState.ValidId(id)||Draft.Profiles.ContainsKey(id))throw new ArgumentException("Нужен уникальный ID: a–z, 0–9, -, _, .");
        var profile=new StudioProfile(id,name,StudioLayout.Default(StudioMode.Windows),StudioLayout.Default(StudioMode.MacOS));
        SetDraft(Draft with{Profiles=Draft.Profiles.Add(id,profile)});SelectedProfile=id;
    }
    internal void Rename(string name){
        RequireEdit();
        var profile=Draft.Profiles[SelectedProfile] with{Name=name};
        SetDraft(Draft with{Profiles=Draft.Profiles.SetItem(SelectedProfile,profile)});
    }
    internal void Delete(){
        RequireEdit();
        if(SelectedProfile==StudioState.DefaultId)throw new ArgumentException("Профиль по умолчанию нельзя удалить.");
        var id=SelectedProfile;
        var assignments=Draft.Assignments.RemoveRange(Draft.Assignments.Where(a=>a.Value==id).Select(a=>a.Key));
        SetDraft(Draft with{Profiles=Draft.Profiles.Remove(id),Assignments=assignments});
        SelectedProfile=StudioState.DefaultId;
    }
    internal void Assign(string manualId){
        RequireEdit();
        if(!StudioState.ValidId(manualId))throw new ArgumentException("Нужен ручной ID: a–z, 0–9, -, _, .");
        SetDraft(Draft with{Assignments=Draft.Assignments.SetItem(manualId,SelectedProfile)});
    }
    internal void Unassign(string manualId){
        RequireEdit();
        if(!StudioState.ValidId(manualId))throw new ArgumentException("Неверный ручной ID.");
        SetDraft(Draft with{Assignments=Draft.Assignments.Remove(manualId)});
    }
    void Edit(Func<StudioLayout,StudioLayout> edit){
        RequireEdit();var p=Draft.Profiles[SelectedProfile];var layout=edit(p.For(Mode));
        if(!layout.IsValid)throw new ArgumentException("Неверная раскладка.");
        p=Mode==StudioMode.Windows?p with{Windows=layout}:p with{MacOS=layout};
        SetDraft(Draft with{Profiles=Draft.Profiles.SetItem(p.Id,p)});
    }
    static ImmutableArray<string> Toggle(ImmutableArray<string> values,string key)=>values.Contains(key)?values.Remove(key):values.Add(key);
    static ImmutableArray<string> Move(ImmutableArray<string> array,string key,int delta){
        if(delta is not (-1 or 1))throw new ArgumentException("Invalid move.");
        int from=array.IndexOf(key),to=from+delta;
        if(from<0)throw new ArgumentException("Unknown layout key.");
        if(to<0||to>=array.Length)return array;
        var list=array.ToBuilder();(list[from],list[to])=(list[to],list[from]);return list.ToImmutable();
    }
    internal void ToggleCenter(string key)=>Edit(l=>l with{CenterHidden=Toggle(l.CenterHidden,key)});
    internal void MoveCenter(string key,int delta)=>Edit(l=>l with{CenterOrder=Move(l.CenterOrder,key,delta)});
    internal void ToggleWidget(string key)=>Edit(l=>l with{WidgetHidden=Toggle(l.WidgetHidden,key)});
    internal void ToggleWide(string key)=>Edit(l=>l with{WidgetWide=Toggle(l.WidgetWide,key)});
    internal void MoveWidget(string key,int delta)=>Edit(l=>l with{WidgetOrder=Move(l.WidgetOrder,key,delta)});
    internal void Review(){
        RequireEdit();var plan=Changes;
        if(plan.Changes.IsEmpty)throw new ArgumentException("Нет изменений для сохранения.");
        var outcome=StudioPlanner.PreviewApply(baseline!.State,plan);
        if(!outcome.Accepted||!StudioPlanner.Diff(new(outcome.Preview,Draft)).Changes.IsEmpty)
            throw new InvalidOperationException("Draft review failed.");
        reviewed=plan;Status="Проверьте изменения. Только следующая команда запишет локальный профиль.";
    }
    internal void Save(DateTimeOffset now){
        RequireEdit();
        if(!ReviewReady)throw new InvalidOperationException("Review draft before save.");
        var approved=reviewed!;
        reviewed=null;undo=null; // no retry until review/reload
        try{
            var result=store.Commit(baseline!,approved,now);
            if(!result.Accepted){Conflict=true;Status="Конфликт сохранения. Черновик виден, но запись заблокирована; загрузите актуальный файл.";return;}
            baseline=result.Snapshot;Draft=result.Snapshot.State;undo=result.Undo;
            Status="Профиль сохранён. Оболочка не изменена.";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        {Blocked=true;Status="Запись не подтверждена. Проверьте файл через «Загрузить заново»; автоматического повтора нет.";}
    }
    internal void Undo(DateTimeOffset now){
        RequireEdit();
        if(undo is not {} receipt||Dirty||now<receipt.IssuedAt||now>receipt.ExpiresAt){
            undo=null;Status="Срок отмены истёк или черновик изменён; файл не изменён.";return;
        }
        undo=null;reviewed=null;
        try{
            var result=store.Undo(receipt,now);
            if(!result.Accepted){Conflict=true;Status="Отмена отклонена: версия профиля изменилась. Загрузите актуальный файл.";return;}
            baseline=result.Snapshot;Draft=result.Snapshot.State;
            if(!Draft.Profiles.ContainsKey(SelectedProfile))SelectedProfile=StudioState.DefaultId;
            Status="Сохранение отменено. Оболочка не изменена.";
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        {Blocked=true;Status="Отмена не подтверждена. Загрузите файл заново; автоматического повтора нет.";}
    }
}
