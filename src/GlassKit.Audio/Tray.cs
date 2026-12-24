using System.Collections.Concurrent;
using System.ComponentModel;

namespace GlassKit.Audio;

sealed class Tray : IDisposable
{
    delegate nint Procedure(nint h, uint m, nint a, nint b);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Class
    {
        public uint Style; public Procedure Proc; public int Extra, WindowExtra; public nint Module, Icon, Cursor, Brush; public string? Menu, Name;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Notify
    {
        public int Size; public nint Hwnd; public uint Id, Flags, Message; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags; public Guid Guid; public nint Balloon;
    }
    [DllImport("kernel32")] static extern nint GetModuleHandleW(nint n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClass(ref Class wc);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool UnregisterClass(string name, nint instance);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint CreateWindowEx(int ex, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint arg);
    [DllImport("user32")] static extern nint DefWindowProcW(nint h, uint m, nint a, nint b);
    [DllImport("user32")] static extern bool DestroyWindow(nint h);
    [DllImport("user32")] static extern void PostQuitMessage(int code);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int action, ref Notify data);
    [DllImport("user32")] static extern nint CreatePopupMenu();
    [DllImport("user32")] static extern bool DestroyMenu(nint menu);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [DllImport("user32")] static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    const string ClassName = "GlassKit.Audio.Tray.1";
    const uint TrayEvent = 0x8001, Dispatch = 0x8002;
    readonly uint restart = RegisterWindowMessage("TaskbarCreated");
    readonly Procedure procedure;
    readonly nint module = GetModuleHandleW(0);
    readonly nint handle;
    readonly ConcurrentQueue<Action> pending = new();
    Notify icon;
    public Action<int, Point>? Command;
    public bool Paused;
    public Tray()
    {
        procedure = Proc;
        Class wc = new() { Proc = procedure, Module = module, Name = ClassName };
        if (RegisterClass(ref wc) == 0) throw new Win32Exception();
        handle = CreateWindowEx(0x80, ClassName, "Glass Audio · Tray", 0x80000000, 0, 0, 0, 0, 0, 0, module, 0);
        if (handle == 0) throw new Win32Exception();
        icon = new() { Size = Marshal.SizeOf<Notify>(), Hwnd = handle, Id = 1, Flags = 7, Message = TrayEvent, Icon = Windows.ExtractIcon(module, Environment.ProcessPath!, 0), Tip = "Glass Audio", Info = "", Title = "" };
        Shell_NotifyIcon(0, ref icon);
    }
    public void Post(Action a)
    {
        pending.Enqueue(a); Windows.PostMessage(handle, (int)Dispatch, 0, 0);
    }
    public void Status(string text)
    {
        icon.Tip = text.Length < 128 ? text : text[..126] + "…";
        Shell_NotifyIcon(1, ref icon);
    }
    public void Notice(string text)
    {
        var note = icon; note.Flags = 16; note.Info = text; note.Title = "Glass Audio"; note.InfoFlags = 1;
        Shell_NotifyIcon(1, ref note);
    }
    public void Quit() => PostQuitMessage(0);
    nint Proc(nint h, uint m, nint a, nint b)
    {
        try
        {
            if(m==0x8006){Command?.Invoke(6,new Point((int)a,(int)b));return 0;}
            if (m == 0x8005) { Windows.GetCursorPos(out var cursor); Command?.Invoke(1, cursor); return 0; }
            if (m == 0x218 && a is 7 or 18) Command?.Invoke(5, default);
            if (m == restart) { Command?.Invoke(5, default); Shell_NotifyIcon(0, ref icon); return 0; }
            if (m == Dispatch) { if (pending.TryDequeue(out var act)) act(); return 0; }
            if (m == 16) { Quit(); return 0; }
            if (m == TrayEvent)
            {
                Windows.GetCursorPos(out var pt);
                if (b == 0x202) Command?.Invoke(1, pt);
                if (b == 0x205)
                {
                    nint menu = CreatePopupMenu();
                    try
                    {
                        AppendMenu(menu, 0, 1, "Открыть микшер");
                        AppendMenu(menu, 0, 2, "Настройки");
                        AppendMenu(menu, Paused ? 8u : 0u, 3, "Временно отключить Glass Audio");
                        AppendMenu(menu, 0x800, 0, null);
                        AppendMenu(menu, 0, 4, "Выход");
                        Windows.SetForegroundWindow(h);
                        int choice = TrackPopupMenu(menu, 0x102, pt.X, pt.Y, 0, h, 0);
                        Windows.PostMessage(h, 0, 0, 0);
                        if (choice != 0) Command?.Invoke(choice, pt);
                    }
                    finally { DestroyMenu(menu); }
                }
                return 0;
            }
        }
        catch (Exception) { Notice("Действие недоступно. Повторите попытку."); return 0; }
        return DefWindowProcW(h, m, a, b);
    }
    public void Dispose()
    {
        Command = null; Shell_NotifyIcon(2, ref icon); Windows.DestroyIcon(icon.Icon);
        DestroyWindow(handle); UnregisterClass(ClassName, module); GC.KeepAlive(procedure);
    }
}
