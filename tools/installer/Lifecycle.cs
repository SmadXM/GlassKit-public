using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// Standalone x64 .NET Framework helper (Windows 11 inbox runtime). No UI,
// service, injection, shell mutation, dependency installation or forced exit.
namespace GlassKitInstaller {
internal static class Ownership {
    internal const string AppId="{4FCA6E5B-1BA2-4798-99F1-C0BC46269056}";
    internal const string Marker="installer-owner-v1.json";
    internal static readonly string[] ModuleIds={"Hub","Dock","Audio","ControlCenter","Clipboard","Drop","Look","Workspace"};
    internal static readonly string[] StartupNames={"GlassHub","GlassDock","GlassAudio"};
    internal sealed class Manifest {public int Schema{get;set;}public string AppId{get;set;}public string Version{get;set;}public Dictionary<string,string> Executables{get;set;}public string PackageSha256{get;set;}}
    internal static bool VersionName(string value){return value!=null&&Regex.IsMatch(value,@"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z");}
    internal static bool Hex(string value){return value!=null&&Regex.IsMatch(value,@"\A[0-9a-fA-F]{64}\z");}
    internal static string Hash(string path){using(var hash=SHA256.Create())using(var stream=File.OpenRead(path))return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");}
    internal static void Require(bool yes,string message){if(!yes)throw new InvalidOperationException(message);}
    internal static bool Equal(string a,string b){return string.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    internal static string Canonical(string path){return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);}
    internal static string CanonicalInstallRoot(){return Canonical(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","GlassKit"));}
    internal static void RequireRoot(string candidate){Require(Equal(Canonical(candidate),CanonicalInstallRoot()),"Install location must be the fixed current-user Programs\\GlassKit directory.");}
    internal static void NoReparse(string path){
        string cursor=Path.GetFullPath(path);
        while(cursor!=null){
            // File.Exists/Directory.Exists may suppress access and dangling-link
            // errors. Check metadata directly without opening target content.
            try{Require((File.GetAttributes(cursor)&FileAttributes.ReparsePoint)==0,"Reparse point is not supported in installer-owned path.");}
            catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
            var parent=Path.GetDirectoryName(cursor);if(parent==null||Equal(parent,cursor))break;cursor=parent;
        }
    }
    static void CheckTree(string dir){
        var pending=new Stack<string>();pending.Push(dir);int items=0;
        while(pending.Count!=0){string current=pending.Pop();NoReparse(current);
            foreach(string item in Directory.EnumerateFileSystemEntries(current)){
                Require(++items<=4000,"Unexpected amount of files in installer-owned version.");
                var attrs=File.GetAttributes(item);Require((attrs&FileAttributes.ReparsePoint)==0,"Reparse entry in installer-owned version.");
                if((attrs&FileAttributes.Directory)!=0)pending.Push(item);
            }
        }
    }
    internal static Manifest ReadManifest(string directory){
        NoReparse(directory);string name=Path.GetFileName(directory);Require(VersionName(name),"Unexpected version folder.");
        string marker=Path.Combine(directory,Marker);NoReparse(marker);
        Require(File.Exists(marker)&&new FileInfo(marker).Length<=8192,"Version has no valid installer owner marker.");
        var manifest=new JavaScriptSerializer{MaxJsonLength=8192}.Deserialize<Manifest>(File.ReadAllText(marker));
        Require(manifest!=null&&manifest.Schema==1&&manifest.AppId==AppId&&manifest.Version==name&&Hex(manifest.PackageSha256)&&manifest.Executables!=null&&manifest.Executables.Count==ModuleIds.Length,"Unknown installation ownership marker.");
        foreach(string id in ModuleIds){string expected;
            Require(manifest.Executables.TryGetValue(id,out expected)&&Hex(expected),"Missing owned file identity.");
            string exe=Path.Combine(directory,id,"GlassKit."+id+".exe");NoReparse(exe);
            Require(File.Exists(exe)&&Equal(Hash(exe),expected),"An installer-owned executable is missing or changed. Refusing unsafe lifecycle operation.");
        }
        CheckTree(directory);return manifest;
    }
    internal static Dictionary<string,string> Load(string root){
        root=Canonical(root);NoReparse(root);
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string versions=Path.Combine(root,"versions"),helper=Path.Combine(root,"Installer");NoReparse(versions);NoReparse(helper);
        if(Directory.Exists(versions)){
            foreach(string dir in Directory.EnumerateDirectories(versions)){
                ReadManifest(dir);
                foreach(string id in ModuleIds)result.Add(Canonical(Path.Combine(dir,id,"GlassKit."+id+".exe")),id);
            }
            Require(!Directory.EnumerateFiles(versions).Any(),"Unexpected root file in versions directory.");
        }
        // Never install into an unrelated nonempty directory. A successful old
        // installer leaves a version marker; arbitrary portable copies do not.
        if(result.Count==0&&Directory.Exists(root)){
            Require(!Directory.EnumerateFileSystemEntries(root).Any(p=>!Equal(p,versions)||Directory.EnumerateFileSystemEntries(versions).Any()),"Nonempty unknown GlassKit install root.");
        }
        if(Directory.Exists(helper))CheckTree(helper);
        return result;
    }
    internal static string ModuleFor(Dictionary<string,string> owned,string path){string id;return path!=null&&owned.TryGetValue(Canonical(path),out id)?id:null;}
    internal static string Command(string id,string path){return "\""+path+"\""+(id=="Audio"?" --background":"");}
    internal static string StartupOwner(Dictionary<string,string> owned,string key,string command){
        if(command==null||!StartupNames.Contains(key,StringComparer.OrdinalIgnoreCase))return null;
        return owned.Keys.FirstOrDefault(p=>Equal("Glass"+owned[p],key)&&Equal(Command(owned[p],p),command));
    }
}
internal static class Protocol {
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint processId);
    internal static bool ServerMatches(uint server,int expected){return expected>0&&server==(uint)expected;}
    internal static bool ReplyMatches(IDictionary<string,object> reply,string id,int pid,string token){
        if(reply==null)return false;
        try{return (string)reply["Id"]==id&&Guid.Parse((string)reply["Token"])==Guid.Parse(token)&&Convert.ToInt32(reply["Protocol"])==1&&Convert.ToInt32(reply["Pid"])==pid&&
            (string)reply["State"]=="running"&&((IEnumerable)reply["Commands"]).Cast<object>().OfType<string>().Contains("stop",StringComparer.Ordinal);}
        catch(Exception){return false;}
    }
    static void Await(Task task,Stopwatch deadline){int remaining=2500-(int)deadline.ElapsedMilliseconds;
        if(remaining<=0||!task.Wait(remaining))throw new IOException("Module did not answer in time.");}
    static byte[] ReadExactly(Stream stream,int length,Stopwatch deadline){var buffer=new byte[length];int offset=0;
        while(offset<length){var task=stream.ReadAsync(buffer,offset,length-offset);Await(task,deadline);int got=task.Result;if(got==0)throw new EndOfStreamException();offset+=got;}return buffer;
    }
    internal static void Ask(string id,int pid,string command){
        using(var user=WindowsIdentity.GetCurrent())using(var own=Process.GetCurrentProcess())
            Exchange("GlassKit."+user.User.Value+"."+own.SessionId+"."+id+".Control.v1",id,pid,command);
    }
    internal static void Exchange(string name,string id,int pid,string command){
        using(var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
            pipe.Connect(500);uint server;
            // Verify exact OS peer before writing even the status request.
            Ownership.Require(GetNamedPipeServerProcessId(pipe.SafePipeHandle,out server)&&ServerMatches(server,pid),"Different module pipe server.");
            var deadline=Stopwatch.StartNew();var token=Guid.NewGuid().ToString();var json=new JavaScriptSerializer{MaxJsonLength=16384};
            var body=Encoding.UTF8.GetBytes(json.Serialize(new {Command=command,Link=(object)null,Protocol=1,Token=token}));
            var packet=BitConverter.GetBytes(body.Length).Concat(body).ToArray();Await(pipe.WriteAsync(packet,0,packet.Length),deadline);
            int length=BitConverter.ToInt32(ReadExactly(pipe,4,deadline),0);Ownership.Require(length>0&&length<=16384,"Invalid IPC framing.");
            var result=json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(ReadExactly(pipe,length,deadline)));
            Ownership.Require(ReplyMatches(result,id,pid,token),"Module reply identity did not match.");
        }
    }
}
internal static class RecoveryCheck {
    [StructLayout(LayoutKind.Sequential)]struct RECT{public int L,T,R,B;}
    [StructLayout(LayoutKind.Sequential)]struct APPBARDATA{public int Size;public IntPtr Window;public uint Callback,Edge;public RECT Bounds;public IntPtr State;}
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowW(string cls,string title);
    [DllImport("user32")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("shell32")]static extern UIntPtr SHAppBarMessage(uint message,ref APPBARDATA data);
    internal static string Snapshot(int session){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GlassKit","taskbar-"+session+".state");}
    internal static int Saved(string snapshot){Ownership.NoReparse(snapshot);if(!File.Exists(snapshot))return -1;int value;
        Ownership.Require(new FileInfo(snapshot).Length<=16,"Invalid taskbar recovery snapshot.");string text=File.ReadAllText(snapshot);
        Ownership.Require(new FileInfo(snapshot).Length<=16&&int.TryParse(text,out value)&&value>=0&&value<=3,"Invalid taskbar recovery snapshot.");return int.Parse(text);}
    internal static bool Restored(bool snapshotStillPresent,bool trayVisible,int saved,int state){return !snapshotStillPresent&&trayVisible&&state>=0&&(saved<0||(saved&1)==(state&1));}
    internal static bool Verify(string snapshot,int saved){
        var hwnd=FindWindowW("Shell_TrayWnd",null);var data=new APPBARDATA{Size=Marshal.SizeOf(typeof(APPBARDATA)),Window=hwnd};
        int state=hwnd==IntPtr.Zero?-1:unchecked((int)SHAppBarMessage(4,ref data).ToUInt64());
        return Restored(File.Exists(snapshot),hwnd!=IntPtr.Zero&&IsWindowVisible(hwnd),saved,state);
    }
}
internal static class RuntimeCheck {
    static bool Ten(string path,string required){return Directory.Exists(path)&&Directory.EnumerateDirectories(path).Any(p=>{
        Version v;return Version.TryParse(Path.GetFileName(p),out v)&&v.Major==10&&v.Minor==0&&File.Exists(Path.Combine(p,required));});}
    internal static bool VcVersionAccepted(int installed,string version,string minimum){
        Version real,required;return installed==1&&version!=null&&Version.TryParse(version.TrimStart('v','V'),out real)&&Version.TryParse(minimum,out required)&&real>=required;
    }
    internal static bool VcAvailable(string minimum){
        using(var lm=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=lm.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64")){
            if(key==null||!(key.GetValue("Installed") is int)||!VcVersionAccepted((int)key.GetValue("Installed"),key.GetValue("Version") as string,minimum))return false;
            foreach(string name in new[]{"vcruntime140.dll","vcruntime140_1.dll","msvcp140.dll"}){
                string path=Path.Combine(Environment.SystemDirectory,name);if(!File.Exists(path))return false;
                var f=FileVersionInfo.GetVersionInfo(path);var v=new Version(f.FileMajorPart,f.FileMinorPart,f.FileBuildPart,f.FilePrivatePart);
                if(!VcVersionAccepted(1,v.ToString(),minimum))return false;
            }return true;
        }
    }
    internal static bool Available(){
        var candidates=new List<string>();using(var lm=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))using(var key=lm.OpenSubKey(@"SOFTWARE\dotnet\Setup\InstalledVersions\x64")){
            if(key!=null&&key.GetValue("InstallLocation") is string)candidates.Add((string)key.GetValue("InstallLocation"));}
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"dotnet"));
        return candidates.Where(p=>!string.IsNullOrEmpty(p)&&Path.IsPathRooted(p)).Distinct(StringComparer.OrdinalIgnoreCase).Any(p=>
            File.Exists(Path.Combine(p,"dotnet.exe"))&&Ten(Path.Combine(p,"host","fxr"),"hostfxr.dll")&&
            Ten(Path.Combine(p,"shared","Microsoft.NETCore.App"),"coreclr.dll")&&Ten(Path.Combine(p,"shared","Microsoft.WindowsDesktop.App"),"PresentationFramework.dll"));
    }
}
internal sealed class Running:IDisposable {
    internal readonly Process Process;internal readonly string Id,Path;internal readonly bool Owned,Guard;
    internal Running(Process p,string id,string path,bool owned,bool guard){Process=p;Id=id;Path=path;Owned=owned;Guard=guard;}
    internal bool Alive(){try{return !Process.HasExited;}catch(InvalidOperationException){return false;}}
    internal bool Exact(){try{return Alive()&&Ownership.Equal(Process.MainModule.FileName,Path);}catch(Exception){return false;}}
    public void Dispose(){Process.Dispose();}
}
internal static class Lifecycle {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static List<Running> Discover(Dictionary<string,string> owned){
        var result=new List<Running>();using(var self=Process.GetCurrentProcess()){
            try{foreach(string id in Ownership.ModuleIds)foreach(var p in Process.GetProcessesByName("GlassKit."+id)){
                bool kept=false;try{
                    if(p.SessionId!=self.SessionId||p.HasExited)continue;
                    string path=p.MainModule.FileName;bool guard=false;
                    if(id=="Dock"){EventWaitHandle marker;if(EventWaitHandle.TryOpenExisting(@"Local\GlassKit.Guard."+p.Id,out marker)){guard=true;marker.Dispose();}}
                    result.Add(new Running(p,id,path,Ownership.ModuleFor(owned,path)==id,guard));kept=true;
                }catch(InvalidOperationException){if(!p.HasExited)throw;}
                finally{if(!kept)p.Dispose();}
            }}catch{foreach(var p in result)p.Dispose();throw;}
        }return result;
    }
    static void StopOne(Running row){
        if(!row.Alive())return;Ownership.Require(row.Exact(),"Owned process identity has changed.");
        if(row.Id=="Dock"||row.Id=="Audio")Protocol.Ask(row.Id,row.Process.Id,"stop");
        else Ownership.Require(row.Process.CloseMainWindow(),"Close the installed GlassKit module manually before retrying.");
        Ownership.Require(row.Process.WaitForExit(6500),"An installed GlassKit module did not close gracefully.");
    }
    internal static void StopOwned(Dictionary<string,string> owned){
        if(owned.Count==0)return;var all=Discover(owned);
        try{
            var active=all.Where(r=>r.Owned).ToArray();
            bool ownDock=active.Any(r=>r.Id=="Dock"),foreignDock=all.Any(r=>!r.Owned&&r.Id=="Dock");
            Ownership.Require(!(ownDock&&foreignDock),"Two Dock installations are running. Close them explicitly first.");
            // Validate every IPC endpoint before sending any stop request.
            foreach(string id in new[]{"Dock","Audio"}){
                var mains=active.Where(r=>r.Id==id&&!r.Guard).ToArray();
                Ownership.Require(mains.Length<=1,"Ambiguous module instances.");
                foreach(var p in mains){Ownership.Require(p.Exact(),"Module identity changed.");Protocol.Ask(id,p.Process.Id,"status");}
            }
            int session;using(var self=Process.GetCurrentProcess())session=self.SessionId;
            var snapshot=RecoveryCheck.Snapshot(session);int saved=ownDock?RecoveryCheck.Saved(snapshot):-1;
            // A stale shared recovery state with no identifiable external owner
            // is not safe to delete. Only existing Dock/guard may restore it.
            Ownership.Require(ownDock||foreignDock||!File.Exists(snapshot),"A previous Dock recovery has not completed.");
            foreach(string id in new[]{"Hub","ControlCenter","Clipboard","Look","Workspace","Drop","Dock","Audio"})
                foreach(var row in active.Where(r=>r.Id==id&&!r.Guard))StopOne(row);
            foreach(var guard in active.Where(r=>r.Guard))if(guard.Alive()){
                Ownership.Require(guard.Exact(),"Guard identity changed.");
                Ownership.Require(guard.Process.WaitForExit(8000),"Dock guard has not restored the Windows taskbar.");
            }
            if(ownDock){var elapsed=Stopwatch.StartNew();while(!RecoveryCheck.Verify(snapshot,saved)&&elapsed.ElapsedMilliseconds<5000)Thread.Sleep(100);
                Ownership.Require(RecoveryCheck.Verify(snapshot,saved),"Dock guard did not confirm taskbar restoration.");}
            var again=Discover(owned);try{Ownership.Require(!again.Any(r=>r.Owned&&r.Alive()),"An installed GlassKit module restarted. Disable its existing autostart and retry.");}
            finally{foreach(var row in again)row.Dispose();}
        }finally{foreach(var row in all)row.Dispose();}
    }
    internal static void Startup(Dictionary<string,string> owned,string newVersion){
        using(var key=Registry.CurrentUser.OpenSubKey(RunKey,true)){
            if(key==null)return;
            foreach(var name in Ownership.StartupNames){
                var value=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                var path=Ownership.StartupOwner(owned,name,value);if(path==null)continue;
                // Read again immediately; never change a value selected for an
                // unrelated portable/managed app or with modified arguments.
                if(!Ownership.Equal(value,key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string))continue;
                if(newVersion==null)key.DeleteValue(name,false);
                else{
                    string id=owned[path],target=Path.Combine(newVersion,id,"GlassKit."+id+".exe");
                    Ownership.Require(Ownership.ModuleFor(owned,target)==id,"New version not verified for autostart migration.");
                    if(!Ownership.Equal(path,target))key.SetValue(name,Ownership.Command(id,target),RegistryValueKind.String);
                }
            }
        }
    }
}
internal static class Program {
    static int Main(string[] args){
        if(args.Length==1&&args[0]=="--runtime")try{return RuntimeCheck.Available()?0:4;}catch{return 4;}
        if(args.Length==2&&args[0]=="--vc-runtime")try{return RuntimeCheck.VcAvailable(args[1])?0:4;}catch{return 4;}
        if(args.Length<2||args.Length>4)return 2;
        string mode=args[0],root;Dictionary<string,string> owned;
        try{root=Ownership.Canonical(args[1]);Ownership.RequireRoot(root);owned=Ownership.Load(root);}catch(Exception e){Console.Error.WriteLine(e.Message);return 3;}
        if(mode=="--prepare"){
            if(args.Length!=4||!Ownership.VersionName(args[2])||!Ownership.Hex(args[3]))return 2;
            try{if(!RuntimeCheck.Available())return 4;}catch{return 4;}
            try{var version=Path.Combine(root,"versions",args[2]);if(Directory.Exists(version))Ownership.Require(Ownership.Equal(Ownership.ReadManifest(version).PackageSha256,args[3]),"Different payload already uses this immutable version.");}
            catch(Exception e){Console.Error.WriteLine(e.Message);return 3;}
            try{Lifecycle.StopOwned(owned);return 0;}catch(Exception e){Console.Error.WriteLine(e.Message);return 5;}
        }
        if(mode=="--uninstall"&&args.Length==2){
            if(owned.Count==0)return 3;
            try{Lifecycle.StopOwned(owned);}catch(Exception e){Console.Error.WriteLine(e.Message);return 5;}
            try{Lifecycle.Startup(owned,null);return 0;}catch(Exception e){Console.Error.WriteLine(e.Message);return 7;}
        }
        if(mode=="--activate"&&args.Length==3&&Ownership.VersionName(args[2]))try{
            string version=Path.Combine(root,"versions",args[2]);Ownership.ReadManifest(version);Lifecycle.Startup(owned,version);return 0;
        }catch(Exception e){Console.Error.WriteLine(e.Message);return 7;}
        return 2;
    }
}
}
