using GlassKit.Core;
using Microsoft.Win32;
using System.Text.Json;

namespace GlassKit.Audio;

enum TaskbarMode { Separate, JumpList, WheelOnly }
sealed record Preferences
{
    [System.Text.Json.Serialization.JsonIgnore] public GlassStyle Material {get;init;}
    public int Version { get; init; } = 1;
    public Theme Theme { get; init; } = Theme.System;
    public Effects Effects { get; init; } = Effects.Glass;
    public int Step { get; init; } = 2;
    public TaskbarMode Mode {get;init;}=TaskbarMode.Separate;
    public bool? Separate { get; init; }
    public bool? Context { get; init; }
    public bool Hover { get; init; }
    public bool Wheel { get; init; } = true;
    public bool Feedback { get; init; } = true;
    public int Delay { get; init; } = 450;
    public bool UseSeparate => Separate ?? Mode == TaskbarMode.Separate;
    public bool UseContext => Context ?? Mode == TaskbarMode.JumpList;
    public int Modifier { get; init; } = 17;
    public bool Motion { get; init; } = true;
    public string[] Excluded { get; init; } = [];
    public bool Excludes(string path) => Excluded.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
    static readonly string FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassKit", "modules", "audio", "settings.json");
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Command => $"\"{Environment.ProcessPath}\" --background";
    public static bool AutoStart => string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, "GlassAudio", null) as string, Command, StringComparison.OrdinalIgnoreCase);
    public static void Register(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("GlassAudio", Command);
        else if (AutoStart) key.DeleteValue("GlassAudio", false);
    }
    public static Preferences Load()
    {
        try
        {
            if (File.Exists(FileName) && JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName)) is { Version: 1, Step: >= 1 and <= 20, Modifier: 16 or 17 or 18, Excluded: not null } p &&
               Enum.IsDefined(p.Mode) && Enum.IsDefined(p.Theme) && Enum.IsDefined(p.Effects) && p.Excluded.All(x => !string.IsNullOrWhiteSpace(x))) return p with { Delay = Math.Clamp(p.Delay, 300, 900) };
        }
        catch (Exception) { }
        return new();
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        var tmp = FileName + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this)); File.Move(tmp, FileName, true);
    }
}
