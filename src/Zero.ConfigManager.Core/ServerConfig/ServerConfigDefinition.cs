using System.Globalization;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>
/// The embedded ZERO server-side configuration: the compact registry of the managed ServerSide configs plus the
/// server presets (<c>server-config/presets/*.json</c>), each validated against the registry once at load time.
/// </summary>
public sealed class ServerConfigDefinition
{
    /// <summary>Logical-name prefix of the embedded preset files (<c>…server-presets.&lt;id&gt;.json</c>).</summary>
    public const string PresetResourcePrefix = "Zero.ConfigManager.Core.Data.server-presets.";

    /// <summary>The preset the tool and the app use when none is named: the modpack's decided state.</summary>
    public const string DefaultPresetId = "standard";

    private ServerConfigDefinition(ServerConfigMetadata metadata, IReadOnlyList<ServerPreset> presets, IReadOnlyList<string> errors)
    {
        Metadata = metadata;
        Presets = presets;
        Errors = errors;
    }

    public ServerConfigMetadata Metadata { get; }

    /// <summary>Every preset, in page order (RELAXED, STANDARD, CHALLENGE).</summary>
    public IReadOnlyList<ServerPreset> Presets { get; }

    /// <summary>Problems of the embedded data (a build problem, never a user problem); empty when everything validates.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>False when a preset does not validate against the registry or the presets are inconsistent.</summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>The default preset (STANDARD), or the first one when no preset has that id.</summary>
    public ServerPreset DefaultPreset => FindPreset(DefaultPresetId) ?? Presets[0];

    public ServerPreset? FindPreset(string? id)
        => id is null ? null : Presets.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Internal names of every mod that owns a managed server config (for display and tests).</summary>
    public IEnumerable<string> ManagedMods => Metadata.ManagedServerConfigs.Select(c => c.Mod).Distinct(StringComparer.Ordinal);

    /// <summary>Loads the registry and the presets embedded in this assembly.</summary>
    public static ServerConfigDefinition LoadEmbedded()
    {
        var names = typeof(ServerConfigDefinition).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(PresetResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        return From(ServerRegistryFormat.LoadEmbedded(),
            names.Select(n => DesiredServerConfig.Parse(ServerRegistryFormat.ReadResource(n), n[PresetResourcePrefix.Length..])));
    }

    /// <summary>A definition with a single preset (tests and tools that work with one file).</summary>
    public static ServerConfigDefinition From(ServerConfigMetadata metadata, DesiredServerConfig desired)
        => From(metadata, [desired]);

    public static ServerConfigDefinition From(ServerConfigMetadata metadata, IEnumerable<DesiredServerConfig> desired)
    {
        var presets = desired.Select(d => ServerPreset.Create(metadata, d)).OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
        var errors = new List<string>();
        if (presets.Count == 0) errors.Add("There are no server presets.");
        foreach (var p in presets)
        {
            errors.AddRange(p.Validation.Errors.Select(e => $"[{p.Id}] {e}"));
            var source = p.Desired.SourcePath;
            if (!source.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue; // a preset built in code (tests)
            if (p.Description.Length == 0 || p.Intent.Length == 0) errors.Add($"[{p.Id}] _meta needs a description and an intent.");
            if (!string.Equals(Path.GetFileNameWithoutExtension(source), p.Id, StringComparison.OrdinalIgnoreCase))
                errors.Add($"[{p.Id}] _meta.id does not match the file name '{Path.GetFileName(source)}'.");
        }
        foreach (var dup in presets.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"Duplicate server preset id '{dup.Key}'.");
        return new ServerConfigDefinition(metadata, presets, errors);
    }
}

/// <summary>Human-readable values of server config members (UI text; Core has no UI types).</summary>
public static class ServerValueFormatter
{
    public static string Format(ServerMemberMeta member, JsonNode? value)
    {
        if (value is not JsonValue v) return value is null ? "?" : value.ToJsonString();
        switch (member.Kind)
        {
            case ServerValueKind.Bool when v.TryGetValue<bool>(out var b):
                return b ? "On" : "Off";
            case ServerValueKind.Enum:
                if (v.TryGetValue<string>(out var name)) return name;
                if (SettingValueConverter.TryGetInt64(v, out var n))
                    return member.EnumValues.FirstOrDefault(e => e.Value == n)?.Name ?? n.ToString(CultureInfo.InvariantCulture);
                break;
            case ServerValueKind.Float when SettingValueConverter.TryGetDouble(v, out var d):
                return d.ToString("0.###", CultureInfo.InvariantCulture);
            case ServerValueKind.Int when SettingValueConverter.TryGetInt64(v, out var l):
                return l.ToString(CultureInfo.InvariantCulture);
            case ServerValueKind.String when v.TryGetValue<string>(out var s):
                return s;
        }
        return v.ToJsonString();
    }
}
