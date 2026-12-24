using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GlassKit.Clipboard;
internal sealed class Clip{
    public string? Text; public byte[]? Pixels;public int Width,Height;
    public DateTime Time=DateTime.Now;public bool Pinned;
    public int Size=>Text is {} t?t.Length*2:Pixels?.Length??0;
    public string Kind=>Pixels!=null?"Изображение":Json() is not null?"JSON":Uri.TryCreate(Text,UriKind.Absolute,out var url)&&url.Scheme is "http" or "https"?"Ссылка":"Текст";
    public string Title=>Text is {} t?new string(t.Take(100).Select(c=>char.IsControl(c)?' ':c).ToArray()).Trim():$"Изображение · {Width} × {Height}";
    public BitmapSource Image(){var b=BitmapSource.Create(Width,Height,96,96,PixelFormats.Bgr32,null,Pixels!,Width*4);b.Freeze();return b;}
    public (string Name,string Value)[] Fields(){
        if(Json()==null)return [];
        using var doc=JsonDocument.Parse(Text!.TrimStart(),new JsonDocumentOptions{MaxDepth=20});
        if(doc.RootElement.ValueKind!=JsonValueKind.Object)return [];
        return doc.RootElement.EnumerateObject().Take(48).Select(p=>(p.Name,p.Value.ValueKind==JsonValueKind.String?p.Value.GetString()??"":p.Value.GetRawText())).ToArray();
    }
    bool tried;string? pretty;
    public string? Json(){
        if(tried)return pretty;tried=true;
        if(Text?.TrimStart() is not {Length:>0} t||t[0] is not ('[' or '{'))return null;
        try{using var j=JsonDocument.Parse(t,new JsonDocumentOptions{MaxDepth=20});var str=JsonSerializer.Serialize(j.RootElement,new JsonSerializerOptions{WriteIndented=true});if(str.Length<=131072)pretty=str;}catch(JsonException){}
        return pretty;
    }
}
internal sealed class History{
    public const int Limit=48, MaxBytes=16*1024*1024, MaxChars=65536;
    public readonly List<Clip> Items=[];
    public Clip? Add(Clip c){
        if(c.Size<=0||c.Size>MaxBytes||c.Text?.Length>MaxChars)return null;
        var old=Items.Find(x=>c.Text!=null?c.Text==x.Text:c.Width==x.Width&&c.Height==x.Height&&x.Pixels!=null&&c.Pixels!.AsSpan().SequenceEqual(x.Pixels));
        if(old!=null){Items.Remove(old);old.Time=c.Time;Items.Insert(0,old);return old;}
        var space=Items.Where(x=>x.Pinned).Sum(x=>x.Size);
        if(Items.Count(x=>x.Pinned)>=Limit||space+c.Size>MaxBytes)return null;
        while(Items.Count>=Limit||Items.Sum(x=>x.Size)+c.Size>MaxBytes)Items.RemoveAt(Items.FindLastIndex(x=>!x.Pinned));
        Items.Insert(0,c);return c;
    }
    public IEnumerable<Clip> Filter(string q,bool pins)=>Items.Where(x=>(!pins||x.Pinned)&&(q.Length==0||(x.Text??x.Title).Contains(q,StringComparison.CurrentCultureIgnoreCase)));
}
