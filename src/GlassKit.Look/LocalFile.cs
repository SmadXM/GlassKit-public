using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GlassKit.Look;

// Accept ordinary local files only. Pin all ancestors against rename while native media APIs
// may reopen the path. Do not follow reparse points, hydrate placeholders, or open ADS/devices.
internal sealed class LocalFile : IDisposable
{
    readonly List<SafeFileHandle> dirs=[];
    public FileStream Stream {get; private set;}=null!;
    public string Name { get; private set; }="";
    [StructLayout(LayoutKind.Sequential)] struct Info
    { public uint Attr; public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written; public uint Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo; }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint disposition,uint flags,nint template);
    [DllImport("kernel32",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle h,out Info info);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern uint GetDriveTypeW(string path);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder path,uint size,uint flags);
    const uint UnsafeAttrs=0x40|0x400|0x1000|0x40000|0x400000; // DEVICE, REPARSE, OFFLINE, RECALL_ON_OPEN/DATA_ACCESS
    internal static string Normal(string input)
    {
        if(input.Length is <4 or >1024 || !char.IsAsciiLetter(input[0]) || input[1]!=':' || input[2]!='\\'
            || input[3..].IndexOfAny(Path.GetInvalidPathChars())>=0 || input[3..].IndexOfAny([':', '/', '*','?','<','>','"','|'])>=0)throw new NotSupportedException();
        foreach(string part in input[3..].Split('\\')){
            if(part.Length==0 || part.EndsWith('.') || part.EndsWith(' ') ||
                Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])\s*(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                throw new NotSupportedException();
        }
        return Path.GetFullPath(input);
    }
    static SafeFileHandle OpenPart(string name,bool directory)
    {
        var h=CreateFileW(name,directory?0x80u:0x80000000u,directory?3u:1u,0,3,
            0x00200000u|0x00100000u|(directory?0x02000000u:0u),0); // OPEN_REPARSE_POINT, OPEN_NO_RECALL
        if(h.IsInvalid){h.Dispose();throw new IOException();}
        if(!GetFileInformationByHandle(h,out var s) || (s.Attr&UnsafeAttrs)!=0 || ((s.Attr&16)!=0)!=directory){h.Dispose();throw new NotSupportedException();}
        return h;
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateDirectoryW(string name,nint attributes);
    // Headless fixture generator only: walk root-first and hold parents until the run ends.
    internal static LocalFile NewReviewRoot(string input)
    {
        string path=Normal(input),root=path[..3];
        if(GetDriveTypeW(root) is not (2 or 3))throw new NotSupportedException();
        var result=new LocalFile{Name=path};
        try{
            result.dirs.Add(OpenPart(root,true));
            string parent=root;var parts=path[3..].Split('\\');
            for(int i=0;i<parts.Length;i++){
                parent=Path.Combine(parent,parts[i]);
                if(!CreateDirectoryW(parent,0) && (Marshal.GetLastWin32Error()!=183||i==parts.Length-1))throw new IOException();
                result.dirs.Add(OpenPart(parent,true));
            }
            return result;
        }catch{result.Dispose();throw;}
    }
    public static LocalFile Open(string input)
    {
        var path=Normal(input); var root=path[..3];
        if(GetDriveTypeW(root) is not (2 or 3))throw new NotSupportedException();
        var result=new LocalFile{Name=path};
        try{
            result.dirs.Add(OpenPart(root,true));
            var parts=path[3..].Split('\\');string parent=root;
            foreach(string part in parts[..^1]){
                parent=Path.Combine(parent,part); result.dirs.Add(OpenPart(parent,true));
            }
            var h=OpenPart(path,false);
            try{
                var resolved=new StringBuilder(2048);
                uint n=GetFinalPathNameByHandleW(h,resolved,(uint)resolved.Capacity,0);
                if(n==0||n>=resolved.Capacity||!string.Equals(@"\\?\"+path,resolved.ToString(),StringComparison.OrdinalIgnoreCase))throw new NotSupportedException();
                result.Stream=new FileStream(h,FileAccess.Read);
            }catch{h.Dispose();throw;}
            return result;
        }catch{result.Dispose();throw;}
    }
    public void Dispose(){Stream?.Dispose();for(int i=dirs.Count-1;i>=0;i--)dirs[i].Dispose();}
}
