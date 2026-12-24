using System.Text.Json;
using System.Text.Json.Serialization;

namespace GlassKit.Core;

public enum Theme { System, Light, Dark }
public enum Effects { Balanced, Eco, Glass }

public sealed record Appearance(Theme Theme, Effects Effects)
{
    public static Appearance Default { get; } = new(Theme.System, Effects.Balanced);
}

public static class AppearanceJson
{
    private const int Version = 1;

    private sealed record Document(int SchemaVersion, Theme Theme, Effects Effects);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Strict)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter<Theme>(allowIntegerValues: false),
            new JsonStringEnumConverter<Effects>(allowIntegerValues: false)
        }
    };

    public static string Write(Appearance value) =>
        JsonSerializer.Serialize(new Document(Version, value.Theme, value.Effects), Options);

    public static Appearance Read(string json)
    {
        var document = JsonSerializer.Deserialize<Document>(json, Options)
            ?? throw new JsonException("Missing appearance document.");
        if (document.SchemaVersion != Version)
            throw new NotSupportedException($"Unsupported appearance schema {document.SchemaVersion}.");

        return new Appearance(document.Theme, document.Effects);
    }
}
