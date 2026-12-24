using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using GlassKitInstaller;
class LifecycleTests {
 static int failures, count;
 static void Check(bool yes,string label){ count++; Console.WriteLine((yes?"PASS ":"FAIL ")+label); if(!yes)failures++; }
 static bool Reject(Action test){try{test();return false;}catch(InvalidOperationException){return true;}catch(IOException){return true;}}
 static bool Exchange(bool wrongServer){
  string pipeName="GlassKit.InstallerFixture."+Guid.NewGuid().ToString("N");int own=Process.GetCurrentProcess().Id;
  using(var server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous)){
   bool received=false;
   var task=Task.Run(()=>{
    server.WaitForConnection();int first=server.ReadByte();if(first<0)return;
    received=true;var h=new byte[4];h[0]=(byte)first;for(int i=1;i<4;i++){int b=server.ReadByte();if(b<0)throw new EndOfStreamException();h[i]=(byte)b;}
    int length=BitConverter.ToInt32(h,0);var bytes=new byte[length];int offset=0;while(offset<length){int got=server.Read(bytes,offset,length-offset);if(got==0)throw new EndOfStreamException();offset+=got;}
    var json=new JavaScriptSerializer();var request=json.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes));
    var response=Encoding.UTF8.GetBytes(json.Serialize(new {Id="Dock",Pid=own,Protocol=1,State="running",Token=request["Token"],Commands=new[]{"stop"}}));
    server.Write(BitConverter.GetBytes(response.Length),0,4);server.Write(response,0,response.Length);server.Flush();
   });
   bool refused=false;try{Protocol.Exchange(pipeName,"Dock",wrongServer?own+1:own,"status");}catch(InvalidOperationException){refused=true;}
   if(!task.Wait(5000))return false;
   return wrongServer?refused&&!received:!refused&&received;
  }
 }
 static int Main(string[] args){
  var root=Path.Combine(Path.GetFullPath(args[0]),"owned");Directory.CreateDirectory(root);
  var version=Path.Combine(root,"versions","0.9.15");Directory.CreateDirectory(version);
  var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
  foreach(string id in Ownership.ModuleIds){string path=Path.Combine(version,id,"GlassKit."+id+".exe");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,"fixture "+id);hashes[id]=Ownership.Hash(path);}
  string marker=Path.Combine(version,Ownership.Marker);
  File.WriteAllText(marker,new JavaScriptSerializer().Serialize(new {Schema=1,AppId=Ownership.AppId,Version="0.9.15",PackageSha256=new string('A',64),Executables=hashes}));
  var owned=Ownership.Load(root);
  string dock=Path.Combine(version,"Dock","GlassKit.Dock.exe"),audio=Path.Combine(version,"Audio","GlassKit.Audio.exe");
  Check(owned.Count==8,"exact eight owned executable paths");
  Check(Ownership.ModuleFor(owned,dock)=="Dock","exact path accepted");
  Check(Ownership.ModuleFor(owned,dock.ToUpperInvariant())=="Dock","case-insensitive Windows path");
  Check(Ownership.ModuleFor(owned,Path.Combine(root+"-other","versions","0.9.15","Dock","GlassKit.Dock.exe"))==null,"sibling path rejected");
  Check(Ownership.ModuleFor(owned,Path.Combine(root,"Dock","GlassKit.Dock.exe"))==null,"not exact version path");
  Check(Ownership.StartupOwner(owned,"GlassAudio","\""+audio+"\" --background")==audio,"exact Audio autostart accepted");
  Check(Ownership.StartupOwner(owned,"GlassAudio","\""+audio+"\" --background --extra")==null,"modified Audio command rejected");
  Check(Ownership.StartupOwner(owned,"GlassDock","\""+dock+"\"")==dock,"exact Dock autostart accepted");
  Check(Ownership.StartupOwner(owned,"GlassHub","\""+dock+"\"")==null,"wrong module Run key rejected");
  Check(Ownership.StartupOwner(owned,"GlassDock","\""+dock+"\" --guard")==null,"guard is never autostart command");
  string token=Guid.NewGuid().ToString();
  Check(Protocol.ReplyMatches(new Dictionary<string,object>{{"Id","Dock"},{"Token",token},{"Protocol",1},{"Pid",42},{"State","running"},{"Commands",new[]{"stop"}}},"Dock",42,token),"matching IPC reply");
  Check(!Protocol.ReplyMatches(new Dictionary<string,object>{{"Id","Dock"},{"Token",Guid.NewGuid().ToString()},{"Protocol",1},{"Pid",42},{"State","running"},{"Commands",new[]{"stop"}}},"Dock",42,token),"wrong IPC token fails");
  Check(!Protocol.ReplyMatches(new Dictionary<string,object>{{"Id","Dock"},{"Token",token},{"Protocol",1},{"Pid",777},{"State","running"},{"Commands",new[]{"stop"}}},"Dock",42,token),"wrong IPC PID fails");
  Check(!Protocol.ServerMatches(41,42),"other pipe server PID fails before command");
  Check(Exchange(false),"real named pipe synthetic request/reply accepted");
  Check(Exchange(true),"real named pipe wrong OS peer receives no bytes");
  Check(!RecoveryCheck.Restored(true,true,1,1),"recovery snapshot still present fails");
  Check(!RecoveryCheck.Restored(false,false,1,1),"Explorer tray not visible fails");
  Check(!RecoveryCheck.Restored(false,true,1,0),"saved auto-hide flag mismatch fails");
  Check(RecoveryCheck.Restored(false,true,1,3),"snapshot removed, tray visible and saved auto-hide restored");
  Check(RuntimeCheck.VcVersionAccepted(1,"v14.52.37025.00","14.51.36256.0"),"x64 VC newer runtime accepted");
  Check(!RuntimeCheck.VcVersionAccepted(0,"v14.52.37025.00","14.51.36256.0"),"uninstalled x64 VC runtime rejected");
  Check(!RuntimeCheck.VcVersionAccepted(1,"v14.51.36255.0","14.51.36256.0"),"older exact toolset rejected");
  Check(!RuntimeCheck.VcVersionAccepted(1,"bogus","14.51.36256.0"),"unparseable VC version rejected");
  File.AppendAllText(dock,"changed");Check(Reject(()=>Ownership.Load(root)),"modified executable cannot establish ownership");
  Console.WriteLine("RESULT "+(count-failures)+"/"+count);return failures==0?0:1;
 }
}
