using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace GlassKit.Core;

// Short-lived Windows-only lease during an explicitly accepted known module
// dispatch. Sharing modes prevent ordinary writes/delete/rename while held.
// This is not a publisher signature, kernel image-launch guarantee or defense
// against a privileged process, alternate DLL, or every filesystem race.
internal sealed class PinnedRecipeFile : IDisposable{
    const uint ReadAttributes=0x80,ShareRead=1,ShareWrite=2,OpenExisting=3,BackupSemantics=0x02000000,OpenReparsePoint=0x00200000;
    const FileAttributes Blocked=FileAttributes.ReparsePoint|FileAttributes.Offline;
    const long MaxBytes=64*1024*1024;
    [StructLayout(LayoutKind.Sequential)] struct FileTime{public uint Low,High;}
    [StructLayout(LayoutKind.Sequential)] struct HandleInfo{
        public uint Attributes;public FileTime Creation,Access,Write;public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,nint security,uint disposition,uint flags,nint template);
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)] static extern bool GetFileInformationByHandle(SafeFileHandle h,out HandleInfo info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle h,StringBuilder path,uint capacity,uint flags);

    sealed record DirectoryLease(string Path,SafeFileHandle Handle);
    readonly List<DirectoryLease> dirs;
    readonly FileStream stream;
    readonly HandleInfo fileInfo;
    bool disposed;
    internal string PathName{get;}
    internal string Proof{get;}

    PinnedRecipeFile(string path,List<DirectoryLease> dirs,FileStream file,HandleInfo info,string proof){
        PathName=path;this.dirs=dirs;stream=file;fileInfo=info;Proof=proof;
    }
    static string? Local(string? value){
        // Reject foreign/device/UNC/ADS paths lexically before any filesystem call.
        if(!OperatingSystem.IsWindows()||value is not {Length:>=3 and <32760}||!char.IsAsciiLetter(value[0])||value[1]!=':'||
            value[2] is not ('\\' or '/')||value.AsSpan(2).Contains(':')||!Path.IsPathFullyQualified(value))return null;
        var path=Path.GetFullPath(value);var root=Path.GetPathRoot(path);
        if(root==null)return null;
        var drive=new DriveInfo(root);
        // Unknown/redirected/non-NTFS identities are unsupported in this initial adapter.
        return (drive.DriveType is DriveType.Fixed or DriveType.Removable)&&
            string.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase)?path:null;
    }
    static bool ExactName(SafeFileHandle h,string expected){
        if(h.IsInvalid||h.IsClosed)return false;
        // FILE_NAME_NORMALIZED | VOLUME_NAME_DOS: expected a local DOS drive.
        var text=new StringBuilder(32768);
        uint n=GetFinalPathNameByHandleW(h,text,(uint)text.Capacity,0);
        if(n==0||n>=text.Capacity)return false;
        string actual=text.ToString();
        if(!actual.StartsWith(@"\\?\",StringComparison.Ordinal))return false;
        actual=actual[4..];
        if(actual.Length<3||!char.IsAsciiLetter(actual[0])||actual[1]!=':'||actual[2]!='\\')return false;
        return string.Equals(Path.TrimEndingDirectorySeparator(actual),Path.TrimEndingDirectorySeparator(expected),StringComparison.OrdinalIgnoreCase);
    }
    static bool ValidHandle(SafeFileHandle h,string name,bool directory,out HandleInfo info){
        info=default;
        if(!ExactName(h,name)||!GetFileInformationByHandle(h,out info))return false;
        var flags=(FileAttributes)info.Attributes;
        return (flags&Blocked)==0&&flags.HasFlag(FileAttributes.Directory)==directory&&
            (info.IndexHigh!=0||info.IndexLow!=0);
    }
    static bool SameFile(HandleInfo a,HandleInfo b)=>a.Volume==b.Volume&&a.IndexHigh==b.IndexHigh&&a.IndexLow==b.IndexLow&&
        a.SizeHigh==b.SizeHigh&&a.SizeLow==b.SizeLow;
    internal static PinnedRecipeFile? Open(string? input){
        var parents=new List<DirectoryLease>();FileStream? file=null;bool success=false;
        try{
            var path=Local(input);if(path==null)return null;
            var direct=new DirectoryInfo(Path.GetDirectoryName(path)!);var chain=new Stack<string>();
            for(DirectoryInfo? d=direct;d!=null;d=d.Parent){
                if(chain.Count>=64)return null;chain.Push(d.FullName);
            }
            // Pin root->parent without FILE_SHARE_DELETE. Open the reparse object itself
            // rather than following it; reject a tag/offline/unknown canonical name.
            foreach(var name in chain){
                var h=CreateFileW(name,ReadAttributes,ShareRead|ShareWrite,0,OpenExisting,BackupSemantics|OpenReparsePoint,0);
                if(h.IsInvalid){h.Dispose();return null;}
                parents.Add(new(name,h));
                if(!ValidHandle(h,name,true,out _))return null;
            }
            if((File.GetAttributes(path)&(Blocked|FileAttributes.Directory))!=0)return null;
            // Deliberately omit FileShare.Write and FileShare.Delete. Also fails if
            // another incompatible writer already holds the executable.
            file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan);
            if(file.Length is <1 or >MaxBytes||!ValidHandle(file.SafeFileHandle,path,false,out var info))return null;
            string bytes=Convert.ToHexString(SHA256.HashData(file));
            string proof=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path+"|"+bytes)));
            var lease=new PinnedRecipeFile(path,parents,file,info,proof);
            if(!lease.VerifySamePath(path))return null;
            success=true;return lease;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException){return null;}
        finally{
            if(!success){file?.Dispose();foreach(var dir in Enumerable.Reverse(parents))dir.Handle.Dispose();}
        }
    }
    // Called while the original file and ancestor handles remain open, immediately
    // inside the existing module launch resolver. Check the exact same object via a
    // second lookup of its current name, not merely a string.
    internal bool VerifySamePath(string? candidate){
        if(disposed||candidate==null)return false;
        try{
            if(!string.Equals(Local(candidate),PathName,StringComparison.OrdinalIgnoreCase))return false;
            if(dirs.Any(d=>!ValidHandle(d.Handle,d.Path,true,out _)))return false;
            if(!ValidHandle(stream.SafeFileHandle,PathName,false,out var current)||!SameFile(fileInfo,current)||
                (File.GetAttributes(PathName)&(Blocked|FileAttributes.Directory))!=0)return false;
            using var check=new FileStream(PathName,FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.None);
            return ValidHandle(check.SafeFileHandle,PathName,false,out var reopened)&&SameFile(fileInfo,reopened);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException){return false;}
    }
    public void Dispose(){
        if(disposed)return;disposed=true;
        stream.Dispose();foreach(var dir in Enumerable.Reverse(dirs))dir.Handle.Dispose();
    }
}
