using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Core.Registry;

public enum SettingType { Bool, Int, Float, Enum, String }

public enum SettingCategory { Graphics, Audio, Interface, Accessibility, Advanced }

/// <summary>One selectable value of an enum / option-string setting. <c>Value</c> is an integer or a string.</summary>
public sealed record SettingOption
{
    public JsonNode? Value { get; init; }
    public string Label { get; init; } = "";
}

public sealed record RegistrySetting
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
    public string? Header { get; init; }
    public SettingCategory Category { get; init; } = SettingCategory.Advanced;
    public IReadOnlyList<SettingCategory> AlsoIn { get => field ?? []; init; }
    public SettingType Type { get; init; }
    public string? ClrType { get; init; }
    public JsonNode? Default { get; init; }
    public bool DefaultKnown { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }
    public double? Step { get; init; }
    public bool Slider { get; init; }
    public IReadOnlyList<SettingOption> Options { get => field ?? []; init; }
    public bool EnumAsString { get; init; }
    public bool ReloadRequired { get; init; }
}

public sealed record RegistryConfig
{
    public string ClassName { get; init; } = "";
    public string FileName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string Scope { get; init; } = "ClientSide";
    public IReadOnlyList<RegistrySetting> Settings { get => field ?? []; init; }
}

public sealed record RegistryMod
{
    public string InternalName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string TestedVersion { get; init; } = "";
    public IReadOnlyList<RegistryConfig> Configs { get => field ?? []; init; }
}

/// <summary>A setting together with the mod/config that own it.</summary>
public sealed record ResolvedSetting(RegistryMod Mod, RegistryConfig Config, RegistrySetting Setting)
{
    public SettingRef Ref => new(Mod.InternalName, Config.ClassName, Setting.Key);
    public string FileName => Config.FileName;
}

public sealed record ResolvedConfig(RegistryMod Mod, RegistryConfig Config);
