using GlassKit.Design;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace GlassKit.Workspace;
internal sealed class WorkspacePane : Border
{
    readonly Kit k;readonly Windows windows;readonly Store store;readonly Session session;
    readonly StackPanel cards=Kit.Stack(),saved=Kit.Stack();
    readonly TextBox name;readonly TextBlock status,summary;readonly Button undo,save;
    readonly Dictionary<nint,Live> selected=[];
    internal WorkspacePane(Kit k,Windows windows,Store store)
    {
        this.k=k;this.windows=windows;this.store=store;session=new(windows);
        Background=k.Raised;Padding=new(22,18,22,16);UseLayoutRounding=true;
        var root=new Grid();Child=root;
        foreach(var h in new[]{GridLength.Auto,new GridLength(1,GridUnitType.Star),GridLength.Auto})root.RowDefinitions.Add(new(){Height=h});
        var title=Kit.Stack(k.Label("Glass Workspace",12,k.Secondary,550),Kit.Gap(3),k.Label("Пространства",28,k.Text,600));
        var refresh=Button("Обновить окна",Refresh);var header=Kit.Row((0,title),(-1,refresh));
        header.Margin=new(0,0,0,16);root.Children.Add(header);
        var split=new Grid();split.ColumnDefinitions.Add(new(){Width=new(1.45,GridUnitType.Star)});split.ColumnDefinitions.Add(new(){Width=new(16)});split.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        Grid.SetRow(split,1);root.Children.Add(split);
        var opening=new DockPanel();split.Children.Add(new Border{Background=k.ContentPlate,CornerRadius=new(12),Padding=new(14),Child=opening});
        summary=k.Label("",12,k.Secondary);var leftHeader=Kit.Stack(k.Label("Открытые окна",17,k.Text,600),Kit.Gap(4),summary,Kit.Gap(10));
        DockPanel.SetDock(leftHeader,Dock.Top);opening.Children.Add(leftHeader);
        opening.Children.Add(Scroll(cards));
        var body=new DockPanel();var side=new Border{Child=body,CornerRadius=new(12),Padding=new(14),Background=k.ContentPlate};Grid.SetColumn(side,2);split.Children.Add(side);
        var newHeader=Kit.Stack(k.Label("Мои наборы",17,k.Text,600),Kit.Gap(9),k.Label("Название нового набора",12,k.Secondary),Kit.Gap(4));
        name=new TextBox{Height=32,MaxLength=48,Foreground=k.Text,CaretBrush=k.Text,Background=k.Inset,BorderBrush=k.Edge,
            BorderThickness=new(0,0,0,1),Padding=new(7,3,7,3),FontFamily=k.Font,FontSize=14};
        AutomationProperties.SetName(name,"Название нового набора");newHeader.Children.Add(name);newHeader.Children.Add(Kit.Gap(7));
        save=Button("Сохранить выбранные",Save,true);newHeader.Children.Add(save);newHeader.Children.Add(Kit.Gap(12));
        name.TextChanged+=(_,_)=>Enable();DockPanel.SetDock(newHeader,Dock.Top);body.Children.Add(newHeader);body.Children.Add(Scroll(saved));
        status=k.Label("Выберите окна. Отсутствующие приложения не запускаются.",12,k.Secondary);
        status.TextWrapping=TextWrapping.Wrap;status.TextTrimming=TextTrimming.None;
        undo=Button("Отменить размещение",Undo);undo.IsEnabled=false;
        var footer=Kit.Row((0,status),(10,Kit.Gap(1)),(-1,undo));footer.Margin=new(0,12,0,0);Grid.SetRow(footer,2);root.Children.Add(footer);
        Enable();
    }
    Button Button(string text,Action act,bool accent=false){
        var b=k.Button(text,act,accent?"Primary":"Secondary",32);b.Background=accent?k.Accent:k.Inset;
        if(!k.Contrast)b.BorderBrush=Brushes.Transparent;b.BorderThickness=new(0);b.Padding=new(10,0,10,0);return b;
    }
    static ScrollViewer Scroll(FrameworkElement child)=>new(){Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,CanContentScroll=false};
    void Enable(){save.IsEnabled=selected.Count is >0 and <=Store.Limit&&Store.LegalName(name.Text.Trim());
        if(!k.Contrast){save.Background=save.IsEnabled?k.Accent:k.Inset;save.Content=k.Label("Сохранить выбранные",13,save.IsEnabled?save.Foreground:k.Secondary,550);}
    }
    internal void Refresh(){
        var live=windows.List();foreach(var id in selected.Keys.ToArray()){
            var latest=live.FirstOrDefault(x=>x.H==id);if(latest==null||!Windows.Same(selected[id],latest))selected.Remove(id);else selected[id]=latest;
        }
        void Count(){summary.Text=$"Доступно: {live.Count}     Выбрано: {selected.Count}";Enable();}
        cards.Children.Clear();
        foreach(var app in live.GroupBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)){
            var stack=Kit.Stack();var name=app.First().App;
            var header=k.Label($"{Path.GetFileNameWithoutExtension(name)}   ·   {app.Count()}",14,k.Text,600);header.Margin=new(0,6,0,4);stack.Children.Add(header);
            foreach(var item in app){
                var caption=k.Label(item.Caption,13,k.Text,470);caption.ToolTip=k.Tip(item.Caption);
                var state=k.Label(item.Layout.State==2?"Свёрнуто":item.Layout.State==3?"Развёрнуто":"Обычное окно",11,k.Muted);
                var check=new CheckBox{IsChecked=selected.ContainsKey(item.H),Content=Kit.Stack(caption,state),VerticalContentAlignment=VerticalAlignment.Center,Foreground=k.Text,Padding=new(5,2,0,2)};
                AutomationProperties.SetName(check,item.Caption);
                check.Checked+=(_,_)=>{selected[item.H]=item;Count();};check.Unchecked+=(_,_)=>{selected.Remove(item.H);Count();};
                var focus=Button("Перейти",()=>{status.Text=windows.Focus(item)?"Фокус передан выбранному окну.":"Windows не передала фокус или окно уже недоступно.";});
                var row=Kit.Row((0,check),(6,Kit.Gap(1)),(-1,focus));row.Margin=new(0,2,0,2);stack.Children.Add(row);
            }
            cards.Children.Add(new Border{BorderBrush=k.Edge,BorderThickness=new(0,0,0,1),Padding=new(0,2,0,9),Margin=new(0,0,4,4),Child=stack});
        }
        if(live.Count==0)cards.Children.Add(Hint("Нет подходящих окон на этом рабочем столе. Полноэкранные и служебные окна не включаются."));
        Count();RefreshSaved();
    }
    TextBlock Hint(string s){var t=k.Label(s,12,k.Secondary);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;return t;}
    void RefreshSaved(){
        saved.Children.Clear();
        try{
            var profiles=store.Read();
            if(profiles.Count==0)saved.Children.Add(Hint("Сохранённый набор вернёт расположение тех же окон, пока они открыты."));
            foreach(var prof in profiles){
                var text=k.Label(prof.Name,15,k.Text,600);text.ToolTip=k.Tip(prof.Name);
                var stack=Kit.Stack(text,k.Label($"Окон: {prof.Windows.Length}",11,k.Muted),Kit.Gap(6));
                var apply=Button("Разместить",()=>{var c=session.Restore(prof);Results(c);undo.IsEnabled=session.CanUndo;});
                var del=Button("Удалить",()=>Delete(prof));stack.Children.Add(Kit.Row((-1,apply),(6,Kit.Gap(1)),(-1,del)));
                saved.Children.Add(new Border{Child=stack,BorderBrush=k.Edge,BorderThickness=new(0,0,0,1),Padding=new(0,5,0,10),Margin=new(0,0,4,4)});
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){saved.Children.Add(Hint("Не удалось прочитать наборы. Файл настроек не перезаписан."));}
    }
    void Results(MoveStats c){status.Text=$"Запрошено размещений: {c.Requested}. Уже на месте: {c.Same}. Пропущено: {c.Skipped}.";if(c.Skipped>0)status.Text+=" Закрытые и изменившиеся окна не заменяются другими.";}
    void Undo(){Results(session.Undo());undo.IsEnabled=session.CanUndo;}
    void Save(){
        string n=name.Text.Trim();if(!Store.LegalName(n))return;
        try{
            int skipped=0;store.Update(all=>{
                if(all.Count>=32)throw new InvalidOperationException("Сначала удалите один из 32 наборов.");
                if(all.Any(x=>x.Name.Equals(n,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("Набор с таким названием уже есть.");
                if(selected.Count is <1 or >Store.Limit)throw new InvalidOperationException("Выберите от 1 до 24 окон.");
                var result=session.Capture(n,selected.Values.ToArray());skipped=result.Skipped;all.Add(result.Save);
            });
            name.Clear();selected.Clear();Refresh();status.Text=$"Набор «{n}» сохранён. Пропущено окон: {skipped}.";
        }catch(InvalidOperationException e){status.Text=e.Message.Length<100&&e.Message.StartsWith("Набор")?e.Message:"Не удалось сохранить выбор. Измените название, проверьте доступность и число окон.";}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){status.Text="Не удалось записать набор. Старые настройки сохранены.";}
    }
    void Delete(Profile p){
        if(MessageBox.Show(Window.GetWindow(this),$"Удалить набор «{p.Name}»? Окна останутся на месте.","Glass Workspace",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{store.Update(all=>all.RemoveAll(q=>q.Name.Equals(p.Name,StringComparison.OrdinalIgnoreCase)));RefreshSaved();status.Text="Набор удалён. Окна не изменены.";}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException){status.Text="Не удалось удалить набор.";}
    }
}
