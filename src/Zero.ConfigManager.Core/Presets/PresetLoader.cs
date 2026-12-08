using System.Text.Json;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Presets;

public sealed class PresetLoadException(string message, IReadOnlyList<string> errors, Exception? inner = null)
    : Exception(message, inner)
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>Loads presets.json and verifies every override against the registry.</summary>
public static class PresetLoader
{
    public const string EmbeddedResourceName = "Zero.ConfigManager.Core.Data.presets.json";

    public static IReadOnlyList<PerformancePreset> LoadEmbedded(CompatibilityRegistry registry)
    {
        using var stream = typeof(PresetLoader).Assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new PresetLoadException("Embedded presets resource is missing.", [EmbeddedResourceName]);
        return Load(stream, registry);
    }

    public static IReadOnlyList<PerformancePreset> Load(Stream stream, CompatibilityRegistry registry)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        return Parse(reader.ReadToEnd(), registry);
    }

    public static IReadOnlyList<PerformancePreset> Parse(string json, CompatibilityRegistry registry)
    {
        List<PerformancePreset>? presets;
        try { presets = JsonSerializer.Deserialize<List<PerformancePreset>>(json, RegistryLoader.JsonOptions); }
        catch (JsonException ex) { throw new PresetLoadException("Presets JSON is invalid: " + ex.Message, [ex.Message], ex); }
        if (presets is null) throw new PresetLoadException("Presets JSON is empty.", ["empty document"]);

        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in presets)
        {
            if (string.IsNullOrWhiteSpace(p.Id)) { errors.Add("A preset has no id."); continue; }
            if (!ids.Add(p.Id)) errors.Add($"Duplicate preset '{p.Id}'.");
            var refs = new HashSet<SettingRef>();
            foreach (var o in p.Overrides)
            {
                if (!registry.TryResolve(o.Ref, out var resolved))
                { errors.Add($"Preset '{p.Id}': unknown setting '{o.Ref}'."); continue; }
                if (!refs.Add(o.Ref)) errors.Add($"Preset '{p.Id}': duplicate override '{o.Ref}'.");
                var v = SettingValidator.ValidateValue(resolved.Setting, o.Value);
                if (!v.IsValid) errors.Add($"Preset '{p.Id}': '{o.Ref}': {v.Error}");
            }
        }
        if (errors.Count > 0)
            throw new PresetLoadException($"Presets are invalid ({errors.Count} problem(s)): {errors[0]}", errors);
        return presets;
    }
}
