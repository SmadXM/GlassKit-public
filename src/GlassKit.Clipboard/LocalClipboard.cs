using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.IO;

namespace GlassKit.Clipboard;
// One short clipboard lock. Inspect privacy markers, owner and size BEFORE obtaining
// payload bytes; do not activate OLE data objects or negotiate arbitrary formats.
internal static class LocalClipboard{
    [DllImport("user32")]internal static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32")]internal static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32")]internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")]static extern bool OpenClipboard(nint hwnd);
    [DllImport("user32")]static extern bool CloseClipboard();
    [DllImport("user32")]static extern nint GetClipboardOwner();
    [DllImport("user32")]static extern uint GetWindowThreadProcessId(nint hwnd,out uint pid);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32")]static extern bool IsClipboardFormatAvailable(uint fmt);
    [DllImport("user32")]static extern nint GetClipboardData(uint fmt);
    [DllImport("kernel32")]static extern nuint GlobalSize(nint h);
    [DllImport("kernel32")]static extern nint GlobalLock(nint h);
    [DllImport("kernel32")]static extern bool GlobalUnlock(nint h);
    const string Self="GlassKit.Clipboard.LocalCopy.v1";
    static readonly string[] blockedFormats=[Self,"ExcludeClipboardContentFromMonitorProcessing","CanIncludeInClipboardHistory","CanUploadToCloudClipboard","Clipboard Viewer Ignore","Clipboard History Ignore","DisableClipboardFollow"];
    public static readonly string[] DefaultExcluded=["1password","1password-bin","keepass","keepassxc","bitwarden","dashlane","lastpass","protonpass","enpass"];
    static bool Has(uint format)=>format!=0&&IsClipboardFormatAvailable(format);
    public static Clip? Read(nint hwnd,HashSet<string> denied,out string status){
        status="Буфер занят. Попробуй ещё раз.";
        if(hwnd==0||!OpenClipboard(hwnd))return null;
        try{
            status="Пропущено: источник защищён или не определён.";
            foreach(string name in blockedFormats){uint format=RegisterClipboardFormat(name);if(format==0||Has(format))return null;}
            nint owner=GetClipboardOwner();if(owner==0||GetWindowThreadProcessId(owner,out uint pid)==0||pid==0||pid==Environment.ProcessId)return null;
            using(var app=Process.GetProcessById(checked((int)pid))){if(denied.Contains(app.ProcessName))return null;}
            uint fmt=Has(13)?13u:Has(8)?8u:0;
            status="Поддерживаются текст до 65 536 знаков и стандартное растровое изображение до 1 Мп.";
            if(fmt==0)return null;
            var h=GetClipboardData(fmt);if(h==0)return null;
            nuint bytes=GlobalSize(h);
            if(bytes<2||bytes>(fmt==13?(nuint)((History.MaxChars+1)*2):(nuint)(4*1024*1024+124)))return null;
            var ptr=GlobalLock(h);if(ptr==0)return null;
            try{
                if(fmt==13){
                    if((bytes&1)!=0)return null;
                    int count=(int)bytes/2;var chars=new char[count];Marshal.Copy(ptr,chars,0,count);
                    int n=Array.IndexOf(chars,'\0');if(n<=0||n>History.MaxChars)return null;
                    status="Текст сохранён в этом окне.";return new Clip{Text=new string(chars,0,n)};
                }
                if(bytes<40||Marshal.ReadInt32(ptr)!=40)return null;// BITMAPINFOHEADER without profiles, bitfields, palette or compression
                int w=Marshal.ReadInt32(ptr,4),sh=Marshal.ReadInt32(ptr,8),bits=Marshal.ReadInt16(ptr,14);
                if(Marshal.ReadInt16(ptr,12)!=1||bits is not (24 or 32)||Marshal.ReadInt32(ptr,16)!=0||Marshal.ReadInt32(ptr,32)!=0||
                    w is <1 or >4096||sh==0||sh is <-4096 or >4096)return null;
                int height=Math.Abs(sh);if((long)w*height>1048576)return null;
                int stride=((w*bits+31)/32)*4;if(40L+(long)stride*height>(long)bytes)return null;
                var pixel=new byte[w*height*4];var row=new byte[stride];
                for(int y=0;y<height;y++){
                    Marshal.Copy(ptr+40+(sh<0?y:height-y-1)*stride,row,0,stride);
                    for(int x=0;x<w;x++){int dst=(y*w+x)*4,src=x*(bits/8);pixel[dst]=row[src];pixel[dst+1]=row[src+1];pixel[dst+2]=row[src+2];}
                }
                status="Изображение сохранено в этом окне.";return new Clip{Pixels=pixel,Width=w,Height=height};
            }finally{GlobalUnlock(h);}
        }catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or OverflowException or UnauthorizedAccessException){return null;}
        finally{CloseClipboard();}
    }
    public static bool Put(Clip c){
        try{
            var d=new DataObject();
            if(c.Text is {} t)d.SetData(DataFormats.UnicodeText,t);else d.SetImage(c.Image());
            d.SetData(Self,new MemoryStream([1]));d.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream([1,0,0,0]));
            d.SetData("CanUploadToCloudClipboard",new MemoryStream([0,0,0,0]));d.SetData("CanIncludeInClipboardHistory",new MemoryStream([0,0,0,0]));
            System.Windows.Clipboard.SetDataObject(d,true);return true;
        }catch(ExternalException){return false;}
    }
}
