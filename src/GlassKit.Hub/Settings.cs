using System.Text.Json;
namespace GlassKit.Hub;
sealed partial class Hub
{
    readonly Dictionary<int,(long Tick,double Cpu)> readings=new();
    void MeasureModules(){
        long bytes=0;double usage=0;bool pending=false;
        foreach(var m in modules.Values.Where(m=>m.Running)){
            try{
                using var process=Process.GetProcessById(m.Pid);
                var tick=Environment.TickCount64;
                double time=process.TotalProcessorTime.TotalMilliseconds;
                long ws=process.WorkingSet64;
                var age=DateTime.Now-process.StartTime;
                bytes+=ws;
                string cpu="…";
                if(readings.TryGetValue(m.Pid,out var last)&&tick>last.Tick){
                    var value=Math.Max(0,(time-last.Cpu)*100/(tick-last.Tick)/Environment.ProcessorCount);
                    usage+=value;cpu=$"{value:F1}%";
                }else pending=true;
                readings[m.Pid]=(tick,time);
                if(metrics.TryGetValue(m.Id,out var text))
                    text.Text=$"CPU  {cpu}       Working Set  {ws/1048576d:F1} МиБ       В работе  {(int)age.TotalHours} ч {age.Minutes} мин";
            }catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){pending=true;}
        }
        sum.Text=$"CPU  {(pending?"…":usage.ToString("F1")+"%")}      Σ Working Set  {bytes/1048576d:F1} МиБ";
    }
    record Bounds(double Left,double Top,double Width,double Height,bool Maximized);
    static string GeometryFile=>Path.Combine(root,"window.json");
    void Restore(){
        try{
            if(!File.Exists(GeometryFile))return;
            var b=JsonSerializer.Deserialize<Bounds>(File.ReadAllText(GeometryFile));
            if(b==null||b.Width<MinWidth||b.Height<MinHeight||b.Width>SystemParameters.VirtualScreenWidth||
                b.Height>SystemParameters.VirtualScreenHeight||b.Left<SystemParameters.VirtualScreenLeft||
                b.Top<SystemParameters.VirtualScreenTop||b.Left+160>SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth||
                b.Top+80>SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight)return;
            WindowStartupLocation=WindowStartupLocation.Manual;
            Left=b.Left;Top=b.Top;Width=b.Width;Height=b.Height;
            if(b.Maximized)WindowState=WindowState.Maximized;
        }catch(Exception e){Log(e.Message);}
    }
    void SaveBounds(){
        try{
            var b=RestoreBounds;Directory.CreateDirectory(root);
            File.WriteAllText(GeometryFile,JsonSerializer.Serialize(new Bounds(b.Left,b.Top,b.Width,b.Height,WindowState==WindowState.Maximized)));
        }catch(Exception e){Log(e.Message);}
    }
    FrameworkElement SettingsPage(){
        string path=Environment.ProcessPath!;
        var panel=Stack(T("Запуск при входе в Windows",17,null,600),Gap(12),
            Toggle("Glass Hub",StartupRegistration.Owned("Hub",Command("Hub",path)),x=>Run(()=>{Register("Hub",path,x);return Task.CompletedTask;})));
        foreach(var m in modules.Values.Where(m=>m.Path!=null)){
            panel.Children.Add(Gap(6));
            panel.Children.Add(Toggle(m.Name,StartupRegistration.Owned(m.Id,Command(m.Id,m.Path!)),v=>Run(()=>{
                Register(m.Id,m.Path!,v);return Task.CompletedTask;})));
        }
        return Stack(T("Параметры этого пользователя",14,kit.Secondary),Gap(19),Box(panel),Gap(19),
            Box(Stack(T("Управляемые установки",17,null,600),Gap(6),T(Packages.Root,13,kit.Secondary),Gap(12),
                Row((0,kit.Button("Открыть папку",()=>Run(()=>{Directory.CreateDirectory(Packages.Root);Folder(Packages.Root);return Task.CompletedTask;}))),
                    (12,Gap(1)),(0,kit.Button("Сменить расположение",()=>Run(()=>{Packages.Choose();return Task.CompletedTask;})))))),
            Gap(20),Row((0,T("Журнал Glass Hub",15,null,580)),(165,kit.Button("Открыть журнал",()=>Run(()=>{
                if(!File.Exists(log))Log("Журнал создан");
                Process.Start(new ProcessStartInfo("notepad.exe"){ArgumentList={log}})?.Dispose();return Task.CompletedTask;
            })))));
    }
    FrameworkElement About()=>Stack(Gap(22),Mark("Hub",78),Gap(22),T("GlassKit   /   Hub",24,null,630),Gap(6),
        T($"Версия {DisplayVersion}    ·    Windows x64    ·    .NET 10",14,kit.Muted),Gap(28),
        T("Модули работают самостоятельно, даже когда Hub закрыт."),Gap(12),
        T("Установки и обновления выполняются локально.",14,kit.Secondary));
}
