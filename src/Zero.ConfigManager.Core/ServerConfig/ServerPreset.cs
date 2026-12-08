using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>
/// One server preset: a complete desired state (<see cref="DesiredServerConfig"/>) plus the descriptive
/// <c>_meta</c> (id, name, Spanish description, intent, comfort level). Every preset is declarative over the
/// SAME set of managed configs, so switching presets is deterministic.
/// </summary>
public sealed class ServerPreset
{
    /// <summary>Number of segments of the "comfort" meter shown on the cards.</summary>
    public const int ComfortSegments = 3;

    private ServerPreset(string id, string name, string description, string intent, int comfortLevel, int order,
        DesiredServerConfig desired, ServerConfigValidation validation)
    {
        Id = id;
        Name = name;
        Description = description;
        Intent = intent;
        ComfortLevel = comfortLevel;
        Order = order;
        Desired = desired;
        Validation = validation;
    }

    /// <summary>Stable lowercase id (<c>relaxed</c>, <c>standard</c>, <c>challenge</c>); also the file name of the preset.</summary>
    public string Id { get; }

    /// <summary>Display name in capitals (also used in the backup reason).</summary>
    public string Name { get; }

    /// <summary>One-line Spanish description for the card.</summary>
    public string Description { get; }

    /// <summary>Spanish summary of what the preset does and why.</summary>
    public string Intent { get; }

    /// <summary>1 (fewest conveniences) to <see cref="ComfortSegments"/> (most comfortable).</summary>
    public int ComfortLevel { get; }

    /// <summary>Position on the page (RELAXED, STANDARD, CHALLENGE).</summary>
    public int Order { get; }

    public DesiredServerConfig Desired { get; }

    public ServerConfigValidation Validation { get; }

    public bool IsValid => Validation.IsValid;

    /// <summary>Short Spanish reason for a key (from <c>_reasons</c>), or null.</summary>
    public string? ReasonFor(string group, string path)
        => Desired.Reasons.TryGetValue(group, out var map) && map.TryGetValue(path, out var reason) ? reason : null;

    /// <summary>The value this preset writes for <paramref name="group"/>/<paramref name="path"/> (null when the key stays at its default).</summary>
    public JsonNode? ValueFor(string group, string path)
        => Validation.Resolved.TryGetValue(group, out var list) ? list.FirstOrDefault(e => e.Path == path).Value : null;

    /// <summary>Builds a preset from its desired file; missing <c>_meta</c> descriptors get lenient defaults (id <c>standard</c>).</summary>
    public static ServerPreset Create(ServerConfigMetadata metadata, DesiredServerConfig desired)
    {
        var meta = desired.Meta;
        var id = Text(meta, "id") is { Length: > 0 } given ? given : ServerConfigDefinition.DefaultPresetId;
        var name = Text(meta, "name") is { Length: > 0 } n ? n : id.ToUpperInvariant();
        var comfort = Math.Clamp(Int(meta, "comfort", 2), 1, ComfortSegments);
        return new ServerPreset(id, name, Text(meta, "description"), Text(meta, "intent"), comfort, Int(meta, "order", 100),
            desired, desired.Validate(metadata));
    }

    private static string Text(JsonObject meta, string key)
        => meta[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static int Int(JsonObject meta, string key, int fallback)
        => meta[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
}
