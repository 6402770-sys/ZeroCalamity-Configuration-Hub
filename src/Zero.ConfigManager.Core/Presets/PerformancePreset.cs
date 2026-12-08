using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Presets;

public sealed record PresetOverride(string Mod, string Config, string Key, JsonNode? Value)
{
    public SettingRef Ref => new(Mod, Config, Key);
}

public sealed record PerformancePreset
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Hardware { get; init; } = "";
    public string VisualSummary { get; init; } = "";
    public string Tradeoffs { get; init; } = "";
    public IReadOnlyList<PresetOverride> Overrides { get => field ?? []; init; }
}
