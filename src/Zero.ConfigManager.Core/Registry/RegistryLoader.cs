using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Core.Registry;

public sealed class RegistryLoadException(string message, IReadOnlyList<string> errors, Exception? inner = null)
    : Exception(message, inner)
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>Loads and consistency-checks the registry JSON (embedded resource, stream, file or string).</summary>
public static class RegistryLoader
{
    public const string EmbeddedResourceName = "Zero.ConfigManager.Core.Data.registry.json";
    public const int SupportedSchemaVersion = 1;

    internal static readonly JsonSerializerOptions JsonOptions = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    public static CompatibilityRegistry LoadEmbedded()
    {
        using var stream = typeof(RegistryLoader).Assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new RegistryLoadException("Embedded registry resource is missing.", [EmbeddedResourceName]);
        return Load(stream);
    }

    public static CompatibilityRegistry Load(Stream stream)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        return Parse(reader.ReadToEnd());
    }

    public static async Task<CompatibilityRegistry> LoadFromFileAsync(string path, CancellationToken ct = default)
        => Parse(await File.ReadAllTextAsync(path, ct).ConfigureAwait(false));

    public static CompatibilityRegistry Parse(string json)
    {
        CompatibilityRegistry? registry;
        try { registry = JsonSerializer.Deserialize<CompatibilityRegistry>(json, JsonOptions); }
        catch (JsonException ex) { throw new RegistryLoadException("Registry JSON is invalid: " + ex.Message, [ex.Message], ex); }
        if (registry is null)
            throw new RegistryLoadException("Registry JSON is empty.", ["empty document"]);

        var errors = Validate(registry);
        if (errors.Count > 0)
            throw new RegistryLoadException($"Registry is inconsistent ({errors.Count} problem(s)): {errors[0]}", errors);
        return registry;
    }

    /// <summary>Returns every consistency problem found (empty = consistent).</summary>
    public static IReadOnlyList<string> Validate(CompatibilityRegistry registry)
    {
        var errors = new List<string>();
        if (registry.SchemaVersion != SupportedSchemaVersion)
            errors.Add($"Unsupported schemaVersion {registry.SchemaVersion} (expected {SupportedSchemaVersion}).");
        if (string.IsNullOrWhiteSpace(registry.ModpackId))
            errors.Add("modpackId is missing.");

        var modNames = new HashSet<string>(StringComparer.Ordinal);
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in registry.Mods)
        {
            if (string.IsNullOrWhiteSpace(mod.InternalName)) { errors.Add("A mod has no internalName."); continue; }
            if (!modNames.Add(mod.InternalName)) errors.Add($"Duplicate mod '{mod.InternalName}'.");

            var classNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var config in mod.Configs)
            {
                var cfg = $"{mod.InternalName}/{config.ClassName}";
                if (string.IsNullOrWhiteSpace(config.ClassName)) { errors.Add($"Mod '{mod.InternalName}' has a config without className."); continue; }
                if (!classNames.Add(config.ClassName)) errors.Add($"Duplicate config '{cfg}'.");
                if (string.IsNullOrWhiteSpace(config.FileName)
                    || config.FileName != Path.GetFileName(config.FileName)
                    || !config.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"Config '{cfg}' has an invalid fileName '{config.FileName}'.");
                else if (!fileNames.Add(config.FileName))
                    errors.Add($"Duplicate config file name '{config.FileName}'.");
                if (!string.Equals(config.Scope, "ClientSide", StringComparison.OrdinalIgnoreCase))
                    errors.Add($"Config '{cfg}' has scope '{config.Scope}'; only ClientSide configs are allowed.");

                ValidateSettings(cfg, config, errors);
            }
        }
        return errors;
    }

    private static void ValidateSettings(string cfg, RegistryConfig config, List<string> errors)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in config.Settings)
        {
            var id = $"{cfg}/{s.Key}";
            if (string.IsNullOrWhiteSpace(s.Key) || s.Key.StartsWith('.') || s.Key.EndsWith('.') || s.Key.Contains(".."))
            { errors.Add($"Setting '{id}' has an invalid key."); continue; }
            if (!keys.Add(s.Key)) errors.Add($"Duplicate setting '{id}'.");

            if (s.Min is { } min && s.Max is { } max && min > max)
                errors.Add($"Setting '{id}' has min {min} greater than max {max}.");
            if ((s.Min is not null || s.Max is not null) && s.Type is not (SettingType.Int or SettingType.Float))
                errors.Add($"Setting '{id}' has min/max but type {s.Type}.");

            if (s.Type is SettingType.Enum or SettingType.String)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var opt in s.Options)
                {
                    if (!IsTypeValidOption(s, opt.Value))
                        errors.Add($"Setting '{id}' has an option value {opt.Value?.ToJsonString() ?? "null"} that does not match type {s.Type}{(s.EnumAsString ? " (string enum)" : "")}.");
                    else if (!seen.Add(opt.Value!.ToJsonString()))
                        errors.Add($"Setting '{id}' has a duplicate option value {opt.Value.ToJsonString()}.");
                }
                if (s.Type == SettingType.Enum && s.Options.Count == 0)
                    errors.Add($"Setting '{id}' is an enum without options.");
            }
            else if (s.Options.Count > 0)
                errors.Add($"Setting '{id}' has options but type {s.Type}.");

            if (s.DefaultKnown && !IsTypeValidDefault(s))
                errors.Add($"Setting '{id}' has a default {s.Default?.ToJsonString() ?? "null"} that does not match type {s.Type}.");
        }

        // A key must not be a path prefix of another key (a and a.b would conflict in the JSON document).
        foreach (var k in keys)
            foreach (var other in keys)
                if (other.Length > k.Length && other.StartsWith(k + ".", StringComparison.Ordinal))
                    errors.Add($"Setting '{cfg}/{k}' conflicts with nested setting '{other}'.");
    }

    private static bool IsTypeValidOption(RegistrySetting s, JsonNode? value)
        => s.Type switch
        {
            SettingType.Enum when !s.EnumAsString => value is JsonValue v && SettingValueConverter.TryGetInt64(v, out _),
            _ => value is JsonValue v && v.GetValueKind() == JsonValueKind.String,
        };

    private static bool IsTypeValidDefault(RegistrySetting s)
    {
        var d = s.Default;
        if (d is null) return s.Type == SettingType.String; // CLR default of a string member
        if (d is not JsonValue v) return false;
        return s.Type switch
        {
            SettingType.Bool => v.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
            SettingType.Int => SettingValueConverter.TryGetInt64(v, out _),
            SettingType.Float => SettingValueConverter.TryGetDouble(v, out var x) && double.IsFinite(x),
            SettingType.Enum => s.EnumAsString ? v.GetValueKind() == JsonValueKind.String : SettingValueConverter.TryGetInt64(v, out _),
            SettingType.String => v.GetValueKind() == JsonValueKind.String,
            _ => false,
        };
    }
}
