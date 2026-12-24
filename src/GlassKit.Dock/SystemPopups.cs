using System.Globalization;
using System.Windows.Automation;
namespace GlassKit.Dock;

record KeyboardChoice(nint Layout,string Title,string Detail,bool Active)
{
    [DllImport("user32")] static extern int GetKeyboardLayoutList(int length,[Out] nint[]? values);
    static CultureInfo? Culture(nint layout){
        try{return CultureInfo.GetCultureInfo((int)(layout&65535));}catch(CultureNotFoundException){return null;}
    }
    public static string Code(nint layout)=>Culture(layout)?.ThreeLetterISOLanguageName.ToUpperInvariant()??"—";
    internal static string Capitalized(string value,CultureInfo culture){
        if(value.Length==0)return value;
        var first=StringInfo.GetNextTextElement(value);
        return culture.TextInfo.ToUpper(first)+value[first.Length..];
    }
    public static KeyboardChoice[] Read(nint target){
        var current=Live.GetKeyboardLayout(GetWindowThreadProcessId(target,out _));
        var all=new nint[GetKeyboardLayoutList(0,null)];
        int count=GetKeyboardLayoutList(all.Length,all);
        return all.Take(count).Where(k=>k!=0).Select(k=>{
            var culture=Culture(k);
            uint high=(uint)(k>>16)&65535;
            string detail="";
            if((high&0xf000)!=0xf000){
                string key=high.ToString("X8");
                detail=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Keyboard Layouts\"+key,"Layout Text",null) as string??"";
            }
            if(detail=="")detail=$"{culture?.Name} · {(uint)k:X8}";
            return new KeyboardChoice(k,culture==null?Code(k):Capitalized(culture.NativeName,culture),detail,k==current);
        }).ToArray();
    }
}

static class Overflow
{
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern nint FindWindowExW(nint root,nint after,string cls,string? title);
    const string FlyoutClass="TopLevelWindowForOverflowXamlIsland";
    [DllImport("user32")]static extern nint GetShellWindow();
    [DllImport("user32",CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int GetClassNameW(nint h,System.Text.StringBuilder value,int length);
    static int ProcessOf(nint h){if(h==0)return 0;GetWindowThreadProcessId(h,out int pid);return pid;}
    internal static bool MatchesIdentity(string cls,int pid,int shell)=>pid>0&&pid==shell&&cls==FlyoutClass;
    public static bool IsPopup(nint h){
        if(h==0)return false;var cls=new System.Text.StringBuilder(100);
        return GetClassNameW(h,cls,cls.Capacity)>0&&cls.ToString()==FlyoutClass&&MatchesIdentity(FlyoutClass,ProcessOf(h),ProcessOf(GetShellWindow()));
    }
    public static bool Visible=>VisibleBounds(out _)!=null;
    internal static Rect? VisibleBounds(out nint h){
        // A hidden or stale first HWND must not mask a newly visible Explorer popup.
        // Bound the walk, and require the same shell identity for every candidate.
        nint candidate=0;
        for(int i=0;i<32;i++){
            candidate=FindWindowExW(0,candidate,FlyoutClass,null);
            if(candidate==0)break;
            if(IsPopup(candidate)&&IsWindowVisible(candidate)&&GetWindowRect(candidate,out var r)&&r.Width>0&&r.Height>0){h=candidate;return r;}
        }
        h=0;return null;
    }
    static long hidden;
    static int busy;
    public static void NoteHide()=>hidden=Environment.TickCount64;
    public static void Close(){
        if(VisibleBounds(out var h)!=null&&IsPopup(h)&&IsWindowVisible(h))PostMessageW(h,0x100,27,0);
    }
    public static void Toggle(){
        if(Visible){Close();return;}
        // Explorer dismisses on mouse-down before the button's activation on mouse-up.
        if(Environment.TickCount64-hidden<280||Interlocked.Exchange(ref busy,1)!=0)return;
        _=Task.Run(()=>{
            try{
                var taskbar=CenterLink.FindWindowW("Shell_TrayWnd",null);
                if(taskbar==0||ProcessOf(taskbar)!=ProcessOf(GetShellWindow())||ProcessOf(taskbar)==0)return;
                var bridge=FindWindowExW(taskbar,0,"Windows.UI.Composition.DesktopWindowContentBridge",null);
                foreach(var hwnd in new[]{bridge,taskbar}){
                    if(hwnd==0)continue;
                    var root=AutomationElement.FromHandle(hwnd);
                    var buttons=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"));
                    foreach(AutomationElement button in buttons){
                        string name=button.Current.Name;
                        if(!name.Contains("скрытые значки",StringComparison.OrdinalIgnoreCase)&&
                            !name.Contains("hidden icons",StringComparison.OrdinalIgnoreCase)&&
                            !name.Contains("значки переполнения",StringComparison.OrdinalIgnoreCase))continue;
                        if(button.TryGetCurrentPattern(InvokePattern.Pattern,out var invoke)){
                            ((InvokePattern)invoke).Invoke();return;
                        }
                    }
                }
                ShellKeys.Settings("taskbar");
            }catch(Exception){ShellKeys.Settings("taskbar");}
            finally{Volatile.Write(ref busy,0);}
        });
    }
}

sealed partial class Dock
{
    nint lastTarget,languageTarget;
    bool PreviewBlocked()=>settings.SearchVisible||drag>=0||Environment.TickCount64<shellUntil||ShellSurface(GetForegroundWindow())||
        Overflow.Visible||IsWindowVisible(CenterLink.FindWindowW(null,"Glass Control Center"))||
        IsWindowVisible(CenterLink.FindWindowW("GlassKit023","Glass Audio"));
    void ShowLanguages(int x){
        nint target=GetForegroundWindow();
        GetWindowThreadProcessId(target,out int pid);
        if(target==0||pid==Environment.ProcessId)target=lastTarget;
        if(target==0)return;
        languageTarget=target;
        var languages=KeyboardChoice.Read(target);
        if(languages.Length==0){ShellKeys.Settings("regionlanguage");return;}
        PresentCard(new(new(":language:","Раскладка",Environment.ProcessPath!),[],false,languages),true,x);
    }
    async void ChooseLanguage(KeyboardChoice choice){
        nint target=languageTarget;
        int thread=GetWindowThreadProcessId(target,out _),token=generation;
        if(thread==0||!IsWindowVisible(target)){DismissCard();return;}
        if(!choice.Active&&!PostMessageW(target,0x50,0,choice.Layout)){DismissCard();return;}
        for(int i=0;i<8;i++){
            if(disposed||generation!=token)return;
            if(Live.GetKeyboardLayout(thread)==choice.Layout){
                DismissCard();status=status with{Layout=KeyboardChoice.Code(choice.Layout)};UpdateTray();return;
            }
            await Task.Delay(35);
        }
    }
    void OpenAudio(int x){
        int y=MacActive?macBar!.Bottom+(int)Math.Round(6*monitor.Scale):pin.Y-(int)Math.Round((Height+5)*monitor.Scale);
        nint h=CenterLink.FindWindowW("GlassKit.Audio.Tray.1","Glass Audio · Tray");
        if(h!=0)PostMessageW(h,0x8006,x,y);
        else if(!CenterLink.Launch("Audio",$"--dock-mixer {x} {y}"))ShellKeys.Settings("sound");
    }
}
