using GlassKit.Audio;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

[DllImport("winmm")] static extern bool PlaySoundW(byte[] wave, nint module, int flags);
if(args is ["--quick-controls"])return QuickControls.Run();
if (args.Contains("--grouping") || args.Contains("--adjacent") && !args.Contains("--source")) return Grouping.Run(args.Contains("--gestures"));
if (args.Contains("--source"))
{
    using var data = new MemoryStream();
    using var w = new BinaryWriter(data);
    w.Write("RIFF"u8); w.Write(16036); w.Write("WAVEfmt "u8); w.Write(16); w.Write(0x10001);
    w.Write(8000); w.Write(16000); w.Write(0x100002); w.Write("data"u8); w.Write(16000); for (int i = 0; i < 8000; i++) w.Write((short)(args.Contains("--tone") ? 50 * Math.Sin(i * Math.PI / 8) : 0));
    var bytes = data.ToArray(); var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
    try
    {
        if (!PlaySoundW(bytes, 0, 15)) return 2;
        Console.WriteLine("ready");
        if (args.Contains("--adjacent")) return Grouping.Run(false);
        while (Console.ReadLine() == "restart")
        {
            PlaySoundW(null!, 0, 0); Thread.Sleep(450);
            if (!PlaySoundW(bytes, 0, 15)) return 3;
        }
    }
    finally { PlaySoundW(null!, 0, 0); pin.Free(); }
    return 0;
}
static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
string chrome = @"C:\Test\chrome.exe";
Check(Resolver.Match("Chrome", [(chrome, "", ""), (chrome, "", "")]) == chrome, "group");
Check(Resolver.Match("Chrome", [(chrome, "", ""), (@"D:\Test\chrome.exe", "", "")]) == null, "ambiguous");
Check(Resolver.Match("unknown", [(chrome, "", "")]) == null, "unknown");
Check(new Preferences { Excluded = ["CHROME.exe"] }.Excludes(chrome), "excluded");
using var q = new BlockingCollection<Snapshot>();
using var engine = new Engine(q.Add);
Snapshot Wait(Func<Snapshot, bool> condition)
{
    var watch = Stopwatch.StartNew();
    while (watch.ElapsedMilliseconds < 8000) if (q.TryTake(out var snapshot, 250) && condition(snapshot)) return snapshot;
    throw new Exception("Timed out waiting for Core Audio");
}
var initial = Wait(s => s.Outputs.Length > 0);
Console.WriteLine($"sessions {initial.Apps.Length} endpoints {initial.Outputs.Length} {initial.Error}");
if(args.Contains("--player"))return PlayerRoute.Run(initial,args[Array.IndexOf(args,"--player")+1]);
if (args.Contains("--taskbar"))
{
    var taskbar = AutomationElement.FromHandle(GlassKit.Audio.Windows.FindWindowEx(0, 0, "Shell_TrayWnd", null));
    var peers = taskbar.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer"));
    int matches = 0, closed = 0;
    foreach (AutomationElement peer in peers)
    {
        var box = peer.Current.BoundingRectangle;
        if (box.IsEmpty) continue;
        var pt = new GlassKit.Audio.Point((int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2));
        var hit = Resolver.Resolve(pt);
        var match = initial.Find(hit?.Path);
        string path = peer.Current.AutomationId.StartsWith("Appid: ") ? Resolver.Expand(peer.Current.AutomationId[7..]) : "";
        if (Path.IsPathFullyQualified(path) && File.Exists(path) && !Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)).Any())
        {
            Check(hit == null, "pinned inactive rejected"); closed++;
        }
        if (match != null) { matches++; Console.WriteLine($"resolved {match.Name} streams {match.Count}"); }
        else if (peer.Current.AutomationId is "Appid: Chrome" or "Appid: MSEdge" or "Appid: Spotify" or "Appid: com.squirrel.Discord.Discord") Console.WriteLine($"unmatched {peer.Current.AutomationId}");
    }
    Console.WriteLine($"buttons {peers.Count}, with audio {matches}, inactive verified {closed}");
    return matches > 0 ? 0 : 1;
}
if (!args.Contains("--integration")) return 0;
string dir = AppContext.BaseDirectory;
string SpawnPath(string name) => Path.Combine(dir, "GlassKit.Check." + name + ".exe");
string a = SpawnPath("Left"), b = SpawnPath("Right");
bool physical = args.Contains("--physical");
bool live = args.Contains("--live");
Process Spawn(string path)
{
    File.Copy(Environment.ProcessPath!, path, true);
    return Process.Start(new ProcessStartInfo(path, physical && path == a ? "--source --tone" : live && path == a ? "--source --adjacent" : "--source") { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true })!;
}
var left = Spawn(a);
using var right = Spawn(b);
try
{
    var snapshot = Wait(s => s.Find(a)?.Playing == true && s.Find(b)?.Playing == true);
    var first = snapshot.Find(a)!; var other = snapshot.Find(b)!;
    bool Same(Snapshot s) => s.Find(b) is { } x && x.Level == other.Level && x.Muted == other.Muted && x.Preference == other.Preference && s.Default == snapshot.Default;
    bool Valid() => !left.HasExited;
    try
    {
        if (live) Live.Check(args[Array.IndexOf(args, "--live") + 1], a, left, first.Level, Wait);
        foreach (int v in new[] { 0, 100, 37 })
        {
            engine.Apply(a, Valid, level: v);
            Check(Same(Wait(s => s.Find(a)?.Level == v)), "isolated " + v);
        }
        engine.Apply(a, Valid, muted: !first.Muted);
        Check(Same(Wait(s => s.Find(a)?.Muted == !first.Muted)), "mute");
        engine.Apply(a, Valid, muted: false);
        Wait(s => s.Find(a)?.Muted == false);
        if (first.Preference != null && snapshot.Outputs.FirstOrDefault(x => x.Id != snapshot.Default && x.Id != first.Preference && (!physical || x.Form == 9)) is { } output)
        {
            bool Trace(string phase, bool back = false)
            {
                Thread.Sleep(650);
                float origin = Physical.Peak(snapshot.Default, left.Id);
                float destination = Physical.Peak(output.Id, left.Id);
                Console.WriteLine($"{phase} {snapshot.DeviceName(snapshot.Default)}={origin:F7} {output.Name}={destination:F7}");
                return back ? origin > 0 && destination == 0 : destination > 0 && origin == 0;
            }
            if (physical) Check(Trace("initial", true), "signal on default device");
            engine.Apply(a, Valid, route: output.Id);
            var routed = Wait(s => s.Find(a)?.Preference == output.Id || s.Error != "");
            Check(Same(routed) && routed.Find(a)?.Preference == output.Id, "route");
            if (physical)
            {
                bool now = Trace("afterPolicy");
                left.StandardInput.WriteLine("restart"); left.StandardInput.Flush();
                Thread.Sleep(750);
                bool after = Trace("afterRestart");
                Console.WriteLine($"immediate={now} reopened={after}");
                left.StandardInput.Close();
                left.WaitForExit(); left.Dispose();
                Wait(s => s.Find(a) == null);
                left = Spawn(a);
                Wait(s => s.Find(a)?.Playing == true);
                bool restarted = Trace("afterProcessRestart");
                Check(restarted, "signal on new physical endpoint after process restart");
                engine.Refresh();
                var current = Wait(s => s.Find(a)?.Playing == true);
                Console.WriteLine("reported output " + string.Join(", ", current.Find(a)!.Devices.Select(current.DeviceName)));
            }
            engine.Apply(a, Valid, route: "");
            Check(Same(Wait(s => s.Find(a)?.Preference == "")), "default");
            if (physical)
            {
                left.StandardInput.Close();
                left.WaitForExit(); left.Dispose();
                Wait(s => s.Find(a) == null);
                left = Spawn(a);
                Wait(s => s.Find(a)?.Playing == true);
                Check(Trace("restored", true), "return signal to default device");
            }
        }
    }
    finally
    {
        if (first.Preference != null) engine.Apply(a, Valid, route: first.Preference);
        engine.Apply(a, Valid, level: first.Level, muted: first.Muted);
        Wait(s => s.Find(a) is { } x && x.Level == first.Level && x.Muted == first.Muted && x.Preference == first.Preference);
    }
    left.StandardInput.Close();
    Check(Same(Wait(s => s.Find(a) == null)), "exit");
    if (live)
    {
        left.WaitForExit(); left.Dispose(); left = Spawn(a);
        var restarted = Wait(s => s.Find(a)?.Playing == true);
        Live.Check(args[Array.IndexOf(args, "--live") + 1], a, left, restarted.Find(a)!.Level, Wait, true);
    }
}
finally
{
    left.StandardInput.Close(); right.StandardInput.Close();
    left.WaitForExit(3000); left.Dispose(); right.WaitForExit(3000);
}
return 0;
