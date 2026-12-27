using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace GlassKit.Rendering.Interop;

public readonly record struct Box(float X, float Y, float W, float H)
{
    public bool Contains(float x, float y) => x >= X && x < X + W && y >= Y && y < Y + H;
}
public enum Shape { Fill, Outline, Line, Gradient }
public enum Font { Title = 4, Caption, Value, Device, CenterValue = 11, CenterCaption = 12 }
public enum Role { Button, IconButton, Toggle, Slider, Dropdown, Option }
public record Control(int Id, Role Role, string Name, Box Bounds, bool Enabled = true, int Value = 0)
{
    public string? AutomationKey {get;init;}
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct Command
{
    internal int Kind;
    internal float X, Y, W, H, R;
    internal uint Color;
    internal float Opacity;
    internal fixed char Text[64];
}

public unsafe ref struct Canvas
{
    private Span<Command> items;
    internal int Count;
    internal Canvas(nint address, int capacity) => items = new((void*)address, capacity);
    private void Write(int kind, Box box, float radius, uint color, float opacity = 1, string? text = null)
    {
        ref var item = ref items[Count++];
        item.Kind = kind;
        (item.X, item.Y, item.W, item.H, item.R) = (box.X, box.Y, box.W, box.H, radius);
        item.Color = color;
        item.Opacity = opacity;
        if (text != null)
        {
            fixed (char* p = item.Text)
            {
                int n = Math.Min(63, text.Length);
                text.AsSpan(0, n).CopyTo(new Span<char>(p, n));
                p[n] = '\0';
            }
        }
    }
    // The owner retains the borrowed HICON until this frame has been consumed.
    public void Icon(nint handle,Box box,uint serial=0){
        if(handle==0)return;
        Write(8,box,0,serial);
        fixed(char* data=items[Count-1].Text)*(nint*)data=handle;
    }
    public void Clip(Box box)=>Write(9,box,0,0);
    public void EndClip()=>Write(10,default,0,0);
    public void Add(Shape shape, Box box, float radius, uint color, float opacity = 1) => Write((int)shape, box, radius, color, opacity);
    public void Line(float x, float y, float u, float v, uint color, float width = 1.5f) => Add(Shape.Line, new(x, y, u, v), width, color);
    public void Label(string text, Box box, uint color, Font font = Font.Caption) => Write((int)font, box, 0, color, 1, text);
}

// Keep only the current burst. A different target or pause never inherits
// the previous app/slider/list's sub-detent input.
public sealed class WheelDetents<TKey> where TKey : notnull
{
    private bool active;
    private TKey? target;
    private int remainder;
    private long last;
    public void Reset(){active=false;target=default;remainder=0;last=0;}
    public int Push(TKey key,int raw,long milliseconds)
    {
        if(!active||!EqualityComparer<TKey>.Default.Equals(target,key)||milliseconds<last||milliseconds-last>500)remainder=0;
        active=true;target=key;last=milliseconds;
        int sum=remainder+Math.Clamp(raw,short.MinValue,short.MaxValue);
        remainder=sum%120;
        return sum/120;
    }
}

public abstract partial class Panel
{
    [LibraryImport("GlassKit.Rendering.Native.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int RunPanel(delegate* unmanaged<nint, uint, nint, nint, float, int, nint> callback, int flags, int commandSize);
    [LibraryImport("GlassKit.Rendering.Native.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    private static unsafe partial int ReviewPanelPng(string path, Command* items, int count, int commandSize,
        int width, int height, int radius, int dpi, int flags);
    // Only explicit review entry points call this; neither the renderer thread
    // nor an HWND is started. Exercise the same Paint as a live Draw callback.
    protected unsafe void WriteReviewPng(string path, int dpi = 96)
    {
        const int Capacity = 384;
        Command* commands = stackalloc Command[Capacity];
        var canvas = new Canvas((nint)commands, Capacity);
        Paint(ref canvas);
        int options = RenderingOptions;
        int radius = SurfaceKind is 1 or 3 or 4
            ? Math.Min(Math.Clamp((options >> 8) & 255, 20, 30), Height / 2) : 23;
        int flags = (Light ? 1 : 0) | ((options & 1) << 1) | (options & 0x1c);
        Marshal.ThrowExceptionForHR(ReviewPanelPng(System.IO.Path.GetFullPath(path), commands, canvas.Count,
            sizeof(Command), Width, Height, radius, dpi, flags));
    }
    [LibraryImport("user32")] private static partial nint SetCapture(nint h);
    [LibraryImport("user32")] private static partial int ReleaseCapture();
    [LibraryImport("user32")] private static partial short GetKeyState(int key);
    [LibraryImport("user32")] private static partial nuint SetTimer(nint h, nuint id, uint ms, nint proc);
    [LibraryImport("user32")] private static partial int KillTimer(nint h, nuint id);
    [ThreadStatic] private static Panel? current;
    private nint hwnd;
    protected nint Handle => hwnd;
    protected virtual bool ExternalCapture => false;
    private float scale;
    private int pad;
    protected int Hover = -1, Pressed = -1, Focus = -1, Tip = -1;
    private int keyHeld;
    protected bool Light;
    protected virtual int SurfaceKind=>0;
    protected float DpiScale=>scale;
    protected int PaddingPixels=>pad;
    protected virtual int? Pointer(uint message,int data,float x,float y)=>null;
    protected virtual int Width => 332;
    protected virtual int RenderingOptions => 0;
    protected virtual float ListTranslation=>0;
    protected virtual bool AnimationFrame()=>false;
    protected void AnimateList(bool on){
        if(hwnd==0)return;
        if(on)SetTimer(hwnd,2,15,0);else KillTimer(hwnd,2);
    }
    protected virtual void Hidden(){}
    protected virtual bool Scroll(int steps)=>false;
    protected virtual void SettingsChanged() { }
    protected virtual void FocusRequested() { }
    private readonly WheelDetents<int> wheel=new();
    protected void ResetWheel()=>wheel.Reset();
    protected abstract int Height { get; }
    protected abstract Control[] Controls { get; }
    protected abstract void Paint(ref Canvas canvas);
    protected abstract void Activate(int id);
    protected abstract void Change(int id, int value);
    protected abstract bool Shortcut(int key);
    protected virtual bool Dismiss() => false;
    protected void ClearInteraction()
    {
        Hover = Pressed = Tip = -1; keyHeld = 0;
        KillTimer(hwnd, 1);
    }
    private Control? Find(int id)
    {
        foreach (var c in Controls) if (c.Id == id) return c;
        return null;
    }
    private Control? Hit(float x, float y)
    {
        foreach (var c in Controls) if (c.Bounds.Contains(x, y)) return c;
        return null;
    }
    private void Drag(Control c, float x) => Change(c.Id, Math.Clamp((int)Math.Round((x - c.Bounds.X - 8) * 100 / (c.Bounds.W - 16)), 0, 100));
    private int Input(uint m, nint a, nint b)
    {
        // Reject stale keyed UIA requests before any pointer hook can alter
        // interaction state. The HWND dispatcher is the authority on current slots.
        if(m==0x8014&&!AcceptAutomationAction((int)a,(int)((long)a>>32)))return 0;
        float x = ((short)b - pad) / scale, y = ((short)(b >> 16) - pad) / scale;
        if(Pointer(m,(int)a,x,y) is int handled)return handled;
        int key = (int)a;
        // Only scrolling surfaces have a fixed 58 DIP header. Dock tiles span the whole row.
        bool listArea = SurfaceKind is 0 or 2 && y >= 58;
        var hit = Hit(x, listArea ? y - ListTranslation : y);
        if(listArea && hit?.Bounds.Y<58)hit=null;
        int id = hit is { Enabled: true } ? hit.Id : -1;
        switch (m)
        {
            case 0x8066:
                ResetWheel();Hidden();goto case 8;
            case 8:
                ClearInteraction(); Dismiss(); Focus = -1; return 1;
            case 0x200:
                if (Find(Pressed) is { Role: Role.Slider } slider && keyHeld == 0)
                {
                    Drag(slider, x); return 1;
                }
                if (Hover == id) return 0;
                Hover = id; Tip = -1; KillTimer(hwnd, 1);
                if (id >= 0 && Pressed < 0) SetTimer(hwnd, 1, 580, 0);
                return 1;
            case 0x2a3: Hover = Tip = -1; KillTimer(hwnd, 1); return 1;
            case 0x113:
                if(a==2){if(!AnimationFrame())AnimateList(false);return 1;}
                if (a != 1) return 0;
                KillTimer(hwnd, 1); Tip = Hover; return 1;
            case 0x201:
                ClearInteraction();
                if (hit == null) { if (Dismiss()) return 1; Focus = -1; return 3; }
                if (id < 0) return 0;
                if(!ExternalCapture)SetCapture(hwnd); Pressed = id; Hover = id; Focus = -1;
                if (hit.Role == Role.Slider) Drag(hit, x);
                return 1;
            case 0x202:
                int was = Pressed; Pressed = -1; if(!ExternalCapture)ReleaseCapture();
                if (was == id && id >= 0 && hit!.Role != Role.Slider) Activate(id);
                return 1;
            case 0x215: Pressed = -1; keyHeld = 0; return 1;
            case 0x20a:
                bool overSlider=hit is { Role: Role.Slider, Enabled: true };
                int steps=wheel.Push(overSlider?id:int.MinValue,(short)(a>>16),Environment.TickCount64);
                if(steps==0)return 0;
                if(overSlider)Change(id,Math.Clamp(hit!.Value+steps,0,100));
                else Scroll(steps);
                return 1;
            case 0x8014:
                if (Find(key) is not { Enabled: true } item) return 0;
                if (b == -2) { Focus = key; FocusRequested(); }
                else if (item.Role == Role.Slider) Change(key, Math.Clamp((int)b, 0, 100));
                else Activate(key);
                return 1;
            case 0x8003:
                var range = Array.Find(Controls, c => c.Role == Role.Slider && c.Enabled);
                if (range != null) Change(range.Id, Math.Clamp(key, 0, 100));
                return 1;
            case 0x101:
                if (key != keyHeld) return 0;
                keyHeld = 0;
                if (Pressed >= 0 && Pressed == Focus) Activate(Focus);
                Pressed = -1; return 1;
            case 0x100:
                Tip = -1; KillTimer(hwnd, 1);
                if (keyHeld != 0) return 0;
                if (Shortcut(key)) return 1;
                if (key == 27) return 2;
                if (key == 112 && Focus >= 0) { Tip = Focus; return 1; }
                if (key == 9)
                {
                    var ids = Controls.Where(c => c.Enabled).Select(c => c.Id).ToArray();
                    if (ids.Length == 0) return 0;
                    int index = Array.IndexOf(ids, Focus);
                    Focus = ids[GetKeyState(16) < 0 ? (index <= 0 ? ids.Length - 1 : index - 1) : (index + 1) % ids.Length];
                    return 1;
                }
                if (Find(Focus) is not { Enabled: true } focused) return 0;
                if (focused.Role == Role.Slider)
                {
                    int v = focused.Value;
                    Change(Focus, Math.Clamp(key switch { 36 => 0, 35 => 100, 37 or 40 => v - 1, 38 or 39 => v + 1, 33 => v + 10, 34 => v - 10, _ => v }, 0, 100));
                }
                else if (key is 13 or 32)
                {
                    keyHeld = key; Pressed = Focus;
                }
                else if (key == 40 && focused.Role == Role.Dropdown) Activate(Focus);
                return 1;
        }
        return 0;
    }
    [UnmanagedCallersOnly]
    private static nint Dispatch(nint h, uint m, nint a, nint b, float scale, int pad)
    {
        try
        {
            var p = current!;
            (p.hwnd, p.scale, p.pad) = (h, scale, pad);
            if (m == 0x8064)
            {
                if (p.Width is < 64 or > 2048 || p.Height < (p.SurfaceKind is 1 or 3 or 4?48:64) || p.Height>2048) throw new ArgumentOutOfRangeException();
                return p.Height | (p.Light ? 65536 : 0) | (p.Width << 17);
            }
            if (m == 0x8069) return (nint)GC.GetTotalAllocatedBytes(false);
            if (m == 0x806a) return (nint)GC.GetTotalMemory(false);
            if (m == 0x806b) return GC.CollectionCount(0);
            if (m == 0x8068)return p.RenderingOptions;
            if (m == 0x8067) { p.SettingsChanged(); return 0; }
            if (m == 0x8065)
            {
                Canvas canvas = new(b, checked((int)a));
                p.Paint(ref canvas); return canvas.Count;
            }
            if (m == 61) return p.Automation(a, b);
            var previous = p.Controls;
            var focus = p.Focus;
            int action = p.Input(m, a, b);
            if (p.root != null && action == 1) p.Notify(previous, focus);
            return action;
        }
        catch (Exception e)
        {
            if (current != null) current.failure = e;
            return m == 61 ? 0 : m == 0x8065 ? -1 : 4;
        }
    }
    private Exception? failure;
    public unsafe int Run(bool solid = false, bool test = false, bool hidden = false, bool hosted = false)
    {
        if (current != null || Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) throw new InvalidOperationException();
        current = this;
        try
        {
            int result = RunPanel(&Dispatch, (solid ? 1 : 0) | (test ? 2 : 0) | (hidden ? 4 : 0) | (hosted?8:0) | (SurfaceKind<<4), sizeof(Command));
            if (failure != null) throw new InvalidOperationException("Panel callback failed", failure);
            return result;
        }
        finally { current = null; hwnd = 0; root = null; }
    }
}
