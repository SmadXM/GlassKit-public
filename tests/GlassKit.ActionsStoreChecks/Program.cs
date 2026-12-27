using GlassKit.Core;
using System.Text;

// Private unique evidence directory only. Never read or test production settings.
if(args.Length!=1)throw new ArgumentException("Supply fresh private fixture directory");
var allowed=Path.GetFullPath(Path.Combine(Environment.CurrentDirectory,"artifacts","actions-store-fixture"))+Path.DirectorySeparatorChar;
var fixture=Path.GetFullPath(args[0]);
if(!fixture.StartsWith(allowed,StringComparison.OrdinalIgnoreCase)||Path.GetDirectoryName(fixture)!=allowed.TrimEnd(Path.DirectorySeparatorChar)||
   File.Exists(fixture)||Directory.Exists(fixture)||!Path.GetFileName(fixture).StartsWith("review-",StringComparison.Ordinal))
    throw new ArgumentException("Fresh review directory under private fixture root required");
for(DirectoryInfo? ancestor=new(Path.GetDirectoryName(fixture)!);ancestor!=null;ancestor=ancestor.Parent)
    if(ancestor.Exists&&(ancestor.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)
        throw new IOException("Fixture path crosses unsupported directory");
Directory.CreateDirectory(fixture);
int count=0;
void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);Console.WriteLine("PASS "+name);count++;}
void Reject(Action act,string name){
    bool failed=false;
    try{act();}catch(Exception e) when(e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException){failed=true;}
    Check(failed,name);
}
string Case(string name){string path=Path.Combine(fixture,name);Directory.CreateDirectory(path);return path;}
string Data(string path)=>Path.Combine(path,RecipeStore.DataFileName);
string Lock(string path)=>Path.Combine(path,RecipeStore.LockFileName);
ActionRecipe R(string name,RecipeKind kind=RecipeKind.OpenDrop)=>new(name,[new(kind,RecipeFailure.Abort)]);
bool Exact(string file,byte[] old)=>File.ReadAllBytes(file).AsSpan().SequenceEqual(old);

string root=Case("edits");
var unrelated=Path.Combine(root,"other.json");File.WriteAllText(unrelated,"unrelated");
long now=100;var store=new RecipeStore(root,()=>now);
var empty=store.Read();
Check(empty.Recipes.Count==0&&empty.Revision=="missing"&&!File.Exists(Data(root))&&!File.Exists(Lock(root)),"missing is read-only empty snapshot, no lock/data");
var p=store.PreviewCreate(empty,R("Работа"));
Check(p.Operation==RecipeEditOperation.Create&&p.Before.Recipes.Count==0&&p.After.Count==1&&!File.Exists(Data(root))&&!File.Exists(Lock(root)),"create preview shows exact before/after without writes");
Check(store.Confirm(p,false).Status==RecipeEditStatus.Cancelled&&!File.Exists(Data(root))&&!File.Exists(Lock(root)),"decline never writes data/lock");
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent,"declined preview consumed");
p=store.PreviewCreate(empty,R("Работа"));store.Dismiss(p);
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent&&!File.Exists(Data(root)),"dismissed edit preview cannot write");
p=store.PreviewCreate(empty,R("Работа"));now--;
Check(store.Confirm(p,true).Status==RecipeEditStatus.Expired&&!File.Exists(Data(root)),"backward monotonic time refuses edit");now++;
p=store.PreviewCreate(empty,R("Работа"));now+=30001;
Check(store.Confirm(p,true).Status==RecipeEditStatus.Expired&&!File.Exists(Data(root))&&!File.Exists(Lock(root)),"expired preview never writes");
p=store.PreviewCreate(empty,R("Работа"));var newer=store.PreviewCreate(empty,R("Работа"));
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent&&!File.Exists(Data(root)),"superseded preview cannot write");
var other=new RecipeStore(root,()=>now);
Check(other.Confirm(newer,true).Status==RecipeEditStatus.NotCurrent&&!File.Exists(Data(root)),"other store cannot confirm a foreign preview");
Check(store.Confirm(newer,true).Status==RecipeEditStatus.Committed&&File.Exists(Data(root)),"explicit create publishes one file");
var first=File.ReadAllBytes(Data(root));var snap=store.Read();
Check(snap.Revision.StartsWith("sha256:",StringComparison.Ordinal)&&snap.Recipes.Single().Name=="Работа"&&other.Read().Revision==snap.Revision,"independent store reads saved ordered exact revision");
Check(File.ReadAllText(unrelated)=="unrelated","unrelated neighboring settings unchanged");
Reject(()=>store.PreviewCreate(snap,R("работа")),"case-folded duplicate create denied");
Reject(()=>store.PreviewSave(snap,"работа",R("работа")),"wrong exact name cannot silently target an existing recipe");
Reject(()=>store.PreviewSave(snap,"Работа",R("Смена")),"save cannot silently rename");
p=store.PreviewSave(snap,"Работа",R("Работа"));
Check(store.Confirm(p,true).Status==RecipeEditStatus.Unchanged&&Exact(Data(root),first),"identical bytes no rewrite");
p=store.PreviewSave(snap,"Работа",R("Работа",RecipeKind.OpenWorkspace));
Check(p.Before.Recipes[0].Steps[0].Kind==RecipeKind.OpenDrop&&p.After[0].Steps[0].Kind==RecipeKind.OpenWorkspace&&Exact(Data(root),first),"save preview does not publish");
Check(store.Confirm(p,true).Status==RecipeEditStatus.Committed&&store.Read().Recipes[0].Steps[0].Kind==RecipeKind.OpenWorkspace,"explicit save replaces only selected recipe");
snap=store.Read();p=store.PreviewCreate(snap,R("Монтаж",RecipeKind.OpenHub));
Check(store.Confirm(p,true).Status==RecipeEditStatus.Committed,"second recipe saved");
snap=store.Read();Reject(()=>store.PreviewRename(snap,"Работа","монтаж"),"rename duplicate refused");
p=store.PreviewRename(snap,"Работа","РАБОТА");
Check(store.Confirm(p,true).Status==RecipeEditStatus.Committed&&store.Read().Recipes.Select(x=>x.Name).SequenceEqual(new[]{"РАБОТА","Монтаж"}),"case-only rename keeps order and steps");
snap=store.Read();p=store.PreviewDelete(snap,"Монтаж");
var original=File.ReadAllBytes(Data(root));
Check(store.Confirm(p,false).Status==RecipeEditStatus.Cancelled&&Exact(Data(root),original),"delete preview can be declined without edits");
Check(store.Confirm(store.PreviewDelete(snap,"Монтаж"),true).Status==RecipeEditStatus.Committed&&store.Read().Recipes.Count==1,"explicit delete removes only chosen record");
snap=store.Read();
Check(store.Confirm(store.PreviewDelete(snap,"РАБОТА"),true).Status==RecipeEditStatus.Committed&&File.Exists(Data(root))&&store.Read().Recipes.Count==0&&RecipeJson.Read(File.ReadAllBytes(Data(root))).Count==0,"last deletion publishes valid empty v1");

root=Case("conflict");store=new(root,()=>now);other=new(root,()=>now);
empty=store.Read();p=store.PreviewCreate(empty,R("A"));var competing=other.PreviewCreate(other.Read(),R("B"));
Check(other.Confirm(competing,true).Status==RecipeEditStatus.Committed,"independent writer publishes first");
var changed=File.ReadAllBytes(Data(root));
Check(store.Confirm(p,true).Status==RecipeEditStatus.Conflict&&Exact(Data(root),changed)&&store.Read().Recipes[0].Name=="B","stale writer cannot overwrite prior writer");
snap=store.Read();p=store.PreviewSave(snap,"B",R("B",RecipeKind.OpenHub));
using(var held=new FileStream(Lock(root),FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
    Check(store.Confirm(p,true).Status==RecipeEditStatus.Unavailable&&Exact(Data(root),changed),"writer lock busy returns unavailable without changing data");
}
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent,"failed edit not automatically retried");
p=store.PreviewCreate(snap,R("C"));
var external=RecipeJson.Write([R("external")]);File.WriteAllBytes(Data(root),external);
Check(store.Confirm(p,true).Status==RecipeEditStatus.Conflict&&Exact(Data(root),external),"external exact-byte revision change refused");
snap=store.Read();p=store.PreviewCreate(snap,R("D"));
var whitespace=external.Concat(new byte[]{32,10}).ToArray();File.WriteAllBytes(Data(root),whitespace);
Check(store.Confirm(p,true).Status==RecipeEditStatus.Conflict&&Exact(Data(root),whitespace),"raw revision detects even semantically identical external formatting changes");
snap=store.Read();p=store.PreviewCreate(snap,R("C"));
var bad=Encoding.UTF8.GetBytes("""{"version":2,"recipes":[]}""");File.WriteAllBytes(Data(root),bad);
Check(store.Confirm(p,true).Status==RecipeEditStatus.Unavailable&&Exact(Data(root),bad),"malformed or unsupported successor during edit is never overwritten");
Reject(()=>store.Read(),"unknown version not read as empty");
foreach(var data in new[]{
    Encoding.UTF8.GetBytes("malformed"),new byte[32769],Array.Empty<byte>(),
    Encoding.UTF8.GetBytes("""{"version":1,"recipes":[{"name":"bad","steps":[{"kind":"shell","failure":"abort"}]}]}""")}){
    File.WriteAllBytes(Data(root),data);
    Reject(()=>store.Read(),"invalid/oversized/non-allowlisted store refused");
    Check(Exact(Data(root),data),"invalid store raw bytes preserved");
}

root=Case("limits");store=new(root,()=>now);
File.WriteAllBytes(Data(root),RecipeJson.Write(Enumerable.Range(0,16).Select(i=>R("Item "+i))));
snap=store.Read();
Reject(()=>store.PreviewCreate(snap,R("Excess")),"17th recipe exceeds strict limit");
Check(store.Read().Recipes.Count==16,"bounded library unaffected");
var deep=Path.Combine(root,"missing");Reject(()=>new RecipeStore(deep).Read(),"missing trusted root not created by read");
Check(!Directory.Exists(deep),"missing root untouched");
Reject(()=>new RecipeStore("relative"),"relative root rejected");
Reject(()=>new RecipeStore(@"\\unverified.invalid\settings"),"UNC rejected at construction without touching network");
Reject(()=>new RecipeStore(root+":ads"),"alternate data stream root refused");
Reject(()=>new RecipeStore(Path.GetPathRoot(root)!),"volume root rejected before read");
Reject(()=>new RecipeStore(root+@"\..\other"),"raw parent traversal rejected before normalization");
Reject(()=>new RecipeStore(root+@"\.\other"),"raw dot component rejected");
Reject(()=>new RecipeStore(root+@"\.. "), "trailing-space traversal alias refused");
Reject(()=>new RecipeStore(root+@"\folder."),"trailing-dot folder alias rejected");
Reject(()=>new RecipeStore(root+@"\folder "),"trailing-space folder alias rejected");
Reject(()=>new RecipeStore(root+@"\CON.txt"),"reserved device with extension rejected");
Reject(()=>new RecipeStore(root+@"\con .txt"),"reserved device with trailing stem space rejected");
Reject(()=>new RecipeStore(root+@"\LPT¹"),"reserved superscript device alias rejected");
Reject(()=>new RecipeStore(root+@"\\nested"),"empty component alias refused");
var blocked=Case("directory-target");Directory.CreateDirectory(Data(blocked));
Reject(()=>new RecipeStore(blocked).Read(),"data directory not interpreted as missing");
Check(Directory.Exists(Data(blocked)),"nonregular target preserved");

root=Case("temp-collision");var nonce=Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
store=new RecipeStore(root,()=>now,()=>nonce);
string temp=Data(root)+"."+nonce.ToString("N")+".tmp";
File.WriteAllText(temp,"other writer evidence");p=store.PreviewCreate(store.Read(),R("No overwrite"));
Check(store.Confirm(p,true).Status==RecipeEditStatus.Unavailable&&!File.Exists(Data(root))&&File.ReadAllText(temp)=="other writer evidence","foreign temp collision neither overwritten nor deleted");

root=Case("post-publish-mismatch");int published=0;
var replacement=RecipeJson.Write([R("external after publish")]);
store=new RecipeStore(root,()=>now,Guid.NewGuid,()=>{
    published++;File.WriteAllBytes(Data(root),replacement);
});
p=store.PreviewCreate(store.Read(),R("Wanted"));
var uncertain=store.Confirm(p,true);
Check(uncertain.Status==RecipeEditStatus.Unavailable&&uncertain.Snapshot==null&&published==1&&Exact(Data(root),replacement),"post-move external revision mismatch never claims committed, preserves observed bytes");
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent&&published==1,"uncertain post-move result never auto-retries");

root=Case("post-publish-read-error");published=0;
store=new RecipeStore(root,()=>now,Guid.NewGuid,()=>{published++;throw new IOException("fixture readback unavailable");});
p=store.PreviewCreate(store.Read(),R("May have committed"));uncertain=store.Confirm(p,true);
Check(uncertain.Status==RecipeEditStatus.Unavailable&&uncertain.Snapshot==null&&published==1&&RecipeJson.Read(File.ReadAllBytes(Data(root))).Single().Name=="May have committed","post-publish verification failure reports uncertain even if move succeeded");
Check(store.Confirm(p,true).Status==RecipeEditStatus.NotCurrent&&published==1,"failed readback cannot trigger repeat save");

root=Case("catalogue");store=new(root,()=>now);
File.WriteAllBytes(Data(root),RecipeJson.Write([R("One"),R("C:\\Not a path",RecipeKind.OpenWorkspace)]));
snap=store.Read();var refs=SavedRecipeCatalog.List(snap);
Check(refs.Count==2&&refs[1].Name=="C:\\Not a path"&&SavedRecipeCatalog.Resolve(snap,refs[1])?.Steps[0].Kind==RecipeKind.OpenWorkspace,"catalogue reference is typed data, path-looking name only a display label");
Check(SavedRecipeCatalog.Resolve(snap,refs[0] with{Name="one"})==null&&SavedRecipeCatalog.Resolve(snap,refs[0] with{Fingerprint="forged"})==null,"case-mismatched or forged reference denied");
Check(store.Confirm(store.PreviewRename(snap,"One","Two"),true).Status==RecipeEditStatus.Committed,"rename for search invalidation");
Check(SavedRecipeCatalog.Resolve(store.Read(),refs[1])==null,"even unrelated revision change invalidates prior search result");
Check(SavedRecipeCatalog.Resolve(store.Read(),SavedRecipeCatalog.List(store.Read())[1])?.Name=="C:\\Not a path","fresh exact catalogue selection resolves recipe only");
Check(Directory.GetFiles(root).All(f=>!f.EndsWith(".tmp",StringComparison.OrdinalIgnoreCase)),"successful commits leave no temporary files");
Console.WriteLine($"PASS total {count}; no Launcher, process, real settings or user data touched.");
