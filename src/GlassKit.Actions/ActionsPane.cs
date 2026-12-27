using GlassKit.Core;
using GlassKit.Design;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassKit.Actions;

internal sealed class ActionsPane:Border,IDisposable{
    sealed record Choice(RecipeKind Kind,string Title);
    static readonly Choice[] Kinds=[new(RecipeKind.OpenDrop,"Файловая полка"),new(RecipeKind.OpenWorkspace,"Раскладки окон"),
        new(RecipeKind.SelectWorkspace,"Выбор набора"),new(RecipeKind.OpenMixer,"Микшер"),new(RecipeKind.OpenHub,"GlassKit Hub")];
    readonly Kit k;readonly ActionsSession session;readonly bool review;
    readonly DispatcherTimer countdown=new(){Interval=TimeSpan.FromMilliseconds(250)};
    readonly List<RecipeStep> steps=[];
    string? selected;string draftName="",addLayout="",draftNotice="";
    RecipeKind addKind=RecipeKind.OpenDrop;
    bool initialized,disposed,offering,dismissAfterOffer;
    CancellationTokenSource? runCancel;Action? closeWhenReady;
    Button? save,rename,delete,run,add,confirm;TextBlock? clock,dirtyText;
    public bool Busy{get;private set;}
    internal string? SelectedName=>selected;
    internal IReadOnlyList<RecipeStep> Draft=>steps.ToArray();
    internal bool Dirty=>selected is {} name?Existing(name) is not {} saved||draftName!=saved.Name||!steps.SequenceEqual(saved.Steps):
        draftName.Length>0||steps.Count>0;
    internal ActionsPane(Kit kit,ActionsSession session,bool privateReview){
        k=kit;this.session=session;review=privateReview;
        CornerRadius=new(22);Background=k.Raised;BorderBrush=k.Rim;BorderThickness=new(1);Padding=new(20);UseLayoutRounding=true;
        countdown.Tick+=(_,_)=>RefreshCountdown();Unloaded+=(_,_)=>countdown.Stop();
        Render();
    }
    internal void Initialize(){if(!initialized){initialized=true;Reload();}}
    ActionRecipe? Existing(string name)=>session.Recipes.SingleOrDefault(x=>string.Equals(x.Name,name,StringComparison.Ordinal));
    void LoadDraft(string? name){
        selected=name;steps.Clear();draftName="";addKind=RecipeKind.OpenDrop;addLayout="";draftNotice="";
        if(name!=null&&Existing(name) is {} saved){draftName=saved.Name;steps.AddRange(saved.Steps);}
        else selected=null;
    }
    // Real UI uses a single bounded background operation; fixture runs the
    // identical handler synchronously against its private store and fake routes.
    async void Work(Action operation,Action? finished=null,bool preview=false){
        if(Busy||disposed)return;
        Busy=true;offering=preview;dismissAfterOffer=false;draftNotice="";countdown.Stop();Render();
        try{
            if(review)operation();else await Task.Run(operation);
        }catch(Exception e) when(e is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException){
            draftNotice="Не удалось подтвердить действие. Обновите список.";
        }finally{
            Busy=false;offering=false;
            if(dismissAfterOffer){session.Cancel();dismissAfterOffer=false;}
            finished?.Invoke();
            if(closeWhenReady is {} close){closeWhenReady=null;session.Dismiss();close();}
            else if(!disposed){Render();if(session.HasOffer){countdown.Start();RefreshCountdown();}}
        }
    }
    internal void RequestClose(Action close){
        if(!Busy){session.Dismiss();close();return;}
        closeWhenReady=close;dismissAfterOffer=true;runCancel?.Cancel();
    }
    internal void CancelPending(){
        if(Busy){if(offering)dismissAfterOffer=true;return;}
        if(!session.HasOffer)return;
        countdown.Stop();session.Cancel();draftNotice="";Render();
    }
    void Reload(){
        string? old=selected;
        Work(()=>session.Refresh(),()=>LoadDraft(old!=null&&Existing(old)!=null?old:session.Recipes.FirstOrDefault()?.Name));
    }
    void Choose(string? name){
        if(Busy||session.HasOffer||!session.Available)return;
        if(Dirty&&name!=selected){draftNotice="Сохраните изменения или нажмите «Сбросить черновик».";Render();return;}
        if(name==selected)return;
        session.Back();LoadDraft(name);Render();
    }
    void ResetDraft(){if(!Busy){session.Dismiss();session.Back();LoadDraft(selected);Render();}}
    ActionRecipe? DraftRecipe(){
        try{
            if(session.Recipes.Any(x=>x.Name!=selected&&string.Equals(x.Name,draftName,StringComparison.OrdinalIgnoreCase)))return null;
            return new ActionRecipe(draftName,steps);
        }catch(InvalidDataException){return null;}
    }
    bool SameSteps=>selected is {} name&&Existing(name) is {} saved&&steps.SequenceEqual(saved.Steps);
    bool ValidLayout=>addKind!=RecipeKind.SelectWorkspace||(addLayout.Length is >0 and <=48&&
        addLayout.Trim()==addLayout&&!addLayout.Any(char.IsControl)&&!steps.Any(x=>x.Kind==RecipeKind.SelectWorkspace));
    void Buttons(){
        if(disposed||Busy)return;
        bool available=session.Available,valid=available&&DraftRecipe()!=null;
        if(save!=null)save.IsEnabled=valid&&Dirty&&(selected==null||draftName==selected);
        if(rename!=null)rename.IsEnabled=valid&&selected!=null&&draftName!=selected&&SameSteps;
        if(delete!=null)delete.IsEnabled=available&&selected!=null&&!Dirty;
        if(run!=null)run.IsEnabled=available&&selected!=null&&!Dirty;
        if(add!=null)add.IsEnabled=available&&steps.Count<RecipeJson.MaximumSteps&&ValidLayout;
        if(dirtyText!=null){
            dirtyText.Text=!available?"Библиотека недоступна · обновите список":Dirty?
                (selected!=null&&draftName!=selected&&!SameSteps?"Верните прежнее имя, сохраните шаги, затем переименуйте.":"Черновик · не сохранён"):
                selected==null?"Новый сценарий":"Сохранённый сценарий";
            dirtyText.Foreground=Dirty?k.Warning:k.Secondary;
        }
    }
    void Revise(Action change){
        if(Busy||!session.Available)return;
        session.Dismiss();session.Back();change();draftNotice="";Render();
    }
    void Add(){
        if(steps.Count>=RecipeJson.MaximumSteps||!ValidLayout)return;
        var step=new RecipeStep(addKind,RecipeFailure.Abort,addKind==RecipeKind.SelectWorkspace?addLayout:null);
        try{_ = new ActionRecipe("Проверка",[step]);}catch(InvalidDataException){draftNotice="Проверьте название набора.";Render();return;}
        Revise(()=>steps.Add(step));
    }
    void Move(int i,int delta){if(i+delta>=0&&i+delta<steps.Count)Revise(()=>(steps[i],steps[i+delta])=(steps[i+delta],steps[i]));}
    void BeginEdit(RecipeEditOperation op){
        if(!session.Available||Busy)return;
        var payload=op is RecipeEditOperation.Create or RecipeEditOperation.Save?DraftRecipe():null;
        if((op is RecipeEditOperation.Create or RecipeEditOperation.Save)&&payload==null)return;
        if(op==RecipeEditOperation.Save&&draftName!=selected||op==RecipeEditOperation.Rename&&(selected==null||!SameSteps||draftName==selected)||
           op==RecipeEditOperation.Delete&&(selected==null||Dirty))return;
        var old=selected;var name=draftName;
        Work(()=>session.BeginEdit(op,old,payload,name),preview:true);
    }
    void ConfirmEdit(){
        if(session.Edit is not {} offered||Busy)return;
        RecipeEditResult? saved=null;
        Work(()=>saved=session.ConfirmEdit(),()=>{
            if(saved?.Status is RecipeEditStatus.Committed or RecipeEditStatus.Unchanged){
                LoadDraft(offered.Operation==RecipeEditOperation.Delete?session.Recipes.FirstOrDefault()?.Name:offered.NewName);
            }
        });
    }
    void BeginRun(){
        if(Busy||Dirty||selected==null||session.Selected(selected) is not {} offered)return;
        Work(()=>session.BeginRun(offered),preview:true);
    }
    void ConfirmRun(){
        if(Busy||session.Run==null)return;
        runCancel=new();
        CancellationToken token=runCancel.Token;
        Work(()=>session.ConfirmRun(token),()=>{runCancel?.Dispose();runCancel=null;});
    }
    internal void RefreshCountdown(){
        if(Busy||!session.HasOffer||clock==null)return;
        long remaining=session.Remaining;clock.Text=remaining<0?"Предпросмотр истёк":$"00:{(int)Math.Ceiling(remaining/1000d):00} · действителен";
        clock.Foreground=remaining<0?k.Warning:k.Accent;
        if(confirm!=null)confirm.IsEnabled=remaining>=0&&(session.Edit!=null||session.Run?.CanExecute==true);
        if(remaining<0)countdown.Stop();
    }
    static string Title(RecipeStep step)=>step.Kind switch{
        RecipeKind.OpenDrop=>"Файловая полка",RecipeKind.OpenWorkspace=>"Раскладки окон",
        RecipeKind.SelectWorkspace=>"Набор «"+step.Layout+"»",RecipeKind.OpenMixer=>"Микшер звука",_=>"GlassKit Hub"};
    static string Icon(RecipeKind kind)=>kind switch{
        RecipeKind.OpenDrop=>"folder",RecipeKind.OpenWorkspace or RecipeKind.SelectWorkspace=>"layers",RecipeKind.OpenMixer=>"music",_=>"logo"};
    static string Policy(RecipeStep step)=>step.Failure==RecipeFailure.Abort?"Обязателен":"Если недоступен — пропустить";
    static T Id<T>(T c,string id) where T:DependencyObject{AutomationProperties.SetAutomationId(c,id);return c;}
    Button Button(string title,string id,Action action,string kind="Secondary",int height=35,UIElement? content=null)=>Id(k.Button(title,action,kind,height,content),id);
    TextBlock Wrap(string value,double size=13,Brush? color=null,int weight=400){
        var t=k.Label(value,size,color,weight);t.TextWrapping=TextWrapping.Wrap;t.TextTrimming=TextTrimming.None;return t;
    }
    Border Pill(string value,Brush ink)=>new(){CornerRadius=new(9),Padding=new(9,4,9,4),Background=k.Inset,Child=k.Label(value,12,ink,550),
        HorizontalAlignment=HorizontalAlignment.Right};
    Border Card(UIElement content,Thickness? margin=null)=>new(){Child=content,Background=k.CardFill,CornerRadius=new(13),Padding=new(12),
        Margin=margin??new Thickness(0,0,0,7)};
    FrameworkElement Stage(UIElement header,UIElement content,UIElement footer){
        var panel=new DockPanel();DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
        panel.Children.Add(k.ScrollChrome(new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=content}));
        return new Border{Background=k.ContentPlate,Padding=new(16),CornerRadius=new(15),Child=panel};
    }
    Border Field(string value,string label,string id,Action<string> changed,int size=16){
        var field=Id(new TextBox{Text=value,MaxLength=48,Height=27,FontSize=size,FontFamily=k.Font,Foreground=k.Text,CaretBrush=k.Text,
            Background=Brushes.Transparent,BorderThickness=new(0),FocusVisualStyle=null,IsEnabled=session.Available,VerticalContentAlignment=VerticalAlignment.Center},id);
        var content=new FrameworkElementFactory(typeof(ScrollViewer),"PART_ContentHost");
        content.SetValue(ScrollViewer.FocusableProperty,false);
        content.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,ScrollBarVisibility.Hidden);
        content.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Disabled);
        field.Template=new ControlTemplate(typeof(TextBox)){VisualTree=content};AutomationProperties.SetName(field,label);
        field.TextChanged+=(_,_)=>{changed(field.Text);Buttons();};
        var shell=new Border{Child=field,Height=40,Padding=new(10,4,10,4),CornerRadius=new(11),Background=k.Inset,BorderBrush=k.Edge,BorderThickness=new(1)};
        field.GotKeyboardFocus+=(_,_)=>{shell.BorderBrush=k.Accent;shell.BorderThickness=new(2);};
        field.LostKeyboardFocus+=(_,_)=>{shell.BorderBrush=k.Edge;shell.BorderThickness=new(1);};
        return shell;
    }
    void Render(){
        if(disposed)return;
        save=rename=delete=run=add=confirm=null;clock=dirtyText=null;
        var root=new Grid();root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new(){Height=GridLength.Auto});Child=root;
        var heading=Kit.Row((44,new Border{CornerRadius=new(12),Background=k.Selection,Padding=new(8),Width=37,Height=37,Child=k.Icon("layers",23,k.Accent),HorizontalAlignment=HorizontalAlignment.Left}),
            (0,Kit.Stack(k.Label("Glass Actions",26,k.Text,650),Wrap("Сценарии из нескольких осмысленных действий",13,k.Secondary))),
            (-1,Pill(review?"ИЗОЛИРОВАННАЯ ПРОВЕРКА":"ЛОКАЛЬНЫЕ СЦЕНАРИИ",k.Accent)));
        heading.Margin=new(0,0,0,18);root.Children.Add(heading);
        var body=new Grid();body.ColumnDefinitions.Add(new(){Width=new GridLength(222)});body.ColumnDefinitions.Add(new(){Width=new GridLength(16)});body.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});Grid.SetRow(body,1);root.Children.Add(body);
        var library=new DockPanel();
        var libHeader=Kit.Stack(k.Label("МОИ СЦЕНАРИИ",12,k.Secondary,650),Kit.Gap(10));
        DockPanel.SetDock(libHeader,Dock.Top);library.Children.Add(libHeader);
        var newButton=Button("+ Новый сценарий","actions:new",()=>Choose(null),"Secondary",37);
        newButton.IsEnabled=session.Available&&!session.HasOffer&&!Busy&&session.Recipes.Count<RecipeJson.MaximumRecipes;
        var reload=Button("Обновить / сбросить","actions:reload",Reload,"Ghost",36);
        reload.IsEnabled=!Busy&&!session.HasOffer;
        var libBottom=Kit.Stack(Kit.Gap(12),newButton,Kit.Gap(6),reload,Kit.Gap(9),Wrap("Сценарии не запускаются автоматически.",12,k.Muted));
        DockPanel.SetDock(libBottom,Dock.Bottom);library.Children.Add(libBottom);
        var list=new StackPanel();
        foreach(var item in session.Recipes){
            string name=item.Name;bool active=name==selected;
            var row=Kit.Row((28,k.Icon("layers",16,active?k.Accent:k.Secondary)),(0,Kit.Stack(k.Label(name,14,k.Text,active?620:450),k.Label($"{item.Steps.Count} шаг.",12,k.Secondary))));
            var button=Button(name,$"actions:recipe:{session.Recipes.ToList().IndexOf(item)}",()=>Choose(name),"Ghost",53,row);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Margin=new(0,0,0,5);
            button.IsEnabled=session.Available&&!session.HasOffer&&!Busy;
            if(active)button.Background=k.Selection;list.Children.Add(button);
        }
        if(session.Recipes.Count==0)list.Children.Add(Wrap(session.Available?"Добавьте первый сценарий.":"Библиотека недоступна.",13,k.Secondary));
        library.Children.Add(k.ScrollChrome(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=list}));
        body.Children.Add(new Border{Background=k.ContentPlate,CornerRadius=new(15),Padding=new(13),Child=library});
        FrameworkElement stage=Busy?Stage(k.Label("Подождите…",22,k.Text,620),Wrap("Проверяем локальные данные. Запрос не повторяется автоматически.",14,k.Secondary),Kit.Gap(10)):
            session.Edit!=null?DrawEditPreview():session.Run!=null?DrawRunPreview():session.Result!=null?DrawResult():DrawEditor();
        Grid.SetColumn(stage,2);body.Children.Add(stage);
        var bottom=Kit.Row((0,Wrap(review?"Реальные локальные тестовые файлы · исполнитель имитирован":"Выполняются только явно подтверждённые действия GlassKit",11,k.Secondary)),(-1,k.Label("GlassKit  /  Actions",12,k.Muted,550)));
        bottom.Margin=new(0,14,0,0);Grid.SetRow(bottom,2);root.Children.Add(bottom);
        Buttons();RefreshCountdown();
    }
    FrameworkElement DrawEditor(){
        dirtyText=Wrap("",12,k.Secondary,550);
        var header=Kit.Stack(k.Label("Редактор сценария",22,k.Text,620),Kit.Gap(5),Wrap("Сохраните последовательность, затем проверьте её перед выполнением.",13,k.Secondary),
            Kit.Gap(12),k.Label("НАЗВАНИЕ",11,k.Secondary,650),Kit.Gap(4),Field(draftName,"Название сценария","actions:name",v=>draftName=v),Kit.Gap(6),dirtyText,Kit.Gap(12));
        var list=Kit.Stack();
        list.Children.Add(Kit.Row((0,k.Label("ПОРЯДОК ДЕЙСТВИЙ",11,k.Secondary,650)),(-1,k.Label($"{steps.Count} из 6",12,k.Muted))));list.Children.Add(Kit.Gap(7));
        for(int i=0;i<steps.Count;i++){
            int at=i;var step=steps[i];
            var digit=k.Label((i+1).ToString("00"),12,k.Accent,650);digit.HorizontalAlignment=HorizontalAlignment.Center;
            var number=new Border{Width=28,Height=28,CornerRadius=new(9),Background=k.Selection,Child=digit,HorizontalAlignment=HorizontalAlignment.Left};
            var up=Button("↑",$"actions:up:{i}",()=>Move(at,-1),"Ghost",31);up.Width=30;up.IsEnabled=session.Available&&i>0;AutomationProperties.SetName(up,"Выше");
            var down=Button("↓",$"actions:down:{i}",()=>Move(at,1),"Ghost",31);down.Width=30;down.IsEnabled=session.Available&&i<steps.Count-1;AutomationProperties.SetName(down,"Ниже");
            var remove=Button("×",$"actions:remove:{i}",()=>Revise(()=>steps.RemoveAt(at)),"Ghost",31);remove.Width=30;remove.IsEnabled=session.Available;AutomationProperties.SetName(remove,"Удалить шаг");
            var policy=Button(step.Failure==RecipeFailure.Abort?"Обязат.":"Пропуск",$"actions:policy:{i}",()=>Revise(()=>steps[at]=step with{Failure=step.Failure==RecipeFailure.Abort?RecipeFailure.Skip:RecipeFailure.Abort}),"Secondary",31);
            policy.Width=84;policy.IsEnabled=session.Available;policy.ToolTip=k.Tip(Policy(step));
            list.Children.Add(Card(Kit.Row((37,number),(25,k.Icon(Icon(step.Kind),19,k.Secondary)),(0,Kit.Stack(Wrap(Title(step),15,k.Text,600),Wrap(Policy(step),12,k.Secondary))),
                (-1,policy),(4,Kit.Gap(1)),(-1,up),(-1,down),(-1,remove))));
        }
        if(steps.Count==0)list.Children.Add(Card(Wrap("Добавьте первый шаг из доступных типов.",14,k.Secondary)));
        var choices=new WrapPanel();
        foreach(var choice in Kinds){
            var kind=choice.Kind;bool active=kind==addKind;
            string tooltip=kind is RecipeKind.OpenDrop or RecipeKind.OpenWorkspace?"Доступность будет проверена перед выполнением.":"Реальный маршрут пока не подключён: обязательный блокирует, необязательный пропускается.";
            var chip=Button(choice.Title,$"actions:add-kind:{kind}",()=>{addKind=kind;Render();},"Ghost",34);
            chip.IsEnabled=session.Available;chip.Background=active?k.Selection:k.CardFill;chip.Margin=new(0,0,6,6);chip.ToolTip=k.Tip(tooltip);
            AutomationProperties.SetHelpText(chip,(active?"Выбран. ":"")+tooltip);choices.Children.Add(chip);
        }
        var addRow=Kit.Stack(k.Label("ДОБАВИТЬ ШАГ",11,k.Secondary,650),Kit.Gap(6),choices);
        if(addKind==RecipeKind.SelectWorkspace){
            addRow.Children.Add(Wrap("Название существующего набора. Связь с Workspace пока недоступна.",12,k.Warning));
            addRow.Children.Add(Kit.Gap(5));addRow.Children.Add(Field(addLayout,"Название набора","actions:layout",v=>addLayout=v,14));
        }
        if(addKind is RecipeKind.OpenMixer or RecipeKind.OpenHub)addRow.Children.Add(Wrap("Реальный маршрут пока не подключён.",12,k.Warning));
        add=Button("+ Добавить шаг","actions:add",Add,"Secondary",34);
        addRow.Children.Add(Kit.Gap(5));addRow.Children.Add(add!);list.Children.Add(Card(addRow));
        save=Button(selected==null?"Создать…":"Сохранить…","actions:preview-edit",()=>BeginEdit(selected==null?RecipeEditOperation.Create:RecipeEditOperation.Save),"Secondary",37);
        rename=Button("Переименовать…","actions:rename",()=>BeginEdit(RecipeEditOperation.Rename),"Ghost",37);
        delete=Button("Удалить…","actions:delete",()=>BeginEdit(RecipeEditOperation.Delete),"Ghost",37);
        run=Button("Предпросмотр выполнения","actions:preview-run",BeginRun,"Primary",40);
        var reset=Button("Сбросить черновик","actions:reset",ResetDraft,"Ghost",35);
        var edits=new WrapPanel();
        foreach(var b in new[]{save!,rename!,delete!,reset}){b.Margin=new(0,0,7,5);edits.Children.Add(b);}
        var info=Wrap(draftNotice.Length>0?draftNotice:session.Notice,12,k.Secondary,550);
        var footer=Kit.Stack(Kit.Gap(10),new Border{Height=1,Background=k.Edge},Kit.Gap(7),info,Kit.Gap(5),edits,Kit.Row((0,Wrap("Только сохранённый сценарий можно выполнить.",12,k.Muted)),(-1,run!)));
        return Stage(header,list,footer);
    }
    FrameworkElement OfferHeading(string title,string description){
        clock=Wrap("",12,k.Accent,600);
        return Kit.Stack(Kit.Row((0,k.Label(title,22,k.Text,650)),(-1,clock)),Kit.Gap(7),Wrap(description,13,k.Secondary),Kit.Gap(12));
    }
    FrameworkElement OfferFooter(string title,string id,Action action){
        confirm=Button(title,id,action,"Primary",40);confirm.Width=174;
        var cancel=Button("Отмена","actions:cancel",CancelPending,"Ghost",40);cancel.Width=105;
        return Kit.Stack(Kit.Gap(12),new Border{Height=1,Background=k.Edge},Kit.Gap(10),
            Kit.Row((0,Wrap("Отдельное одноразовое подтверждение · 30 секунд",12,k.Secondary)),(-1,cancel),(8,Kit.Gap(1)),(-1,confirm!)));
    }
    FrameworkElement DrawEditPreview(){
        var e=session.Edit!;string label=e.Operation switch{RecipeEditOperation.Create=>"Создать сценарий",RecipeEditOperation.Save=>"Сохранить изменения",RecipeEditOperation.Rename=>"Переименовать сценарий",_=>"Удалить сценарий"};
        var header=OfferHeading(label,"Это изменение библиотеки, а не запуск приложений. Проверьте старое и новое состояние.");
        var list=Kit.Stack(Wrap($"Сценариев в библиотеке: {e.Before.Recipes.Count} → {e.After.Count}",14,k.Text,550),Kit.Gap(10));
        void Summary(string caption,IReadOnlyList<ActionRecipe> source,string? name){
            var item=source.SingleOrDefault(x=>x.Name==name);
            var section=Kit.Stack(k.Label(caption,12,k.Secondary,650),Kit.Gap(7),Wrap(item?.Name??"Нет",19,k.Text,600));
            if(item!=null)foreach(var step in item.Steps)section.Children.Add(Wrap("• "+Title(step)+" · "+Policy(step),13,k.Secondary));
            list.Children.Add(Card(section));
        }
        Summary("ДО",e.Before.Recipes,e.OldName);Summary("ПОСЛЕ",e.After,e.NewName);
        return Stage(header,list,OfferFooter("Подтвердить изменение","actions:confirm-edit",ConfirmEdit));
    }
    FrameworkElement DrawRunPreview(){
        var p=session.Run!;var header=OfferHeading("Выполнение: "+p.Name,"Проверены именно шаги сохранённого сценария. Наборы окон не размещаются автоматически.");
        var list=Kit.Stack();
        foreach(var row in p.Rows){
            var ink=row.Probe.Available?k.Success:row.Step.Failure==RecipeFailure.Skip?k.Warning:k.Error;
            string state=row.Probe.Available?"Доступно":row.Step.Failure==RecipeFailure.Skip?"Пропуск":"Блокирует";
            list.Children.Add(Card(Kit.Row((29,k.Icon(Icon(row.Step.Kind),19,ink)),(0,Kit.Stack(Wrap(Title(row.Step),15,k.Text,600),Kit.Gap(3),Wrap(row.Probe.Description,12,k.Secondary),Wrap(Policy(row.Step),12,k.Muted))),(-1,Pill(state,ink)))));
        }
        list.Children.Add(Wrap(p.CanExecute?"Недоступные необязательные шаги будут пропущены.":"Обязательный шаг недоступен или нет доступных действий.",13,p.CanExecute?k.Secondary:k.Warning,550));
        return Stage(header,list,OfferFooter("Выполнить сценарий","actions:confirm-run",ConfirmRun));
    }
    FrameworkElement DrawResult(){
        var r=session.Result!;
        string headline=r.Outcome switch{RecipeOutcome.Completed=>"Запросы отправлены",RecipeOutcome.CompletedWithSkips=>"Завершено с пропусками",
            RecipeOutcome.Partial=>"Выполнение остановлено частично",RecipeOutcome.Cancelled=>"Выполнение отменено",RecipeOutcome.Expired=>"Предпросмотр истёк",_=>"Выполнение остановлено"};
        var header=Kit.Stack(k.Label("Результат",12,k.Secondary,600),Kit.Gap(4),k.Label(headline,23,k.Text,650),Kit.Gap(7),
            Wrap(review?"Изолированный тестовый исполнитель; реальные приложения не запускались.":"Отправленный запрос не является подтверждением видимости окна.",13,k.Secondary),Kit.Gap(12));
        var list=Kit.Stack();
        foreach(var row in r.Rows){
            string state=row.Status switch{RecipeStepStatus.RequestSent=>"Запрос отправлен",RecipeStepStatus.LayoutSelected=>"Набор выбран",RecipeStepStatus.Skipped=>"Пропущено",
                RecipeStepStatus.Blocked=>"Заблокировано",RecipeStepStatus.Unconfirmed=>"Не подтверждено",_=>"Не выполнялось"};
            Brush ink=row.Status switch{RecipeStepStatus.RequestSent or RecipeStepStatus.LayoutSelected=>k.Success,
                RecipeStepStatus.Unconfirmed or RecipeStepStatus.Blocked=>k.Error,RecipeStepStatus.Skipped=>k.Warning,_=>k.Muted};
            list.Children.Add(Card(Kit.Row((30,k.Icon(row.Status is RecipeStepStatus.RequestSent or RecipeStepStatus.LayoutSelected?"check":"info",18,ink)),
                (0,Kit.Stack(Wrap(Title(row.Step),15,k.Text,600),Kit.Gap(3),Wrap(row.Detail,12,k.Secondary))),(-1,Pill(state,ink)))));
        }
        list.Children.Add(Wrap(session.Notice.Length>0?session.Notice:"Никаких скрытых повторов, автоматического отката или размещения окон.",13,k.Secondary));
        var back=Button("К сценариям","actions:back",()=>{session.Back();Render();},"Primary",40);
        return Stage(header,list,Kit.Stack(Kit.Gap(12),new Border{Height=1,Background=k.Edge},Kit.Gap(10),Kit.Row((0,Wrap("Результат текущего выполнения",12,k.Secondary)),(-1,back))));
    }
    public void Dispose(){
        if(disposed)return;disposed=true;countdown.Stop();runCancel?.Cancel();session.Dismiss();
    }
}
