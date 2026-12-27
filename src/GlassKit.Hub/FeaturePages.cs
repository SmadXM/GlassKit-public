namespace GlassKit.Hub;

sealed partial class Hub
{
    FeaturePageOperation? featurePage;
    void EndFeaturePage(){var previous=featurePage;featurePage=null;previous?.Dispose();}
    static IFeatureLaunchLease? PrepareFeature(FeatureModule module,CancellationToken token)=>
        FeatureModuleLink.Prepare(module,token) is {} prepared?new FeatureModuleLease(prepared):null;
    FrameworkElement StudioPage()=>FeaturePage(FeatureModule.Studio,token=>FeatureModuleLink.Available(FeatureModule.Studio,token),token=>PrepareFeature(FeatureModule.Studio,token));
    FrameworkElement ActionsPage()=>FeaturePage(FeatureModule.Actions,token=>FeatureModuleLink.Available(FeatureModule.Actions,token),token=>PrepareFeature(FeatureModule.Actions,token));
    FrameworkElement WorkspaceProPage()=>FeaturePage(FeatureModule.WorkspacePro,token=>FeatureModuleLink.Available(FeatureModule.WorkspacePro,token),token=>PrepareFeature(FeatureModule.WorkspacePro,token));
    internal FrameworkElement FeaturePage(FeatureModule module,Func<CancellationToken,bool> available,Func<CancellationToken,IFeatureLaunchLease?> prepare)
    {
        EndFeaturePage();
        var (name,title,buttonLabel,introduction,head1,text1,head2,text2)=module switch{
            FeatureModule.Studio=>("Glass Studio","Редактор профилей","Открыть Glass Studio","Соберите независимые раскладки Windows/macOS, проверьте точные изменения и сохраните профиль.",
                "Локальные черновики","Порядок и видимость элементов, ручные предпочтения мониторов; можно явно сравнить с текущими файлами настроек. Сохранение не применяет настройки оболочки.",
                "Пока без применения","Привязка реального монитора и применение раскладки к рабочему столу пока недоступны. Черновики хранятся только в Studio."),
            FeatureModule.Actions=>("Glass Actions","Локальные сценарии","Открыть Glass Actions","Составьте сценарий из известных действий, сохраните его и проверьте перед выполнением.",
                "Только явное подтверждение","Редактирование и выполнение подтверждаются отдельно, запросы выполняются по очереди. Без свободных команд и путей.",
                "Доступные действия","Glass Drop и Glass Workspace из того же комплекта. Микшер, Hub и выбор именованной раскладки пока недоступны; окна не расставляются автоматически."),
            FeatureModule.WorkspacePro=>("Glass Workspace Pro","Библиотека раскладок v2","Открыть Glass Workspace Pro","Создавайте отдельные проверяемые профили окон. Обычный Workspace и Overview остаются доступными без изменений.",
                "Явный снимок состава окон","Список доступных окон запрашивается только по отдельной кнопке обновления. Выберите нужные, проверьте черновик и подтвердите сохранение.",
                "Только редактор","Сохранение, переименование, удаление и отмена v2. Окна не перемещаются и приложения не запускаются; живое чтение окон ещё требует ручной проверки."),
            _=>throw new ArgumentException("Unknown feature module.",nameof(module))};
        var intro=T(introduction,14,kit.Secondary);
        intro.TextWrapping=TextWrapping.Wrap;
        FrameworkElement Detail(string head,string text){var paragraph=T(text,13,kit.Secondary);paragraph.TextWrapping=TextWrapping.Wrap;
            return Box(Stack(T(head,16,null,600),Gap(6),paragraph),15);}
        var body=Stack(T(title,20,null,625),Gap(8),intro,Gap(18),Detail(head1,text1),Gap(10),Detail(head2,text2));
        var status=T("Проверяем комплект…",13,kit.Secondary);
        status.TextWrapping=TextWrapping.Wrap;
        FeaturePageOperation? operation=null;
        var button=kit.Button(buttonLabel,()=>operation?.Click(),"Primary",40);
        button.IsEnabled=false;
        var current=new FeaturePageOperation(Dispatcher,available,prepare,state=>{
            button.IsEnabled=state is FeaturePageState.Ready or FeaturePageState.Requested or FeaturePageState.Failed;
            status.Text=state switch{
                FeaturePageState.Loading=>"Проверяем комплект…",
                FeaturePageState.Ready=>"Доступен в этом комплекте.",
                FeaturePageState.Verifying=>"Проверяем актуальные файлы перед запуском…",
                FeaturePageState.Unavailable=>"Комплект отсутствует, изменён или несовместим.",
                FeaturePageState.Requested=>"Запуск "+name+" запрошен.",
                _=>"Не удалось запустить "+name+". Повторите проверку комплекта."
            };
        });
        operation=current;featurePage=current;
        body.Loaded+=(_,_)=>{if(ReferenceEquals(featurePage,current))current.Start();};
        body.Unloaded+=(_,_)=>{if(ReferenceEquals(featurePage,current))EndFeaturePage();else current.Dispose();};
        body.Children.Add(Gap(16));body.Children.Add(button);body.Children.Add(Gap(6));body.Children.Add(status);
        body.Children.Add(Gap(14));var note=T("Отдельный инструмент: не запускается автоматически и не меняет параметры запуска GlassKit.",13,kit.Muted);note.TextWrapping=TextWrapping.Wrap;body.Children.Add(note);
        return body;
    }
}
