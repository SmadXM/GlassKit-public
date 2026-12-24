using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.Streams;

namespace GlassKit.Look;
internal sealed record Result(string Kind,string Note="",string? Text=null,BitmapSource? Image=null,int Pages=0,int Page=0);
internal static class Preview
{
    internal const int TextLimit=64*1024;
    static readonly HashSet<string> TextExt=new(".txt .md .cs .cpp .cc .c .h .hpp .py .rs .go .java .kt .swift .js .jsx .ts .tsx .json .xml .yaml .yml .toml .ini .cfg .sql .css .html .htm .csv .log .sln .csproj .xaml .sh .ps1 .bat .cmd".Split(' '),StringComparer.OrdinalIgnoreCase);
    public static Task<Result> Load(string path,int page=0,CancellationToken cancel=default)=>Task.Run(async()=>{
        try{
            cancel.ThrowIfCancellationRequested();
            string name=LocalFile.Normal(path), ext=Path.GetExtension(name).ToLowerInvariant();
            if(!TextExt.Contains(ext)&&ext is not (".png" or ".jpg" or ".jpeg" or ".pdf" or ".mp4"))return new Result("fallback","Для этого типа файла быстрый просмотр недоступен.");
            using var f=LocalFile.Open(name);var s=f.Stream;long len=s.Length;
            if(TextExt.Contains(ext))return ReadText(s);
            if(len<8)return new Result("fallback","Файл пуст или повреждён.");
            if(len>(ext==".mp4"?512L:48L)*1024*1024)return new Result("fallback","Файл превышает лимит быстрого просмотра.");
            byte[] sig=new byte[8];s.ReadExactly(sig);s.Position=0;
            if(ext is ".png" or ".jpg" or ".jpeg"){
                bool png=ext==".png";
                if(png?!sig.AsSpan().SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}):sig[0]!=255||sig[1]!=216||sig[2]!=255)throw new InvalidDataException();
                // Explicit stock decoders and pixel budget before materializing a raster.
                BitmapDecoder d=png?new PngBitmapDecoder(s,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand):
                    new JpegBitmapDecoder(s,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
                int w=d.Frames[0].PixelWidth,h=d.Frames[0].PixelHeight;
                if(w<=0||h<=0||Math.Max(w,h)>16384||(long)w*h>16000000)return new Result("fallback","Изображение слишком велико для быстрого просмотра.");
                s.Position=0;var img=new BitmapImage();img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;
                img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;img.DecodePixelWidth=Math.Min(w,1440);img.StreamSource=s;img.EndInit();img.Freeze();
                return new Result("image",$"{w} × {h}  ·  {(png?"PNG":"JPEG")}",Image:img);
            }
            if(ext==".pdf"){
                if(!sig.AsSpan(0,5).SequenceEqual("%PDF-"u8))throw new InvalidDataException();
                using var input=s.AsRandomAccessStream();
                var doc=await PdfDocument.LoadFromStreamAsync(input).AsTask(cancel);
                if(doc.PageCount==0)throw new InvalidDataException();
                uint number=(uint)Math.Clamp((long)page,0L,(long)doc.PageCount-1);
                using var p=doc.GetPage(number);using var output=new InMemoryRandomAccessStream();
                double w=p.Size.Width,h=p.Size.Height;if(!double.IsFinite(w+h)||w<=0||h<=0)throw new InvalidDataException();
                double scale=Math.Min(1440/w,1440/h);
                await p.RenderToStreamAsync(output,new PdfPageRenderOptions{DestinationWidth=(uint)Math.Clamp(w*scale,1,1440),DestinationHeight=(uint)Math.Clamp(h*scale,1,1440)}).AsTask(cancel);
                output.Seek(0);using var raw=output.AsStreamForRead();return new Result("pdf",$"Страница {number+1} из {doc.PageCount}",Image:Bitmap(raw),Pages:checked((int)doc.PageCount),Page:(int)number);
            }
            if(!Mp4.IsLocalMovie(s))return new Result("fallback","Просмотр доступен только для самодостаточного MP4.");
            var file=await StorageFile.GetFileFromPathAsync(name).AsTask(cancel);
            var clip=await MediaClip.CreateFromFileAsync(file).AsTask(cancel);
            if(clip.OriginalDuration<=TimeSpan.Zero)throw new InvalidDataException();
            var props=clip.GetVideoEncodingProperties();if(props.Width==0||props.Height==0||
                Math.Max(props.Width,props.Height)>8192||(ulong)props.Width*props.Height>34000000)throw new InvalidDataException();
            var composition=new MediaComposition();composition.Clips.Add(clip);
            try{
                int width=(int)Math.Min(960d,Math.Min(props.Width,960d*props.Width/props.Height));
                var t=TimeSpan.FromSeconds(Math.Min(1,clip.OriginalDuration.TotalSeconds/2));
                using var poster=await composition.GetThumbnailAsync(t,Math.Max(width,1),0,VideoFramePrecision.NearestKeyFrame).AsTask(cancel);
                using var raw=poster.AsStreamForRead();
                return new Result("video",$"Кадр из видео  ·  {clip.OriginalDuration:hh\\:mm\\:ss}  ·  {props.Width} × {props.Height}",Image:Bitmap(raw));
            }finally{composition.Clips.Clear();}
        }catch(OperationCanceledException){throw;}
        catch(Exception e) when(e is not OutOfMemoryException){
            return new Result("fallback",e is NotSupportedException?"Только обычные локальные файлы. Ссылки, сетевые и облачные файлы не загружаются.":"Не удалось прочитать файл. Он может быть недоступен, повреждён, защищён или требовать другого кодека.");
        }
    },cancel);
    static BitmapSource Bitmap(Stream s){
        var b=new BitmapImage();b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;b.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;b.StreamSource=s;b.EndInit();b.Freeze();return b;
    }
    static Result ReadText(FileStream s){
        byte[] bytes=new byte[(int)Math.Min(s.Length,TextLimit)];s.ReadExactly(bytes);
        bool more=s.Length>bytes.Length;int skip=0;Encoding enc=new UTF8Encoding(false,true);
        if(bytes.AsSpan().StartsWith(new byte[]{255,254})){enc=new System.Text.UnicodeEncoding(false,false,true);skip=2;}
        else if(bytes.AsSpan().StartsWith(new byte[]{254,255})){enc=new System.Text.UnicodeEncoding(true,false,true);skip=2;}
        else if(bytes.AsSpan().StartsWith(new byte[]{239,187,191})){skip=3;}
        var chars=new char[enc.GetMaxCharCount(bytes.Length)];var dec=enc.GetDecoder();
        int n=dec.GetChars(bytes,skip,bytes.Length-skip,chars,0,flush:!more);
        for(int i=0;i<n;i++)if(char.IsControl(chars[i])&&chars[i] is not ('\t' or '\r' or '\n' or '\f'))throw new InvalidDataException();
        return new Result("text",(more?"Первые 64 КиБ":"Только чтение")+"  ·  "+enc.WebName,new string(chars,0,n));
    }
}

// Parse only box framing and data-reference tables. Avoid handing playlists, external references,
// fragmented/QuickTime reference movies or arbitrary renamed content to the media framework.
internal static class Mp4
{
    internal static bool IsLocalMovie(Stream stream)
    {
        stream.Position=0;int boxes=0,tracks=0,localTracks=0;bool brand=false,movie=false,data=false;
        void Walk(long end,int level){
            bool hasDref=false;int children=0;
            Span<byte> head=stackalloc byte[16];
            while(stream.Position<end){
                long begin=stream.Position;if(end-begin<8||++boxes>12000)throw new InvalidDataException();
                stream.ReadExactly(head[..8]);long size=BinaryPrimitives.ReadUInt32BigEndian(head);
                string type=Encoding.ASCII.GetString(head.Slice(4,4));int header=8;
                if(size==1){stream.ReadExactly(head[..8]);size=checked((long)BinaryPrimitives.ReadUInt64BigEndian(head));header=16;}
                if(size==0)size=end-begin;
                if(size<header||size>end-begin)throw new InvalidDataException();long next=begin+size;
                if(type is "moof" or "cmov" or "rmra" or "rdrf")throw new InvalidDataException();
                if(level==0&&type=="ftyp"&&size>=header+8)brand=true;
                if(level==0&&type=="mdat"&&size>header)data=true;
                if((level,type) is (0,"moov") or (1,"trak") or (2,"mdia") or (3,"minf") or (4,"dinf")){
                    if(level==0){if(movie)throw new InvalidDataException();movie=true;}if(level==1)tracks++;children++;Walk(next,level+1);
                }
                if(level==5&&type=="dref"){
                    if(hasDref||next-stream.Position<8)throw new InvalidDataException();hasDref=true;
                    stream.ReadExactly(head[..8]);uint count=BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
                    if(count is 0 or >128)throw new InvalidDataException();
                    for(int i=0;i<count;i++){
                        if(next-stream.Position<12)throw new InvalidDataException();stream.ReadExactly(head[..12]);
                        if(BinaryPrimitives.ReadUInt32BigEndian(head)!=12||!head.Slice(4,4).SequenceEqual("url "u8)||BinaryPrimitives.ReadUInt32BigEndian(head[8..])!=1)throw new InvalidDataException();
                    }
                    if(stream.Position!=next)throw new InvalidDataException();localTracks++;
                }
                stream.Position=next;
            }
            if((level is >=2 and <=4 && children!=1)||(level==5&&!hasDref))throw new InvalidDataException();
        }
        try{Walk(stream.Length,0);return brand&&movie&&data&&tracks>0&&localTracks==tracks;}catch(Exception e) when(e is IOException or OverflowException or InvalidDataException){return false;}
    }
}
