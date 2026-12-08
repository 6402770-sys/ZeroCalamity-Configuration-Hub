using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.Infrastructure;

/// <summary>Human-readable text for setting values (previews, review dialog, reset tooltips).</summary>
public static class SettingValueFormatter
{
    public static string Format(RegistrySetting setting, JsonNode? value)
    {
        if (value is null) return "unknown";
        if (!SettingValueConverter.TryFromJson(setting, value, out var typed)) return value.ToJsonString();
        switch (setting.Type)
        {
            case SettingType.Bool:
                return typed is true ? "On" : "Off";
            case SettingType.Int:
                return typed is long l ? NumberFormat.Format(l, true) : value.ToJsonString();
            case SettingType.Float:
                return typed is double d ? NumberFormat.Format(d) : value.ToJsonString();
            case SettingType.Enum:
            case SettingType.String:
                foreach (var option in setting.Options)
                    if (option.Value is not null && SettingValueConverter.ValuesEqual(setting, option.Value, value))
                        return option.Label;
                return typed is string s ? (s.Length == 0 ? "(empty)" : s) : typed?.ToString() ?? "unknown";
        }
        return value.ToJsonString();
    }

    public static string FormatDefault(RegistrySetting setting)
        => setting.DefaultKnown ? Format(setting, SettingValueConverter.DefaultNode(setting) ?? JsonValue.Create(""))
                                : "unknown";
}
