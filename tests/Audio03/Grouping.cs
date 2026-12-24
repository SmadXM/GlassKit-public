using System.Windows;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Windows.Automation;
using System.Windows.Threading;
using GlassKit.Audio;
using Win = GlassKit.Audio.Windows;

static class Grouping
{
    [DllImport("user32")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern void mouse_event(uint flags, int x, int y, int data, nuint extra);
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, nuint extra);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    static bool Gestures(Hit fixture)
    {
        if (Win.FindWindowEx(0, 0, "GlassKit.Audio.Tray.1", null) != 0) throw new InvalidOperationException("Run the isolated input check without Glass Audio");
        using var hits = new BlockingCollection<(Hit Target, int Delta)>();
        using var input = new TaskbarInput((target, delta) => hits.Add((target, delta)));
        if (!input.Installed || !Win.GetCursorPos(out var original) || GetAsyncKeyState(17) < 0) return false;
        var point = fixture.Anchor;
        try
        {
            if (!SetCursorPos(point.X, point.Y) || Resolver.Resolve(point) != fixture) return false;
            mouse_event(0x800, 0, 0, 120, 0);
            if (!hits.TryTake(out var wheel, 1600) || wheel.Target != fixture || wheel.Delta != 120) return false;
            Console.WriteLine("PASS wheel hook on grouped fixture");
            if (!Win.GetCursorPos(out var current) || current != point || Resolver.Resolve(point) != fixture) return false;
            keybd_event(17, 0, 0, 0);
            try { Thread.Sleep(70); if (GetAsyncKeyState(17) >= 0 || !Win.GetCursorPos(out current) || current != point) return false; mouse_event(8, 0, 0, 0, 0); Thread.Sleep(70); mouse_event(16, 0, 0, 0, 0); Thread.Sleep(50); }
            finally { keybd_event(17, 0, 2, 0); }
            if (!hits.TryTake(out var click, 1600) || click.Target != fixture || click.Delta != 0) return false;
            Console.WriteLine("PASS Ctrl + right hook on grouped fixture"); return true;
        }
        finally
        {
            if (Win.GetCursorPos(out var last) && last == point) SetCursorPos(original.X, original.Y);
        }
    }
    static Hit? lastFixture;
    static bool Find(string phase)
    {
        Thread.Sleep(1000);
        var taskbar = AutomationElement.FromHandle(Win.FindWindowEx(0, 0, "Shell_TrayWnd", null));
        var peers = taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer"));
        int count = 0;
        foreach (AutomationElement peer in peers)
        {
            var box = peer.Current.BoundingRectangle;
            if (box.IsEmpty) continue;
            var hit = Resolver.Resolve(new((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2)));
            if (hit != null && string.Equals(hit.Path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) { count++; lastFixture = hit; }
            else if (hit == null && peer.Current.AutomationId.Contains("GlassKit")) Console.WriteLine("unresolved fixture");
        }
        Console.WriteLine($"{phase} fixture buttons={count}");
        return count == 1;
    }
    public static int Run(bool gestures)
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        var thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set(); Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.Wait();
        var windows = new List<Window>();
        void Add() => dispatcher!.Invoke(() =>
        {
            var w = new Window { Title = "GlassKit Audio fixture " + windows.Count, Width = 300, Height = 130, ShowActivated = false };
            windows.Add(w); w.Show();
        });
        try
        {
            if (Environment.GetCommandLineArgs().Contains("--adjacent")) { Add(); if(Environment.GetCommandLineArgs().Contains("--probe")&&Find("jump"))Console.WriteLine($"anchor {lastFixture!.Anchor.X} {lastFixture.Anchor.Y}");Console.ReadLine(); return 0; }
            Add(); bool ok = Find("open");
            Add(); ok &= Find("two");
            dispatcher!.Invoke(() => windows.ForEach(w => w.WindowState = WindowState.Minimized));
            ok &= Find("minimized");
            if (gestures && ok) { ok &= Gestures(lastFixture!); if (!ok) Console.WriteLine("FAIL gestures"); }
            var other = System.IO.Path.Combine(AppContext.BaseDirectory, "GlassKit.Check.Group.exe");
            System.IO.File.Copy(Environment.ProcessPath!, other, true);
            using var adjacent = Process.Start(new ProcessStartInfo(other, "--adjacent") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
            try
            {
                ok &= Find("before reorder");
                var start = lastFixture;
                dispatcher.Invoke(() => windows.ForEach(w => w.Hide()));
                Thread.Sleep(650);
                dispatcher.Invoke(() => windows.ForEach(w => w.Show()));
                ok &= Find("after reorder");
                ok &= start?.Anchor != lastFixture?.Anchor;
                Console.WriteLine($"position changed={start?.Anchor != lastFixture?.Anchor}");
            }
            finally { adjacent.StandardInput.Close(); adjacent.WaitForExit(3000); }
            return ok ? 0 : 1;
        }
        finally
        {
            dispatcher!.Invoke(() => windows.ForEach(w => w.Close()));
            dispatcher.InvokeShutdown(); thread.Join();
        }
    }
}
