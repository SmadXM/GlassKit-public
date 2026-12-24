using System.Diagnostics;
using System.Windows;

namespace GlassKit.Dock.Search;

sealed partial class LauncherWindow
{
    [DllImport("user32")] static extern bool LockWorkStation();
    [DllImport("powrprof")] [return:MarshalAs(UnmanagedType.U1)]
    static extern bool SetSuspendState(byte hibernate,byte force,byte disableWake);
    static string SystemExe(string file)=>Path.Combine(Environment.SystemDirectory,file+".exe");
    static void Run(string path,params string[] args){
        var info=new ProcessStartInfo(path){UseShellExecute=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        Process.Start(info)?.Dispose();
    }
    void Failed(string message){
        if(!opened)return;
        note=message;Draw();query.Focus();
    }
    bool Copy(string value){
        try{Clipboard.SetText(value);return true;}
        catch(Exception){Failed("Буфер обмена недоступен");return false;}
    }
    static bool? OpenDrop(Hit hit,Func<bool> show)=>hit is {Source:"glass",Target:"drop"}?show():null;
    static bool? OpenWorkspace(Hit hit,Func<bool> show)=>hit is {Source:"glass",Target:"workspace"}?show():null;
    static bool? OpenClipboard(Hit hit,Func<bool> show)=>hit is {Source:"glass",Target:"clipboard"}?show():null;
    internal static bool WorkspaceRouteChecks(){
        var rank=new Ranking();var entries=Providers.Builtins;
        var result=rank.Sort(entries,"раскладки окон",5,CancellationToken.None).FirstOrDefault();
        if(result==null||rank.Sort(entries,"glass workspace",5,CancellationToken.None).FirstOrDefault()?.Id!=result.Id)return false;
        var shelf=rank.Sort(entries,"файловая полка",5,CancellationToken.None).FirstOrDefault();int dropCalls=0;
        if(shelf?.Title!="Glass Drop"||OpenDrop(shelf,()=>{dropCalls++;return true;})!=true||OpenDrop(shelf with{Source="files"},()=>{dropCalls++;return true;})!=null||dropCalls!=1)return false;
        var clip=rank.Sort(entries,"буфер обмена",5,CancellationToken.None).FirstOrDefault();int clips=0;
        if(clip?.Title!="Glass Clipboard"||OpenClipboard(clip,()=>{clips++;return true;})!=true||OpenClipboard(clip with{Source="files"},()=>{clips++;return true;})!=null||clips!=1)return false;
        int calls=0;bool enabled=true;bool Open(){calls++;return enabled;}
        bool good=OpenWorkspace(result,Open)==true&&calls==1;enabled=false;
        return good&&OpenWorkspace(result,Open)==false&&calls==2&&OpenWorkspace(result with{Source="commands"},Open)==null&&calls==2&&CaptureRouteChecks();
    }
    internal static bool CaptureRouteChecks(){
        var rank=new Ranking();var entries=Providers.Builtins;
        var hit=rank.Sort(entries,"glass capture",5,CancellationToken.None).FirstOrDefault();int calls=0;
        if(hit is not {Source:"glass",Target:CaptureLink.Key,Title:"Glass Capture"}||
            rank.Sort(entries,"захват экрана",5,CancellationToken.None).FirstOrDefault()?.Id!=hit.Id||
            !entries.Any(h=>h is {Source:"actions",Target:"snip"}))return false;
        bool Open(){calls++;return calls==1;}
        return CaptureLink.Route(hit.Source,hit.Target,Open)==true&&CaptureLink.Route(hit.Source,hit.Target,Open)==false&&
            CaptureLink.Route("files",hit.Target,Open)==null&&CaptureLink.Route("glass","capture;unsafe",Open)==null&&
            CaptureLink.Route("glass","",Open)==null&&calls==2&&
            CaptureLink.OpenWith(appId=>(appId==CaptureLink.AppId?0:-1,1u))&&
            !CaptureLink.OpenWith(_=>(-1,1u))&&!CaptureLink.OpenWith(_=>(0,0u));
    }
    internal static bool LookRouteChecks(){
        var file=new Hit("files","demo","",@"C:\Glass fixtures\sample & (one).txt","");
        return Actions(file).SequenceEqual(new[]{"Открыть",PreviewAction,"Расположение","Копировать путь"})&&
            !Actions(file with{IsDirectory=true}).Contains(PreviewAction)&&!Actions(file with{Source="apps"}).Contains(PreviewAction)&&
            !Actions(file with{Source="commands"}).Contains(PreviewAction)&&!Actions(file with{Target=@"\\example.invalid\share\demo.txt"}).Contains(PreviewAction);
    }
    void PreviewFile(Hit hit){
        if(!opened||!CanPreview(hit))return;
        if(!GetWindowRect(handle,out var rect)){Failed("Не удалось определить окно поиска");return;}
        if(!LookLink.Open(hit.Target,rect.L+rect.Width/2,rect.T+rect.Height/2)){Failed("Glass Look не найден. Проверьте полный комплект приложения");return;}
        Dismiss(false,true);
    }
    void Execute(){
        if(!opened||hits.ElementAtOrDefault(selected) is not {} hit)return;
        string operation=Actions(hit)[action];
        if(operation==PreviewAction){PreviewFile(hit);return;}
        if(operation.StartsWith("Копир",StringComparison.Ordinal)){
            if(Copy(hit.Value))Dismiss(true);
            return;
        }
        try{
            if(operation=="Расположение"){
                Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/select,",hit.Target);
                Dismiss(false,true);return;
            }
            if(hit.Confirm||hit.Source=="files"&&Path.GetExtension(hit.Target).ToLowerInvariant() is
                ".cmd" or ".bat" or ".exe" or ".scr" or ".ps1" or ".vbs" or ".js" or ".msi" or ".url" or ".com" or ".hta" or ".reg"){
                confirming=true;
                try{
                    if(MessageBox.Show(this,$"Выполнить «{hit.Title}»?\n{(hit.Confirm?"Сохраните изменения перед продолжением.":hit.Target)}",
                        "Glass Launcher",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                }finally{confirming=false;}
            }
            switch(hit.Source){
                case "windows":
                    if(hit.Window is not {} w||!Valid(w)){Failed("Окно больше недоступно");return;}
                    Switch(w);break;
                case "glass":
                    if(CaptureLink.Route(hit.Source,hit.Target,CaptureLink.Open) is {} captureOpened){
                        if(!captureOpened){Failed("Ножницы Windows недоступны; попробуйте Win+Shift+S");return;}
                    }else if(OpenDrop(hit,DropLink.Show) is {} shown){
                        if(!shown){Failed("Glass Drop не найден. Проверьте полный комплект приложения");return;}
                    }else if(OpenClipboard(hit,ClipboardLink.Show) is {} clipOpened){
                        if(!clipOpened){Failed("Glass Clipboard не найден. Проверьте полный комплект приложения");return;}
                    }else if(OpenWorkspace(hit,WorkspaceLink.Show) is {} launched){
                        if(!launched){Failed("Glass Workspace не найден. Проверьте полный комплект приложения");return;}
                    }else{Dismiss(false,true);glass(hit.Target);}break;
                case "settings":Run("ms-settings:"+hit.Target);break;
                case "apps" when hit.Target.StartsWith(@"shell:AppsFolder\",StringComparison.Ordinal):
                    Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),hit.Target);break;
                case "apps" when Path.GetExtension(hit.Target).ToLowerInvariant() is ".lnk" or ".exe":
                case "files":
                case "commands":
                    if(!Path.IsPathFullyQualified(hit.Target))throw new IOException();
                    Run(hit.Target);break;
                case "web":Run(hit.Target);break;
                case "actions":
                    switch(hit.Target){
                        case "lock":if(!LockWorkStation())throw new IOException();break;
                        case "sleep":if(!SetSuspendState(0,0,0))throw new IOException();break;
                        case "restart":Run(SystemExe("shutdown"),"/r","/t","0");break;
                        case "poweroff":Run(SystemExe("shutdown"),"/s","/t","0");break;
                        case "signout":Run(SystemExe("shutdown"),"/l");break;
                        case "taskmgr":Run(SystemExe("taskmgr"));break;
                        case "snip":Run("ms-screenclip:");break;
                        case "explorer":Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"));break;
                    }
                    break;
                default:throw new IOException();
            }
            if(opened)Dismiss(false,true);
            if(prefs.History)coordinator.Rank.Record(hit);
        }catch(Exception){Failed("Действие недоступно. Проверьте путь или разрешения");}
    }
}
