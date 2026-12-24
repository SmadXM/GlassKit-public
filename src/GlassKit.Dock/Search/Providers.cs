namespace GlassKit.Dock.Search;

static class Providers
{
    static Hit Setting(string name,string page,string alias)=>new("settings",name,"Параметры Windows",page,"\uE713",alias);
    static Hit Glass(string name,string key,string aliases)=>new("glass",name,"GlassKit",key,"\uECAA",aliases);
    static Hit Action(string name,string key,string icon,string alias)=>new("actions",name,"Действие Windows",key,icon,alias);
    internal static readonly Hit[] Builtins=[
        Setting("Дисплей","display","экран|display|разрешение"),Setting("Звук","sound","громкость|sound|звук"),
        Setting("Bluetooth","bluetooth","блютуз"),Setting("Wi-Fi","network-wifi","wifi|вайфай"),
        Setting("Сеть и Интернет","network-status","network|интернет|ethernet"),
        Setting("Центр обновления Windows","windowsupdate","update|обновления windows|windows update"),
        Setting("Устройства","connecteddevices","devices|принтер"),Setting("Хранилище","storagesense","память|storage|диск"),
        Setting("Персонализация","personalization","обои|темы|personalization"),Setting("Уведомления Windows","notifications","notifications"),
        Glass("Glass Clipboard","clipboard","буфер обмена|история буфера|glass clipboard|clipboard"),
        Glass("Glass Drop","drop","файловая полка|полка файлов|glass drop|file shelf"),
        new("glass","Glass Capture","Ножницы Windows · выбор области, окна или экрана",CaptureLink.Key,"\uE722","glass capture|захват экрана|скриншот|screenshot|снимок экрана|снимок области|снимок окна"),
        Glass("Glass Workspace","workspace","раскладки окон|рабочее пространство|группы окон|workspace|layouts"),
        Glass("GlassKit Hub","hub","хаб|glass hub|центр glasskit"),
        Glass("Glass Audio Mixer","mixer","микшер|звуковой микшер|громкость"),
        Glass("Glass Control Center","center","управление|быстрые настройки"),
        Glass("Glass Notifications","notifications","уведомления|календарь"),
        Glass("Glass Widgets","widgets","виджеты|погода"),Glass("Настройки Glass Dock","dock","dock|док|панель задач"),
        Action("Диспетчер задач","taskmgr","\uE9D9","task manager|taskmgr"),
        Action("Проводник","explorer","\uE8B7","explorer|файлы"),
        Action("Снимок экрана","snip","\uE722","ножницы|скриншот|screenshot"),
        Action("Заблокировать компьютер","lock","\uE72E","lock|блокировка"),
        Action("Перезагрузка","restart","\uE777","restart|перезапуск"),
        Action("Выключение","poweroff","\uE7E8","shutdown|выключить компьютер"),
        Action("Выход из учётной записи","signout","\uE748","выйти|sign out"),
        Action("Сон","sleep","\uE708","sleep|спящий режим")
    ];
    internal static IEnumerable<Hit> Windows(Options options){
        foreach(var tile in Enumerate(options))
            foreach(var w in tile.Windows)
                yield return new("windows",w.Title,"Окно   ·   "+tile.App.Name,w.Path,"\uE737",
                    tile.App.Name+"|"+Path.GetFileNameWithoutExtension(w.Path),w);
    }
    internal static IEnumerable<Hit> Pins(Options options)=>options.Pins.Select(p=>new Hit("apps",p.Name,"Закреплено в Dock",
        p.Launch,"\uE718",Path.GetFileNameWithoutExtension(p.Key)));
    public static Hit[] Commands(string term){
        var system=Environment.SystemDirectory;
        string input=term[1..].Trim();
        return new[]{"cmd","powershell","notepad","calc","taskmgr","control","mspaint","regedit"}
            .Where(x=>x.StartsWith(input,StringComparison.OrdinalIgnoreCase))
            .Select(x=>Path.Combine(system,x=="powershell"?@"WindowsPowerShell\v1.0\powershell.exe":x+".exe"))
            .Where(File.Exists).Select(path=>new Hit("commands","Запустить "+Path.GetFileName(path),path,path,"\uE756")).ToArray();
    }
    public static Hit? Web(string q,int engine){
        if(q.StartsWith("web ",StringComparison.OrdinalIgnoreCase)){
            string[] urls=["https://www.bing.com/search?q=","https://www.google.com/search?q=",
                "https://duckduckgo.com/?q=","https://yandex.ru/search/?text="];
            return new("web",q[4..].Trim(),"Поиск в интернете   ·   "+LauncherOptions.Engines[engine],
                urls[engine]+Uri.EscapeDataString(q[4..].Trim()),"\uE774");
        }
        bool absolute=q.StartsWith("https://",StringComparison.OrdinalIgnoreCase)||q.StartsWith("http://",StringComparison.OrdinalIgnoreCase);
        if(!absolute&&(!q.Contains('.')||q.Any(char.IsWhiteSpace)||q.Contains(':')||q.Contains('\\')))return null;
        if(!Uri.TryCreate(absolute?q:"https://"+q,UriKind.Absolute,out var uri)||uri.UserInfo!=""||
            uri.Scheme is not ("http" or "https")||string.IsNullOrEmpty(uri.Host))return null;
        if(!absolute&&(uri.HostNameType!=UriHostNameType.Dns||uri.Host.Split('.').Last().Length<2||
            uri.Host.Split('.').Last().ToLowerInvariant() is "exe" or "lnk" or "pdf" or "zip" or "txt" or "docx" or "png" or "jpg" or "cs" or "sln" or "slnx"))return null;
        return new("web",uri.Host,"Открыть в браузере   ·   "+uri.AbsoluteUri,uri.AbsoluteUri,"\uE774");
    }
}

sealed class Coordinator:IDisposable
{
    readonly Catalog catalog=new();
    internal readonly Ranking Rank=new();
    CancellationTokenSource? active;
    Options options=new();
    LauncherOptions prefs=new();
    Task<Hit[]> windows=Task.FromResult(Array.Empty<Hit>());
    public void Start(LauncherOptions config){
        prefs=config;options=Options.Load();Rank.Load(config.History);
        if(config.Has("apps"))catalog.Prepare();
        var snapshot=options;
        windows=config.Has("windows")?Task.Run(()=>Providers.Windows(snapshot).ToArray()):Task.FromResult(Array.Empty<Hit>());
    }
    public void Cancel(){active?.Cancel();active?.Dispose();active=null;}
    public void Dispose(){Cancel();catalog.Dispose();}
    public async Task Find(string query,Action<Hit[],string> display){
        Cancel();string q=query.Trim();
        if(q==""){display([],"");return;}
        active=new();var token=active.Token;
        var config=prefs;
        try{
            if(q.StartsWith('>')){
                display(config.Has("commands")?Providers.Commands(q):[],config.Has("commands")?"Укажите имя поддерживаемой команды":"Команды отключены в Hub");return;
            }
            var web=config.Has("web")?Providers.Web(q,config.Engine):null;
            bool explicitWeb=q.StartsWith("web ",StringComparison.OrdinalIgnoreCase)||q.Contains("://");
            if(explicitWeb){display(web==null?[]:[web],web==null?"Проверьте адрес и настройки веб-поиска":"");return;}
            if(config.Has("math")&&Calculator.Evaluate(q) is {} calc){display([calc],"");return;}
            var hits=Providers.Builtins.Where(h=>config.Has(h.Source)).ToList();
            if(web!=null)hits.Add(web);
            if(config.Has("apps"))hits.AddRange(Providers.Pins(options));
            bool files=config.Has("files")&&q.Length>=2;
            var index=files?FileProvider.Find(q,token):null;
            var apps=config.Has("apps")?catalog.Apps():null;
            var open=windows;
            async Task Publish(string status){
                token.ThrowIfCancellationRequested();
                var unique=hits.DistinctBy(h=>h.Source=="apps"?"app:"+h.Title:h.Id,StringComparer.OrdinalIgnoreCase).ToArray();
                var result=await Task.Run(()=>Rank.Sort(unique,q,config.Limit,token),token);
                if(!token.IsCancellationRequested)display(result,status);
            }
            if(!open.IsCompleted||apps is {IsCompleted:false})await Publish("Поиск…");
            hits.AddRange(await open.WaitAsync(token));
            if(apps!=null)hits.AddRange(await apps.WaitAsync(token));
            await Publish(files?"Поиск в индексе…":"");
            if(index!=null){
                var data=await index;
                hits.AddRange(data.Items);
                await Publish(data.Unavailable?"Индекс Windows Search недоступен":"");
            }
        }catch(OperationCanceledException){}
        catch(Exception){if(!token.IsCancellationRequested)display([],"Не удалось получить результаты");}
    }
}
