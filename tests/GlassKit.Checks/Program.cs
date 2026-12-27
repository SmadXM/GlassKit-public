using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GlassKit.Core;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if(args is ["--audio-lookup",var lookup]){Environment.ExitCode=AudioLookupCheck.Run(lookup);return;}
        if(args is ["--hub-reopen"]){HubReopenCheck.Run().GetAwaiter().GetResult();HubReopenUi.Run();return;}
        if(args is ["--module-startup"]){ModuleStartupCheck.Run().GetAwaiter().GetResult();return;}
        if(args is ["--startup-exit-fixture"]){Environment.ExitCode=23;return;}
        if(args is ["--startup-guard-failure-fixture"]){Environment.ExitCode=3;return;}
        if(args is ["--startup-delayed-exit-fixture"]){Thread.Sleep(800);Environment.ExitCode=23;return;}
        if(args is ["--hub-forward-fixture",var fixturePipe,var flag]){Environment.ExitCode=HubReopenCheck.Send(fixturePipe,flag);return;}
        if(args is ["--shell-modes"]){ShellModeCheck.Run();return;}
        if(args is ["--shell-effective"]){ShellEffectiveCheck.Run();return;}
        if(args is ["--settings-reliability"]){SettingsReliabilityCheck.Run();return;}
        if(args is ["--settings-latency",var fixtureRoot]){SettingsLatencyCheck.Run(fixtureRoot);return;}
        if(args is ["--ux-hub",var ux]){HubFindCheck.Run(ux);return;}
        if(args is ["--optics",var output]){OpticalCheck.Run(output);return;}
        if(args is ["--styles",var folder]){StyleCheck.Run(folder);return;}
        if(args is ["--feature-bundle-meta",var bundle]){FeatureModuleCheck.RunBundle(bundle);return;}
        if(args is ["--feature-old-bundle-reject",var predecessor]){FeatureModuleCheck.RunOldBundle(predecessor);return;}
        if (!Environment.Is64BitProcess || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            throw new PlatformNotSupportedException("Windows 11 x64 required.");

        const string sample = """{"schemaVersion":1,"theme":"System","effects":"Balanced"}""";
        if (AppearanceJson.Read(sample) != Appearance.Default)
            throw new InvalidOperationException("Unexpected defaults.");

        foreach (var theme in Enum.GetValues<Theme>())
        foreach (var effects in Enum.GetValues<Effects>())
        {
            var value = new Appearance(theme, effects);
            if (AppearanceJson.Read(AppearanceJson.Write(value)) != value)
                throw new InvalidOperationException($"Round trip failed for {value}.");
        }
        Console.WriteLine("PASS defaults and 9 appearance combinations");

        Reject<NotSupportedException>(sample.Replace(":1", ":2"));
        Reject<JsonException>("null");
        Reject<JsonException>("{");
        Reject<JsonException>("{}");
        Reject<JsonException>(sample.Replace("System", "unknown"));
        Reject<JsonException>(sample.Replace("\"Balanced\"", "0"));
        Reject<JsonException>(sample.Replace("{", "{\"theme\":\"Light\","));
        Reject<JsonException>(sample.Replace("{", "{\"extra\":true,"));
        Console.WriteLine("PASS 8 rejected documents");

        var label = new TextBlock { Text = "GlassKit", Foreground = Brushes.White };
        label.Measure(new Size(128, 40));
        label.Arrange(new Rect(0, 0, 128, 40));
        var target = new RenderTargetBitmap(128, 40, 96, 96, PixelFormats.Pbgra32);
        target.Render(label);
        var pixels = new int[128 * 40];
        target.CopyPixels(pixels, 128 * 4, 0);
        if (!pixels.Any(pixel => pixel != 0))
            throw new InvalidOperationException("WPF returned a blank frame.");
        Console.WriteLine("PASS x64 WPF offscreen text");
        var panel = new Size(332, 280);
        foreach (var scale in new[] { 1, 1.25, 1.5, 2 })
        foreach (var left in new[] { -1920, 0, 1920 })
        {
            var work = new Rect(left / scale, -50 / scale, 1920 / scale, 1040 / scale);
            foreach (var x in new[] { work.Left, work.Right - 32 })
            foreach (var y in new[] { work.Top, work.Bottom - 32 })
            foreach (var above in new[] { true, false })
            {
                var anchor = new Rect(x, y, 32, 32);
                var result = new Rect(GlassKit.Design.Kit.Place(anchor, panel, work, above), panel);
                if (!work.Contains(result) || result.IntersectsWith(anchor))
                    throw new InvalidOperationException($"Bad placement: {anchor} -> {result} in {work}");
            }
        }
        Console.WriteLine("PASS 96 popup work-area cases");
    }

    private static void Reject<T>(string json) where T : Exception
    {
        try { AppearanceJson.Read(json); }
        catch (T) { return; }
        throw new InvalidOperationException($"Expected {typeof(T).Name} for {json}");
    }
}
