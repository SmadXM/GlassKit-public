
namespace GlassKit.Hub;

record Module(string Id,string? Path,string Version,int Pid,Reply? Reply,string? Error=null){
    public string Name=>"Glass "+Id;
    public bool Running=>Pid>0;
    public bool Fault=>Error!=null||Running&&Reply==null;
    public bool CanControl=>Path!=null&&(!Fault||Error=="Ошибка запуска");
    public string State=>Error??(Running?Reply==null?"Нет связи":"Работает":Path==null?"Не установлен":"Остановлен");
    public string Origin=>Path==null?"":Path==Packages.Active(Id)?"Hub":Path.Contains(@"\bin\",StringComparison.OrdinalIgnoreCase)?"Разработка":"Внешняя установка";
}
sealed partial class Hub
{
    readonly Dictionary<string,string> launchErrors=new();
    readonly Dictionary<string,string> offers=new();
    bool offersStarted;
    async void OnLoaded(object sender,RoutedEventArgs e){
        if(offersStarted||closed)return;
        offersStarted=true;
        using var lifetime=new CancellationTokenSource();
        void End(object? _,EventArgs __)=>lifetime.Cancel();
        Closed+=End;
        try{
            var dir=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../Packages"));
            var found=await OfferCatalog.ScanAsync(dir,lifetime.Token,Log);
            if(closed)return;
            foreach(var pair in found)offers[pair.Key]=pair.Value;
            await Poll();
            if(!closed&&WindowState!=WindowState.Minimized)timer.Start();
        }catch(OperationCanceledException) when(lifetime.IsCancellationRequested){}
        finally{Closed-=End;}
    }
    string? Offer(Module m){
        string v=Packages.Read(m.Id)?.Current??m.Version;
        return offers.TryGetValue(m.Id,out var available)&&Version.TryParse(v,out var installed)&&Version.Parse(available)>installed?available:null;
    }
    static readonly string[] ids=["Audio","Dock"];
    static readonly string root=Path.Combine(SharedLook.Root,"Hub");
    static readonly string log=Path.Combine(root,"hub.log");
    static string Exe(string id)=>"GlassKit."+id+".exe";
    static string? Locate(string id){
        var dir=AppContext.BaseDirectory;
        string run=Startup(id)?.Split('"').ElementAtOrDefault(1)??"";
        var installed=Packages.Active(id);
        if(installed!=null)return installed;
        return new[]{Path.GetFullPath(Path.Combine(dir,"..",id,Exe(id))),
            Path.GetFullPath(Path.Combine(dir,"../../../../GlassKit."+id+"/bin/Release",id=="Dock"?"net10.0-windows10.0.22621.0":"net10.0-windows",Exe(id))),
            run}.FirstOrDefault(f=>Path.GetFileName(f)==Exe(id)&&File.Exists(f));
    }
    static int ProcessId(string id){
        using var self=Process.GetCurrentProcess();
        int pid=0;
        foreach(var p in Process.GetProcessesByName("GlassKit."+id)){
            using(p)try{if(p.SessionId==self.SessionId&&!p.HasExited){
                if(EventWaitHandle.TryOpenExisting(@"Local\GlassKit.Guard."+p.Id,out var guard)){guard.Dispose();continue;}
                pid=p.Id;
            }}catch(InvalidOperationException){}
        }
        return pid;
    }
    static async Task<Module> Probe(string id){
        var pid=ProcessId(id);
        string? path=Locate(id);
        Reply? reply=null;
        if(pid!=0){
            try{
                using var process=Process.GetProcessById(pid);
                path=process.MainModule?.FileName;
                var status=await ModuleControl.Ask(id);
                if(status.Pid==pid&&status.Commands.Contains("stop"))reply=status;
            }catch(Exception){return new(id,path,"",pid,null,"Нет связи");}
        }
        if(path==null)return new(id,null,"",0,null);
        if(!File.Exists(path))return new(id,path,"",pid,null,"Файл не найден");
        var file=FileVersionInfo.GetVersionInfo(path);
        string version=reply?.Version??$"{file.FileMajorPart}.{file.FileMinorPart}.{file.FileBuildPart}";
        var min=id=="Audio"?new Version(0,3,2):new Version(0,4,1);
        return new(id,path,version,pid,reply,new Version(version)<min?"Старая версия":null);
    }
    static async Task<Module> Start(string id,string path){
        if(Packages.Read(id) is {} selected&&Packages.Active(id)==path)Packages.Verify(id,selected.Current);
        if(ProcessId(id)==0){
            using var process=Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=false});
            if(process==null)throw new IOException("Не удалось запустить модуль");
        }
        for(int i=0;i<12;i++){
            await Task.Delay(180);
            var m=await Probe(id);
            if(m.Reply!=null&&string.Equals(m.Path,path,StringComparison.OrdinalIgnoreCase))return m;
        }
        throw new IOException("Модуль не подтвердил запуск. Проверьте версию и работающие экземпляры.");
    }
    static async Task Stop(Module m){
        using var process=Process.GetProcessById(m.Pid);
        var response=await ModuleControl.Ask(m.Id,"stop");
        if(response.Pid!=m.Pid)throw new IOException("Экземпляр изменился");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
    async Task Switch(Module m){
        if(m.Running)await Stop(m);
        else try{await Start(m.Id,m.Path!);launchErrors.Remove(m.Id);}
        catch{launchErrors[m.Id]="Ошибка запуска";throw;}
    }
    async Task Configure(Module m){
        if(!m.Running)await Start(m.Id,m.Path!);
        await ModuleControl.Ask(m.Id,"settings");
    }
    async Task Poll(){
        if(busy||closed||polling||WindowState==WindowState.Minimized)return;
        polling=true;
        try{
            var results=await Task.Run(()=>Task.WhenAll(ids.Select(Probe)));
            if(closed||busy)return;
            bool changed=false;
            foreach(var result in results){
                if(result.Running)launchErrors.Remove(result.Id);
                var m=launchErrors.TryGetValue(result.Id,out var reason)?result with{Error=reason}:result;
                if(!modules.TryGetValue(m.Id,out var prior)||(prior with{Reply=m.Reply})!=m||prior.Reply?.Link!=m.Reply?.Link||prior.Fault!=m.Fault)changed=true;
                modules[m.Id]=m;
            }
            if(changed&&!HasQuery&&!sendingDock&&System.Windows.Input.Mouse.Captured==null&&page is 0 or 1 or 3 or 4 or 5 or 7)RenderPage();
            if(page is 0 or 1)MeasureModules();
        }catch(Exception e){Log(e.Message);}
        finally{polling=false;}
    }
    static void Log(string message){
        try{Directory.CreateDirectory(root);File.AppendAllText(log,$"{DateTime.Now:g}  {message}\n");}catch(IOException){}
    }
    async void Run(Func<Task> action){
        if(busy)return;
        busy=true;IsEnabled=false;
        try{await action();}
        catch(Exception e){Log(e.Message);MessageBox.Show(this,e.Message,"Glass Hub",MessageBoxButton.OK,MessageBoxImage.Warning);}
        finally{
            busy=false;IsEnabled=true;
            while(polling)await Task.Delay(25);
            await Poll();if(!closed){RenderPage();if(page is 0 or 1)MeasureModules();}
        }
    }
    const string Key=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static string? Startup(string id)=>Registry.GetValue(@"HKEY_CURRENT_USER\"+Key,"Glass"+id,null) as string;
    static string Command(string id,string path)=>"\""+path+"\""+(id=="Audio"?" --background":"");
    static void Register(string id,string path,bool enabled){
        using var key=Registry.CurrentUser.CreateSubKey(Key);
        string cmd=Command(id,path);
        if(Startup(id) is {} current&&!current.Equals(cmd,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Для автозапуска уже выбран другой экземпляр. Отключите его в настройках модуля.");
        if(enabled)key.SetValue("Glass"+id,cmd);else key.DeleteValue("Glass"+id,false);
    }
    static void Folder(string path)=>Process.Start(new ProcessStartInfo("explorer.exe"){ArgumentList={path}})?.Dispose();
    FrameworkElement Catalog(){
        string[] labels=["Все доступные","Установленные","Запущенные"];
        var tabs=Row(Enumerable.Range(0,3).Select(i=>(0d,(UIElement)kit.Button(labels[i],()=>{filter=i;RenderPage();},i==filter?"Secondary":"Ghost"))).ToArray());
        var panel=Stack(Gap(10),Row((0,tabs),(16,Gap(1)),(144,kit.Button("Импорт ZIP",Import,"Primary"))));
        foreach(var m in modules.Values.Where(m=>filter==0||filter==1&&m.Path!=null||filter==2&&m.Running)){
            var line=T("",12,kit.Muted);metrics[m.Id]=line;
            var group=Stack(Row((60,Mark(m.Id,44)),(0,Stack(T(m.Name+"   "+m.Version,18,null,600),T(Offer(m) is {} v?m.Origin+"   ·   Доступна "+v:m.Origin,12,kit.Muted)) ),
                (125,T(m.State,13,m.Fault?kit.Warning:m.Running?kit.Success:kit.Secondary))));
            if(m.Path!=null){
                var launch=kit.Button(m.Running?"Остановить":"Запустить",()=>Run(()=>Switch(m)));
                var open=kit.Button("Настройки",()=>Run(()=>Configure(m)));
                launch.IsEnabled=open.IsEnabled=m.CanControl;
                var auto=kit.GlassToggle("Автозапуск "+m.Name,Startup(m.Id)==Command(m.Id,m.Path),v=>Run(()=>{Register(m.Id,m.Path,v);return Task.CompletedTask;}));
                group.Children.Add(Gap(14));
                group.Children.Add(Row((107,launch),(8,Gap(1)),(104,open),(90,kit.Button("Папка",()=>Folder(Path.GetDirectoryName(m.Path)!),"Ghost")),
                    (0,Gap(1)),(88,T("Автозапуск",13)),(44,auto)));
                if(m.Running){group.Children.Add(Gap(9));group.Children.Add(line);}
            }else group.Children.Add(kit.Button("Выбрать локальный пакет",Import));
            panel.Children.Add(Gap(16));panel.Children.Add(Box(group));
        }
        if(panel.Children.Count==2)panel.Children.Add(T("Нет модулей по этому фильтру"));
        return panel;
    }
}
