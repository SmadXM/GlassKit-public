using System.Text;
using System.Text.Json;

namespace GlassKit.Dock.Search;

record Hit(string Source,string Title,string Hint,string Target,string Glyph,string Alias="",WindowInfo? Window=null,bool IsDirectory=false)
{
    public string Id=>Source+"|"+(Window?.Handle.ToString()??Target);
    public string? PathValue=>System.IO.Path.IsPathFullyQualified(Target)?Target:null;
    public string Value=>Source is "math" or "web"?Target:PathValue??Title;
    public bool Confirm=>Source=="actions"&&Target is "lock" or "restart" or "poweroff" or "signout" or "sleep";
    public string Verb=>Source switch{"windows"=>"Перейти","math"=>"Копировать","commands"=>"Запустить",_=>Confirm?"Подтвердить":"Открыть"};
}

sealed class Ranking
{
    record Usage(int Count,DateTimeOffset Last);
    static string FileName=>LauncherOptions.Log(SharedLook.Root);
    Dictionary<string,Usage> history=new();
    public void Load(bool enabled){
        history=new();
        if(enabled)try{history=JsonSerializer.Deserialize<Dictionary<string,Usage>>(File.ReadAllText(FileName))??new();}catch(Exception){}
    }
    public void Record(Hit hit){
        if(hit.Source is "commands" or "math" or "web" or "windows"||!LauncherOptions.Load(SharedLook.Root).History)return;
        try{
            Load(true);
            history[hit.Id]=new((history.GetValueOrDefault(hit.Id)?.Count??0)+1,DateTimeOffset.UtcNow);
            Directory.CreateDirectory(SharedLook.Root);
            var recent=history.OrderByDescending(x=>x.Value.Last).Take(120).ToDictionary();
            File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(recent));File.Move(FileName+".tmp",FileName,true);
        }catch(Exception){}
    }
    static string ConvertKeys(string q,string from,string to)=>new(q.Select(c=>{
        int index=from.IndexOf(c);return index>=0?to[index]:c;
    }).ToArray());
    const string Latin="qwertyuiop[]asdfghjkl;'zxcvbnm,.",Russian="йцукенгшщзхъфывапролджэячсмитьбю";
    static string Roman(string q){
        string[] letters=["a","b","v","g","d","e","zh","z","i","y","k","l","m","n","o","p","r","s","t","u","f","h","ts","ch","sh","sch","","y","","e","yu","ya"];
        var b=new StringBuilder();
        foreach(char c in q)b.Append(c is >= 'а' and <= 'я'?letters[c-'а']:c.ToString());
        return b.ToString();
    }
    static int Match(string text,string query){
        if(query.Length==0)return 0;
        if(text==query)return 1000;
        if(text.StartsWith(query,StringComparison.Ordinal))return 790;
        if(text.Contains(query,StringComparison.Ordinal))return 610;
        if(query.Length<2||query.Length>text.Length)return 0;
        int n=0;
        for(int i=0;i<text.Length;i++){
            if((i==0||!char.IsLetterOrDigit(text[i-1]))&&text[i]==query[n]&&++n==query.Length)return 720;
        }
        if(query.Length<4)return 0;
        n=0;
        foreach(char c in text)if(c==query[n]&&++n==query.Length)return 270;
        return 0;
    }
    internal Hit[] Sort(IEnumerable<Hit> hits,string term,int limit,CancellationToken cancel){
        string q=term.ToLowerInvariant();
        string[] variants=[ConvertKeys(q,Russian,Latin),ConvertKeys(q,Latin,Russian),Roman(q)];
        var alt=variants.Where(x=>x!=q&&x.Length>1).Distinct().ToArray();
        int Score(Hit h){
            cancel.ThrowIfCancellationRequested();
            if(h.Source is "math" or "web" or "commands")return 1500;
            string title=h.Title.ToLowerInvariant();
            int score=Match(title,q);
            foreach(string alias in h.Alias.ToLowerInvariant().Split('|',StringSplitOptions.RemoveEmptyEntries))
                score=Math.Max(score,Match(alias,q)-45);
            foreach(string other in alt)score=Math.Max(score,Match(title,other)-140);
            if(score<=0)return 0;
            if(history.GetValueOrDefault(h.Id) is {} u)
                score+=Math.Min(45,u.Count*4)+Math.Clamp(24-(int)(DateTimeOffset.UtcNow-u.Last).TotalDays,0,24);
            return score+(h.Source switch{"apps"=>90,"glass"=>65,"windows"=>55,"files"=>-90,_=>20});
        }
        return hits.DistinctBy(x=>x.Id,StringComparer.OrdinalIgnoreCase).Select(h=>(h,score:Score(h)))
            .Where(x=>x.score>0).OrderByDescending(x=>x.score).ThenBy(x=>x.h.Title.Length)
            .ThenBy(x=>x.h.Title).Take(limit).Select(x=>x.h).ToArray();
    }
}
