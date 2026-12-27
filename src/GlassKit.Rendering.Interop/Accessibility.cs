using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Provider;

namespace GlassKit.Rendering.Interop;

public abstract partial class Panel
{
    [LibraryImport("user32", EntryPoint = "SendMessageW")] private static partial nint SendMessage(nint h, uint m, nint a, nint b);
    [LibraryImport("user32")] private static partial int GetWindowRect(nint h, out Bounds rect);
    [StructLayout(LayoutKind.Sequential)] private struct Bounds { public int Left, Top, Right, Bottom; }
    private Peer? root;
    // Only keyed app tiles allocate tokens; unkeyed controls preserve their
    // existing AutomationId/runtime IDs and message protocol.
    private readonly object automationLock=new();
    private Dictionary<string,int>? automationTokens;
    private int nextAutomationToken;
    private int AutomationToken(string key){
        lock(automationLock){
            automationTokens??=new(StringComparer.OrdinalIgnoreCase);
            if(!automationTokens.TryGetValue(key,out int token))
                automationTokens.Add(key,token=++nextAutomationToken);
            return token;
        }
    }
    private Control? FindAutomation(int id,string? key){
        if(key==null)return Find(id) is { AutomationKey:null } unkeyed?unkeyed:null;
        Control? match=null;
        foreach(var c in Controls)if(string.Equals(c.AutomationKey,key,StringComparison.OrdinalIgnoreCase)){
            if(match!=null)return null; // ambiguous semantic identity: refuse, never guess
            match=c;
        }
        return match;
    }
    private bool AcceptAutomationAction(int id,int token){
        if(Find(id) is not { Enabled:true } item)return false;
        if(item.AutomationKey is not {} key)return token==0;
        return token!=0&&AutomationToken(key)==token&&FindAutomation(id,key)?.Id==id;
    }
    private static bool SameAutomationChild(Control first,Control second)=>
        first.AutomationKey is {} key?string.Equals(key,second.AutomationKey,StringComparison.OrdinalIgnoreCase):
        second.AutomationKey==null&&first.Id==second.Id;
    [MethodImpl(MethodImplOptions.NoInlining)]
    private nint Automation(nint a, nint b) => AutomationInteropProvider.ReturnRawElementProvider(hwnd, a, b, root ??= new(this, -1));

    // Hosted panels may update their actual controls on their owning STA when
    // a WinEvent changes the source HWND state, not just after a click.
    protected void NotifyControlsChanged(Control[] previous,int oldFocus)
    {
        if(root!=null)Notify(previous,oldFocus);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Notify(Control[] previous, int oldFocus)
    {
        if (!AutomationInteropProvider.ClientsAreListening) return;
        if (!ReferenceEquals(previous, Controls))
        {
            var current=Controls;
            if (previous.Length!=current.Length||!previous.Zip(current).All(p=>SameAutomationChild(p.First,p.Second)))
                AutomationInteropProvider.RaiseStructureChangedEvent(root!, new StructureChangedEventArgs(StructureChangeType.ChildrenInvalidated, [AutomationInteropProvider.AppendRuntimeId, 0]));
            foreach (var before in previous)
            {
                if (FindAutomation(before.Id,before.AutomationKey) is not { } after || before == after) continue;
                Peer peer = new(this,after.Id,after.AutomationKey);
                void Raise(AutomationProperty property, object from, object to)
                {
                    if (!Equals(from, to)) AutomationInteropProvider.RaiseAutomationPropertyChangedEvent(peer, new(property, from, to));
                }
                Raise(AutomationElementIdentifiers.NameProperty, before.Name, after.Name);
                Raise(AutomationElementIdentifiers.IsEnabledProperty, before.Enabled, after.Enabled);
                switch (after.Role)
                {
                    case Role.Slider: Raise(RangeValuePatternIdentifiers.ValueProperty, (double)before.Value, (double)after.Value); break;
                    case Role.Toggle: Raise(TogglePatternIdentifiers.ToggleStateProperty, (ToggleState)before.Value, (ToggleState)after.Value); break;
                    case Role.Dropdown: Raise(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, (ExpandCollapseState)before.Value, (ExpandCollapseState)after.Value); break;
                }
            }
        }
        if (Focus != oldFocus && Focus >= 0)
        {
            var evt = AutomationElementIdentifiers.AutomationFocusChangedEvent;
            if(Find(Focus) is {} focused)AutomationInteropProvider.RaiseAutomationEvent(evt,new Peer(this,focused.Id,focused.AutomationKey),new AutomationEventArgs(evt));
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Peer : IRawElementProviderFragmentRoot, IInvokeProvider, IToggleProvider, IRangeValueProvider, IExpandCollapseProvider
    {
        private readonly Panel panel;
        private readonly int id,token;
        private readonly string? key;
        public Peer(Panel panel,int id):this(panel,id,id<0?null:panel.Find(id)?.AutomationKey){}
        public Peer(Panel panel,int id,string? key){
            this.panel=panel;this.id=id;this.key=key;
            token=key==null?0:panel.AutomationToken(key);
        }
        private bool Root => id < 0;
        private Control? Item => Root ? null : panel.FindAutomation(id,key);
        private Peer? Child(int index)
        {
            var list = panel.Controls;
            return index>=0&&index<list.Length?new(panel,list[index].Id,list[index].AutomationKey):null;
        }
        public ProviderOptions ProviderOptions => ProviderOptions.ServerSideProvider;
        public IRawElementProviderSimple? HostRawElementProvider => Root ? AutomationInteropProvider.HostProviderFromHandle(panel.hwnd) : null;
        public object? GetPatternProvider(int patternId) => Item?.Role switch
        {
            Role.Slider when patternId == 10003 => this,
            Role.Toggle when patternId == 10015 => this,
            Role.Dropdown when patternId == 10005 => this,
            Role.Button or Role.IconButton or Role.Option or Role.Dropdown when patternId == 10000 => this,
            _ => null
        };
        public object? GetPropertyValue(int propertyId)
        {
            var c = Item;
            return propertyId switch
            {
                30003 => Root ? 50033 : c?.Role switch { Role.Slider => 50015, Role.Dropdown => 50003, Role.Toggle => 50002, _ => 50000 },
                30005 => Root ? (panel.SurfaceKind==0?"Glass Audio":"Glass Dock") : c?.Name,
                30008 => c!=null && panel.Focus == c.Id,
                30009 => !Root && c?.Enabled == true,
                30010 => Root || c?.Enabled == true,
                30011 => token==0?"GlassKit"+id:"GlassKitApp"+token,
                30013 => c?.Name,
                30016 or 30017 => true,
                _ => null
            };
        }
        public Rect BoundingRectangle
        {
            get
            {
                if (GetWindowRect(panel.hwnd, out var r) == 0) return Rect.Empty;
                if (Root) return new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                if (Item is not { } item) return Rect.Empty;
                var b = item.Bounds;
                return new(r.Left + panel.pad + b.X * panel.scale, r.Top + panel.pad + b.Y * panel.scale, b.W * panel.scale, b.H * panel.scale);
            }
        }
        public IRawElementProviderFragmentRoot FragmentRoot => panel.root!;
        public IRawElementProviderFragment? Navigate(NavigateDirection dir)
        {
            var current=Item;
            int index = current==null?-1:Array.FindIndex(panel.Controls, c => c.Id == current.Id&&SameAutomationChild(c,current));
            return dir switch
            {
                NavigateDirection.Parent when !Root => panel.root,
                NavigateDirection.FirstChild when Root => Child(0),
                NavigateDirection.LastChild when Root => Child(panel.Controls.Length - 1),
                NavigateDirection.NextSibling when index >= 0 => Child(index + 1),
                NavigateDirection.PreviousSibling when index >= 0 => Child(index - 1),
                _ => null
            };
        }
        public int[]? GetRuntimeId() => Root?null:token==0?[AutomationInteropProvider.AppendRuntimeId,id]:[AutomationInteropProvider.AppendRuntimeId,0x474b,token];
        public IRawElementProviderSimple[]? GetEmbeddedFragmentRoots() => null;
        public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y)
        {
            for (int i = 0; Child(i) is { } p; i++) if (p.BoundingRectangle.Contains(x, y)) return p;
            return this;
        }
        public IRawElementProviderFragment? GetFocus()=>panel.Find(panel.Focus) is {} focused?new Peer(panel,focused.Id,focused.AutomationKey):null;
        private void Act(int value)
        {
            if (Item is not { Enabled:true } current)throw new ElementNotEnabledException();
            // The slot can change between this COM callback and the receiving STA.
            // Send a stable token with the current slot; dispatch rechecks both.
            nint request=unchecked((nint)(((long)(uint)token<<32)|(uint)current.Id));
            if(SendMessage(panel.hwnd,0x8014,request,value)==0)throw new ElementNotEnabledException();
        }
        public void SetFocus() => Act(-2);
        public void Invoke() => Act(-1);
        public void Toggle() => Invoke();
        public ToggleState ToggleState => Item?.Value == 1 ? ToggleState.On : ToggleState.Off;
        public ExpandCollapseState ExpandCollapseState => Item?.Value == 1 ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() { if (Item?.Value == 0) Invoke(); }
        public void Collapse() { if (Item?.Value == 1) Invoke(); }
        public bool IsReadOnly => Item?.Enabled != true;
        public double LargeChange => 10;
        public double SmallChange => 1;
        public double Maximum => 100;
        public double Minimum => 0;
        public double Value => Item?.Value ?? 0;
        public void SetValue(double value)
        {
            if (!double.IsFinite(value) || value < 0 || value > 100) throw new ArgumentOutOfRangeException(nameof(value));
            Act((int)Math.Round(value));
        }
    }
}