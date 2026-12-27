using System.ComponentModel;

namespace GlassKit.Hub;

// Keep the exact new process handle through the first acknowledgement. A shell
// guard or another instance cannot substitute for that process; classify actual
// termination separately from creation/inspection errors or missing handshake.
internal static class ModuleStartup
{
    internal static Process Launch(string id,string path){
        try{
            return Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=false})
                ??throw new IOException($"Не удалось создать процесс Glass {id}.");
        }catch(Win32Exception e){
            throw new IOException($"Не удалось создать процесс Glass {id} ({Path.GetFileName(path)}), код Windows {e.NativeErrorCode}: {e.Message}",e);
        }
    }
    static void CheckExit(string id,Process? child){
        if(child?.HasExited==true){
            var diagnostic=id=="Dock"&&child.ExitCode is 2 or 3?
                @" См. журнал GlassKit\modules\dock\startup-parent-*.log и startup-guard-*.log в %LOCALAPPDATA%.":" Проверьте события .NET Runtime / Application Error.";
            throw new IOException($"Glass {id} завершился до подтверждения запуска (PID {child.Id}, код 0x{unchecked((uint)child.ExitCode):X8})."+diagnostic);
        }
    }
    internal static async Task<T> WaitAsync<T>(string id,Process? child,Func<int?,Task<T?>> probe,int attempts=12,int interval=180) where T:class
    {
        for(int i=0;i<attempts;i++){
            await Task.Delay(interval);
            CheckExit(id,child);
            T? result;
            try{result=await probe(child?.Id);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException){
                // If inspection raced process teardown, the retained process handle
                // provides the accurate exit code rather than an unrelated access error.
                if(child!=null&&!child.HasExited){
                    using var grace=new CancellationTokenSource(300);
                    try{await child.WaitForExitAsync(grace.Token);}
                    catch(OperationCanceledException) when(grace.IsCancellationRequested){}
                }
                CheckExit(id,child);
                throw new IOException($"Не удалось проверить ответ Glass {id}: {e.Message}",e);
            }
            CheckExit(id,child);
            if(result!=null)return result;
        }
        throw new IOException($"Glass {id} не подтвердил запуск. Проверьте версию и работающие экземпляры.");
    }
}
