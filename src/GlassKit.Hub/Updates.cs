namespace GlassKit.Hub;
sealed partial class Hub
{
    bool Confirm(string question)=>MessageBox.Show(this,question,"Glass Hub",MessageBoxButton.YesNo,
        MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Import(){
        var dialog=new OpenFileDialog{Title="Импорт модуля GlassKit",Filter="Пакет GlassKit|*.zip"};
        var bundled=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../Packages"));
        if(Directory.Exists(bundled))dialog.InitialDirectory=bundled;
        if(dialog.ShowDialog(this)!=true)return;
        Run(async ()=>{
            var package=await Task.Run(()=>Packages.Inspect(dialog.FileName));
            var m=package.Info;var old=Packages.Read(m.Id);
            if(old!=null&&Version.Parse(m.Version)<=Version.Parse(old.Current))
                throw new IOException("Для обновления выберите более новую версию");
            string title=old==null?"Установить":"Обновить "+old.Current+" →";
            if(!Confirm($"{title} Glass {m.Id} {m.Version} и запустить для проверки?\n\n{Packages.Folder(m.Id,m.Version)}"))return;
            await ActivatePackage(m.Id,m.Version,package);
            Navigate(4);
        });
    }
    static async Task ActivatePackage(string id,string version,Package? package){
        var old=Packages.Read(id);
        var prior=Packages.Active(id);
        var m=await Probe(id);
        if(m.Running&&(prior==null||m.Path!=prior||!m.CanControl))throw new IOException("Сначала закройте внешний экземпляр Glass "+id);
        if(old!=null)Packages.Verify(id,old.Current);
        if(package!=null)await Task.Run(()=>Packages.Install(package));
        else Packages.Verify(id,version);
        bool auto=prior!=null&&Startup(id)==Command(id,prior);
        if(m.Running)await Stop(m);
        string target=Path.Combine(Packages.Folder(id,version),Exe(id));
        try{
            var launched=await Start(id,target);
            var expected=Version.Parse(version).ToString(3);
            if(launched.Version!=expected)throw new IOException("Не совпадает версия программы");
            Packages.Select(id,new(version,old?.Current));
            if(auto){
                using var key=Registry.CurrentUser.CreateSubKey(Key);
                if(Startup(id)==Command(id,prior!))key.SetValue("Glass"+id,Command(id,target));
            }
            Log($"Glass {id} {version} запущен");
        }catch{
            Packages.Select(id,old);
            var current=await Probe(id);
            if(current.Running&&current.Path==target&&current.CanControl)await Stop(current);
            if(m.Running&&ProcessId(id)==0)await Start(id,prior!);
            throw;
        }
    }
    async Task Remove(string id,Selection selection){
        var paths=Directory.GetDirectories(Path.Combine(Packages.Root,id))
            .Select(d=>Path.GetFileName(d)).Where(v=>Version.TryParse(v,out _)).ToArray();
        foreach(var v in paths)Packages.Verify(id,v);
        var m=await Probe(id);
        if(m.Running&&m.Path!=Packages.Active(id))throw new IOException("Сначала закройте внешнюю установку");
        if(m.Running)await Stop(m);
        if(Startup(id)==Command(id,Packages.Active(id)!))Register(id,Packages.Active(id)!,false);
        Packages.Select(id,null);
        foreach(var v in paths)Packages.Remove(id,v);
    }
    FrameworkElement Updates(){
        var list=Stack(T("Локальные пакеты   ·   Windows x64",14,kit.Secondary),Gap(20),
            Box(Row((0,Stack(T("Установка из ZIP",18,null,600),Gap(6),T("Проверим версию и файлы до установки.",13,kit.Secondary))),
            (145,kit.Button("Выбрать пакет",Import,"Primary",40)))),Gap(22));
        foreach(string id in ids){
            var selected=Packages.Read(id);
            var panel=Stack(Row((60,Mark(id,42)),(0,T("Glass "+id,17,null,600)),
                (-1,T(selected==null?modules.GetValueOrDefault(id)?.Origin??"":"Версия "+selected.Current,13,kit.Secondary))));
            if(modules.GetValueOrDefault(id) is {} module&&Offer(module) is {} version)
                panel.Children.Add(T("Доступен локальный пакет "+version,13,kit.Accent));
            if(selected!=null){
                panel.Children.Add(Gap(14));
                var rollback=selected.Previous;
                var first=rollback==null?T("Нет предыдущей версии",13,kit.Muted):(UIElement)kit.Button("Вернуть "+rollback,()=>{
                    if(Confirm($"Вернуть Glass {id} {rollback}?"))Run(()=>ActivatePackage(id,rollback,null));});
                panel.Children.Add(Row((0,first),(12,Gap(1)),(176,kit.Button("Удалить установку",()=>{
                    if(Confirm($"Удалить управляемые версии Glass {id}? Настройки сохранятся."))Run(()=>Remove(id,selected));
                },"Danger"))));
                panel.Children.Add(kit.Button("Сбросить локальные настройки…",()=>{
                    if(ProcessId(id)!=0){MessageBox.Show(this,"Сначала остановите модуль.");return;}
                    if(Confirm($"Удалить общие для всех установок Glass {id} локальные настройки?"))
                        Run(()=>{File.Delete(Path.Combine(SharedLook.Root,"modules",id.ToLowerInvariant(),"settings.json"));return Task.CompletedTask;});
                },"Ghost"));
            }
            list.Children.Add(Box(panel));list.Children.Add(Gap(12));
        }
        return list;
    }
}
