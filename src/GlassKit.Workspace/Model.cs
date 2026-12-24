using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlassKit.Workspace;

internal readonly record struct Box(int L,int T,int R,int B)
{
    [JsonIgnore] public int W=>R-L;
    [JsonIgnore] public int H=>B-T;
    [JsonIgnore] public bool Valid=>L is >=-200000 and <=200000&&T is >=-200000 and <=200000&&R is >=-200000 and <=200000&&B is >=-200000 and <=200000&&W is >0 and <=65536&&H is >0 and <=65536;
    public Box Offset(int x,int y)=>new(L+x,T+y,R+x,B+y);
    public bool Near(Box b,int px=4)=>Math.Abs(L-b.L)<=px&&Math.Abs(T-b.T)<=px&&Math.Abs(R-b.R)<=px&&Math.Abs(B-b.B)<=px;
}
internal sealed record Screen(string Device,Box Full,Box Work,bool Primary);
internal sealed record Layout(string Device,Box Work,Box Normal,int State,bool RestoreMax);
internal sealed record Entry(long Token,string App,Layout Layout);
internal sealed record Profile(string Name,Entry[] Windows);
internal sealed record ProfileFile(int Schema,Profile[] Profiles);
internal static class Geometry
{
    internal static Box Fit(Box box,Box work)
    {
        int w=Math.Clamp(box.W,1,work.W), h=Math.Clamp(box.H,1,work.H);
        int x=Math.Clamp(box.L,work.L,work.R-w),y=Math.Clamp(box.T,work.T,work.B-h);
        return new(x,y,x+w,y+h);
    }
    internal static Layout Target(Layout saved,IReadOnlyList<Screen> screens){
        if(!saved.Work.Valid||!saved.Normal.Valid||screens.Count==0)throw new InvalidDataException();
        var s=screens.FirstOrDefault(x=>string.Equals(x.Device,saved.Device,StringComparison.OrdinalIgnoreCase))??screens.FirstOrDefault(x=>x.Primary)??screens[0];
        var a=saved.Work;var b=s.Work;var n=saved.Normal;
        int Scale(long x,int to,int from)=>(int)Math.Clamp(Math.Round((double)x*to/from),-262144,262144);
        var rect=new Box(b.L+Scale(n.L-a.L,b.W,a.W),b.T+Scale(n.T-a.T,b.H,a.H),b.L+Scale(n.R-a.L,b.W,a.W),b.T+Scale(n.B-a.T,b.H,a.H));
        return new(s.Device,b,Fit(rect,b),saved.State,saved.RestoreMax&&saved.State==2);
    }
    internal static bool Matches(Layout a,Layout b)=>a.State==b.State&&a.RestoreMax==b.RestoreMax&&a.Device==b.Device&&a.Normal.Near(b.Normal);
}
internal sealed class Store(string path)
{
    public const int Limit=24;
    internal static bool LegalName(string? s)=>s is {Length:>0 and <=48}&&s.Trim()==s&&s.All(c=>!char.IsControl(c));
    static bool Valid(Profile p)=>p!=null&&LegalName(p.Name)&&p.Windows is {Length:>0 and <=Limit}&&p.Windows.All(e=>e is {Token:>0,App.Length:>0 and <=256,Layout:{} l}&&e.App.IndexOfAny(['\\','/','\0'])<0&&l.Device is {Length:>0 and <=80}&&l.Normal.Valid&&l.Work.Valid&&l.State is 1 or 2 or 3)&&p.Windows.Select(x=>x.Token).Distinct().Count()==p.Windows.Length;
    internal List<Profile> Read(){
        if(!File.Exists(path))return [];
        using var f=File.OpenRead(path);if(f.Length>512*1024)throw new InvalidDataException();
        var db=JsonSerializer.Deserialize<ProfileFile>(f)??throw new InvalidDataException();
        if(db.Schema!=1||db.Profiles is not {Length:<=32}||!db.Profiles.All(Valid)||db.Profiles.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=db.Profiles.Length)throw new InvalidDataException();
        return db.Profiles.ToList();
    }
    internal void Update(Action<List<Profile>> action){
        using var gate=new Mutex(false,@"Local\GlassKit.Workspace.Profiles.V1."+Environment.UserName.Replace('\\','_'));
        try{try{if(!gate.WaitOne(900))throw new IOException();}catch(AbandonedMutexException){}
            try{
                var all=Read();action(all);
                if(all.Count>32||!all.All(Valid))throw new InvalidDataException();
                string dir=Path.GetDirectoryName(Path.GetFullPath(path))!;
                Directory.CreateDirectory(dir);string tmp=Path.Combine(dir,"workspace-"+Guid.NewGuid().ToString("N")+".tmp");
                try{
                    using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))JsonSerializer.Serialize(s,new ProfileFile(1,all.ToArray()));
                    File.Move(tmp,path,true);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }finally{gate.ReleaseMutex();}
        }catch(UnauthorizedAccessException){throw new IOException("Недостаточно прав для настроек.");}
    }
}
