using System.Globalization;
using System.Windows.Automation;
namespace GlassKit.Dock;

enum KeyboardSwitchOutcome { Confirmed,Unavailable,Cancelled,Unconfirmed }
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
    // A row's checkmark is a snapshot, not an acknowledgement from the target.
    // Never redirect a request to another HWND or claim success without reading the actual thread layout.
    internal static async Task<KeyboardSwitchOutcome> RequestAsync(nint target,KeyboardChoice choice,Func<bool> current,int expectedThread=0,int expectedPid=0){
        if(!current())return KeyboardSwitchOutcome.Cancelled;
        int thread=GetWindowThreadProcessId(target,out int pid);
        bool SameTarget()=>thread!=0&&pid!=0&&IsWindowVisible(target)&&GetWindowThreadProcessId(target,out int nowPid)==thread&&nowPid==pid;
        if((expectedThread!=0&&thread!=expectedThread)||(expectedPid!=0&&pid!=expectedPid)||!SameTarget())return KeyboardSwitchOutcome.Unavailable;
        if(Live.GetKeyboardLayout(thread)==choice.Layout)return KeyboardSwitchOutcome.Confirmed;
        if(!PostMessageW(target,0x50,0,choice.Layout))return KeyboardSwitchOutcome.Unconfirmed;
        for(int i=0;i<=8;i++){
            if(!current())return KeyboardSwitchOutcome.Cancelled;
            if(!SameTarget())return KeyboardSwitchOutcome.Unavailable;
            if(Live.GetKeyboardLayout(thread)==choice.Layout)return KeyboardSwitchOutcome.Confirmed;
            if(i<8)await Task.Delay(35);
        }
        return KeyboardSwitchOutcome.Unconfirmed;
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
    static readonly OverflowHandoff handoff=new();
    public static void NoteShow()=>handoff.Show();
    public static void NoteHide()=>handoff.Hide(Environment.TickCount64);
    static void ClosePopup(){
        if(VisibleBounds(out var h)!=null&&IsPopup(h)&&IsWindowVisible(h))PostMessageW(h,0x100,27,0);
    }
    public static void Close(){handoff.Cancel();ClosePopup();}
    public static void Toggle(){
        if(Visible){Close();return;}
        var token=handoff.Begin(Environment.TickCount64);
        if(token==0)return;
        _=Task.Run(()=>{
            bool invoked=false;
            try{
                if(!handoff.Current(token))return;
                var taskbar=CenterLink.FindWindowW("Shell_TrayWnd",null);
                if(taskbar==0||ProcessOf(taskbar)!=ProcessOf(GetShellWindow())||ProcessOf(taskbar)==0)return;
                var bridge=FindWindowExW(taskbar,0,"Windows.UI.Composition.DesktopWindowContentBridge",null);
                foreach(var hwnd in new[]{bridge,taskbar}){
                    if(!handoff.Current(token))return;
                    if(hwnd==0)continue;
                    var root=AutomationElement.FromHandle(hwnd);
                    var buttons=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ClassNameProperty,"SystemTray.NormalButton"));
                    foreach(AutomationElement button in buttons){
                        if(!handoff.Current(token))return;
                        string name=button.Current.Name;
                        if(!name.Contains("скрытые значки",StringComparison.OrdinalIgnoreCase)&&
                            !name.Contains("hidden icons",StringComparison.OrdinalIgnoreCase)&&
                            !name.Contains("значки переполнения",StringComparison.OrdinalIgnoreCase))continue;
                        if(button.TryGetCurrentPattern(InvokePattern.Pattern,out var invoke)){
                            if(!handoff.Current(token)||Visible)return;
                            invoked=true;((InvokePattern)invoke).Invoke();return;
                        }
                    }
                }
                if(handoff.Current(token)&&!Visible)ShellKeys.Settings("taskbar");
            }catch(Exception){if(!invoked&&handoff.Current(token)&&!Visible)ShellKeys.Settings("taskbar");}
            finally{if(handoff.Complete(token,Environment.TickCount64,invoked)&&invoked)ClosePopup();}
        });
    }
}

sealed partial class Dock
{
    nint lastTarget,languageTarget;
    int languageThread,languagePid,languageRequest;
    bool PreviewBlocked()=>settings.SearchVisible||drag>=0||Environment.TickCount64<shellUntil||ShellSurface(GetForegroundWindow())||
        Overflow.Visible||IsWindowVisible(CenterLink.FindWindowW(null,"Glass Control Center"))||
        IsWindowVisible(CenterLink.FindWindowW("GlassKit023","Glass Audio"));
    void ShowLanguages(int x){
        nint target=GetForegroundWindow();
        GetWindowThreadProcessId(target,out int pid);
        if(target==0||pid==Environment.ProcessId)target=lastTarget;
        if(target==0)return;
        int thread=GetWindowThreadProcessId(target,out int actualPid);
        if(thread==0||actualPid==0||actualPid==Environment.ProcessId||!IsWindowVisible(target))return;
        languageTarget=target;languageThread=thread;languagePid=actualPid;
        var languages=KeyboardChoice.Read(target);
        if(languages.Length==0){ShellKeys.Settings("regionlanguage");return;}
        PresentCard(new(new(":language:","Раскладка",Environment.ProcessPath!),[],false,languages),true,x);
    }
    async void ChooseLanguage(KeyboardChoice choice){
        int token=generation,request=++languageRequest;
        bool Current()=>!disposed&&generation==token&&languageRequest==request&&open==":language:";
        var outcome=await KeyboardChoice.RequestAsync(languageTarget,choice,Current,languageThread,languagePid);
        if(!Current())return;
        if(outcome==KeyboardSwitchOutcome.Confirmed){
            DismissCard();status=status with{Layout=KeyboardChoice.Code(choice.Layout)};UpdateTray();
        }else if(outcome is KeyboardSwitchOutcome.Unavailable or KeyboardSwitchOutcome.Unconfirmed)
            card?.ReportLanguageFailure(token,outcome);
    }
    void OpenAudio(int x){
        int y=MacActive?macBar!.Bottom+(int)Math.Round(6*monitor.Scale):pin.Y-(int)Math.Round((Height+5)*monitor.Scale);
        nint h=CenterLink.FindWindowW("GlassKit.Audio.Tray.1","Glass Audio · Tray");
        if(h!=0)PostMessageW(h,0x8006,x,y);
        else if(!CenterLink.Launch("Audio",$"--dock-mixer {x} {y}"))ShellKeys.Settings("sound");
    }
}
