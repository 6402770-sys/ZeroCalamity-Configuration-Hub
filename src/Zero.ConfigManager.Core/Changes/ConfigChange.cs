using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Changes;

public enum ChangeKind { Set, Remove }

/// <summary>A single staged edit: set a value or remove the property (revert to default).</summary>
public sealed record ConfigChange(SettingRef Ref, ChangeKind Kind, JsonNode? NewValue)
{
    public static ConfigChange Set(SettingRef reference, JsonNode value) => new(reference, ChangeKind.Set, value);

    public static ConfigChange Remove(SettingRef reference) => new(reference, ChangeKind.Remove, null);
}
