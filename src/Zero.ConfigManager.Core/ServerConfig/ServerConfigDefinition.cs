using System.Globalization;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>
/// The embedded ZERO server-side configuration: the compact registry of the managed ServerSide configs plus the
/// desired state (<c>server-config.json</c>), validated against each other once at load time.
/// </summary>
public sealed class ServerConfigDefinition
{
    public const string DesiredResourceName = "Zero.ConfigManager.Core.Data.server-config.json";

    private ServerConfigDefinition(ServerConfigMetadata metadata, DesiredServerConfig desired, ServerConfigValidation validation)
    {
        Metadata = metadata;
        Desired = desired;
        Validation = validation;
    }

    public ServerConfigMetadata Metadata { get; }

    public DesiredServerConfig Desired { get; }

    public ServerConfigValidation Validation { get; }

    /// <summary>False when the embedded desired state does not validate against the registry (a build problem, never a user problem).</summary>
    public bool IsValid => Validation.IsValid;

    /// <summary>Internal names of every mod that owns a managed server config (for display and tests).</summary>
    public IEnumerable<string> ManagedMods => Metadata.ManagedServerConfigs.Select(c => c.Mod).Distinct(StringComparer.Ordinal);

    /// <summary>Loads the data embedded in this assembly.</summary>
    public static ServerConfigDefinition LoadEmbedded()
        => From(ServerRegistryFormat.LoadEmbedded(), DesiredServerConfig.Parse(ServerRegistryFormat.ReadResource(DesiredResourceName), "embedded"));

    public static ServerConfigDefinition From(ServerConfigMetadata metadata, DesiredServerConfig desired)
        => new(metadata, desired, desired.Validate(metadata));

    /// <summary>Short Spanish reason for a key (from <c>_reasons</c>), or null.</summary>
    public string? ReasonFor(string group, string path)
        => Desired.Reasons.TryGetValue(group, out var map) && map.TryGetValue(path, out var reason) ? reason : null;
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
