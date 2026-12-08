using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Configs;

public sealed record SettingValidationResult(bool IsValid, string? Error)
{
    public static readonly SettingValidationResult Ok = new(true, null);
    public static SettingValidationResult Fail(string error) => new(false, error);
}

/// <summary>Validates values and changes against the registry (type, range, options, path shape).</summary>
public sealed class SettingValidator(CompatibilityRegistry registry)
{
    /// <summary>Validates a staged change; <paramref name="document"/> (optional) adds the path-shape check.</summary>
    public SettingValidationResult ValidateChange(ConfigChange change, ModConfigDocument? document = null)
    {
        if (!registry.TryResolve(change.Ref, out var resolved))
            return SettingValidationResult.Fail($"'{change.Ref}' is not a setting managed by this app.");

        if (document is { IsCorrupt: true })
            return SettingValidationResult.Fail($"'{document.FileName}' is not valid JSON and will not be modified.");

        if (change.Kind == ChangeKind.Remove) return SettingValidationResult.Ok;

        var valueResult = ValidateValue(resolved.Setting, change.NewValue);
        if (!valueResult.IsValid) return Prefix(resolved, valueResult);

        if (document is not null)
        {
            var conflict = document.FindShapeConflict(resolved.Setting.Key);
            if (conflict is not null)
                return SettingValidationResult.Fail($"{Label(resolved)}: '{conflict}' already exists in {document.FileName} as a non-object, so '{resolved.Setting.Key}' cannot be written.");
            if (document.TryGet(resolved.Setting.Key, out var existing) && existing is JsonObject or JsonArray)
                return SettingValidationResult.Fail($"{Label(resolved)}: '{resolved.Setting.Key}' is an object/array in {document.FileName}; refusing to overwrite it with a value.");
        }
        return SettingValidationResult.Ok;
    }

    /// <summary>Type, finite number, min/max (default always allowed), option membership.</summary>
    public static SettingValidationResult ValidateValue(RegistrySetting setting, JsonNode? value)
    {
        if (value is null) return SettingValidationResult.Fail("A value is required.");
        if (!SettingValueConverter.TryFromJson(setting, value, out var typed))
            return SettingValidationResult.Fail($"Value {Show(value)} is not a valid {Describe(setting)}.");

        // The registry default is always accepted, even outside min..max or the option list.
        if (setting.DefaultKnown && SettingValueConverter.ValuesEqual(setting, value, setting.Default))
            return SettingValidationResult.Ok;

        switch (setting.Type)
        {
            case SettingType.Int or SettingType.Float:
                var number = typed is long l ? l : (double)typed!;
                if (setting.Min is { } min && number < min)
                    return SettingValidationResult.Fail($"Value {Format(number)} is below the minimum {Format(min)}.");
                if (setting.Max is { } max && number > max)
                    return SettingValidationResult.Fail($"Value {Format(number)} is above the maximum {Format(max)}.");
                break;
            case SettingType.Enum:
                if (setting.Options.Count > 0 && !setting.Options.Any(o => OptionMatches(setting, o, typed)))
                    return SettingValidationResult.Fail($"Value {Show(value)} is not one of the allowed options.");
                break;
            case SettingType.String:
                if (setting.Options.Count > 0 && !setting.Options.Any(o => OptionMatches(setting, o, typed)))
                    return SettingValidationResult.Fail($"Value {Show(value)} is not one of the allowed options.");
                break;
        }
        return SettingValidationResult.Ok;
    }

    private static bool OptionMatches(RegistrySetting setting, SettingOption option, object? typed)
    {
        if (option.Value is not JsonValue ov) return false;
        return typed switch
        {
            long l => SettingValueConverter.TryGetInt64(ov, out var x) && x == l,
            string s => ov.GetValueKind() == JsonValueKind.String && ov.TryGetValue(out string? os) && os == s,
            _ => false,
        };
    }

    private static string Describe(RegistrySetting s) => s.Type switch
    {
        SettingType.Bool => "true/false value",
        SettingType.Int => "whole number",
        SettingType.Float => "finite number",
        SettingType.Enum => s.EnumAsString ? "text option" : "numeric option",
        _ => "text value",
    };

    private static string Show(JsonNode node)
    {
        try { return node.ToJsonString(); } catch (ArgumentException) { return "(not a valid JSON number)"; }
    }

    private static string Format(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Label(ResolvedSetting r) => $"{r.Mod.DisplayName} - {r.Setting.Label}";

    private static SettingValidationResult Prefix(ResolvedSetting r, SettingValidationResult inner)
        => SettingValidationResult.Fail($"{Label(r)}: {inner.Error}");
}
