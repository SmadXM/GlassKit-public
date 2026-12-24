using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using GlassKit.Audio;
using Win = GlassKit.Audio.Windows;

static class Live
{
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern void mouse_event(uint flags, int x, int y, int data, nuint extra);
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    static nint Find(string name) => Win.FindWindowEx(0, 0, name, null);
    static nint Tray() => Find("GlassKit.Audio.Tray.1");
    static nint WaitWindow(Func<nint> locate)
    {
        for (int i = 0; i < 200; i++) { var h = locate(); if (h != 0) return h; Thread.Sleep(20); }
        throw new TimeoutException("window");
    }
    public static void Check(string exe, string path, Process source, int level, Func<Func<Snapshot, bool>, Snapshot> wait, bool closeSource = false)
    {
        if (Tray() != 0 || Find("GlassKit023") != 0 || !Win.GetCursorPos(out var original)) throw new Exception("Stop other instances");
        using var audio = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })!;
        var point = original;
        try
        {
            WaitWindow(Tray); Thread.Sleep(1200);
            var taskbar = AutomationElement.FromHandle(Find("Shell_TrayWnd"));
            var peers = taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer"));
            var peer = peers.Cast<AutomationElement>().Single(x => x.Current.AutomationId.Equals("Appid: " + path, StringComparison.OrdinalIgnoreCase));
            var box = peer.Current.BoundingRectangle;
            point = new((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2));
            void Guard()
            {
                if (source.HasExited || audio.HasExited || !Win.GetCursorPos(out var current) || current != point || Resolver.Resolve(point)?.Path != path) throw new Exception("fixture not under pointer");
            }
            SetCursorPos(point.X, point.Y);
            Guard();
            int expected = level;
            if (!closeSource)
            {
                var before = GetForegroundWindow();
                mouse_event(0x800, 0, 0, level > 50 ? -120 : 120, 0);
                var snapshot = wait(s => s.Find(path) is { } a && a.Level != level);
                if (before != GetForegroundWindow()) throw new Exception("wheel changed foreground");
                Console.WriteLine($"PASS live wheel {level} -> {snapshot.Find(path)!.Level} and focus");
                expected = snapshot.Find(path)!.Level;
            }
            Guard();
            var modifier = (byte)Preferences.Load().Modifier;
            if (GetAsyncKeyState(modifier) < 0) throw new Exception("modifier held");
            keybd_event(modifier, 0, 0, 0);
            try
            {
                Thread.Sleep(65); Guard(); if (GetAsyncKeyState(modifier) >= 0) throw new Exception("modifier unavailable");
                mouse_event(8, 0, 0, 0, 0); Thread.Sleep(75); mouse_event(16, 0, 0, 0, 0); Thread.Sleep(50);
            }
            finally { keybd_event(modifier, 0, 2, 0); }
            var h = WaitWindow(() => Win.IsWindowVisible(Find("GlassKit023")) ? Find("GlassKit023") : 0);
            Thread.Sleep(350);
            var slider = AutomationElement.FromHandle(h).FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider));
            var value = ((RangeValuePattern)slider.GetCurrentPattern(RangeValuePattern.Pattern)).Current.Value;
            if (value != expected) throw new Exception("wrong control");
            Console.WriteLine($"PASS live popup level {value}, foreground={GetForegroundWindow() == h}");
            if (closeSource)
            {
                source.StandardInput.Close();
                WaitWindow(() => Win.IsWindowVisible(h) ? 0 : 1);
                Console.WriteLine("PASS closed source with panel visible");
                return;
            }
            keybd_event(27, 0, 0, 0); Thread.Sleep(65); keybd_event(27, 0, 2, 0);
            WaitWindow(() => Win.IsWindowVisible(h) ? 0 : 1);
            Console.WriteLine("PASS Escape");
            using (var second = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false })!)
                if (!second.WaitForExit(3000) || second.ExitCode != 0) throw new Exception("second instance");
            WaitWindow(() => Win.IsWindowVisible(h) ? h : 0);
            Console.WriteLine("PASS second instance opened mixer");
            Thread.Sleep(320);
            nint fixture = 0;
            Win.EnumWindows((w, _) =>
            {
                Win.GetWindowThreadProcessId(w, out int owner);
                if (owner != source.Id || !Win.IsWindowVisible(w)) return true;
                fixture = w; return false;
            }, 0);
            if (fixture == 0 || !Win.GetWindowRect(fixture, out var bounds)) throw new Exception("fixture window");
            point = new((bounds.Left + bounds.Right) / 2, (bounds.Top + bounds.Bottom) / 2);
            if (!SetCursorPos(point.X, point.Y) || Win.GetAncestor(Win.WindowFromPoint(point), 2) != fixture) throw new Exception("fixture obscured");
            mouse_event(2, 0, 0, 0, 0); Thread.Sleep(60); mouse_event(4, 0, 0, 0, 0);
            WaitWindow(() => Win.IsWindowVisible(h) ? 0 : 1);
            Console.WriteLine("PASS outside click");
        }
        finally
        {
            if (Win.GetCursorPos(out var last) && last == point) SetCursorPos(original.X, original.Y);
            var tray = Tray(); Win.GetWindowThreadProcessId(tray, out int pid);
            if (pid == audio.Id) Win.PostMessage(tray, 16, 0, 0);
            if (!audio.WaitForExit(5000) || audio.ExitCode != 0) throw new Exception("Audio exit");
        }
    }
}
