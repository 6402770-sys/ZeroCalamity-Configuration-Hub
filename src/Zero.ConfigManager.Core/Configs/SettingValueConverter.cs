using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Configs;

/// <summary>
/// Converts between typed CLR values (bool, long, double, string) and JSON nodes per registry type.
/// Canonical CLR forms: bool, long (int and int-enum), double (float), string (string and string-enum).
/// </summary>
public static class SettingValueConverter
{
    private const double FloatTolerance = 1e-6;

    /// <summary>CLR value to JSON. Throws <see cref="ArgumentException"/> when the value does not fit the setting type.</summary>
    public static JsonNode ToJson(RegistrySetting setting, object? value)
    {
        switch (setting.Type)
        {
            case SettingType.Bool when value is bool b:
                return JsonValue.Create(b);
            case SettingType.Int when IsIntegral(value):
                return JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            case SettingType.Float when value is float or double or decimal or sbyte or byte or short or ushort or int or uint or long:
                return JsonValue.Create(NormalizeFloat(value));
            case SettingType.Enum when setting.EnumAsString && value is string es:
                return JsonValue.Create(es);
            case SettingType.Enum when !setting.EnumAsString && IsIntegral(value):
                return JsonValue.Create(Convert.ToInt64(value, CultureInfo.InvariantCulture));
            case SettingType.String when value is string s:
                return JsonValue.Create(s);
        }
        throw new ArgumentException(
            $"Value '{value}' ({value?.GetType().Name ?? "null"}) does not fit setting '{setting.Key}' of type {setting.Type}.");
    }

    /// <summary>JSON to canonical CLR value; false when the node does not have the setting's type.</summary>
    public static bool TryFromJson(RegistrySetting setting, JsonNode? node, out object? value)
    {
        value = null;
        if (node is not JsonValue v) return false;
        switch (setting.Type)
        {
            case SettingType.Bool:
                var kind = v.GetValueKind();
                if (kind is JsonValueKind.True or JsonValueKind.False) { value = kind == JsonValueKind.True; return true; }
                return false;
            case SettingType.Int:
                if (TryGetInt64(v, out var l)) { value = l; return true; }
                return false;
            case SettingType.Float:
                if (TryGetDouble(v, out var d) && double.IsFinite(d)) { value = d; return true; }
                return false;
            case SettingType.Enum:
                if (v.GetValueKind() == JsonValueKind.String && v.TryGetValue(out string? es))
                {
                    if (setting.EnumAsString) { value = es; return true; }
                    if (long.TryParse(es, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) { value = parsed; return true; }
                    return false;
                }
                if (!setting.EnumAsString && TryGetInt64(v, out var el)) { value = el; return true; }
                return false;
            case SettingType.String:
                if (v.GetValueKind() == JsonValueKind.String && v.TryGetValue(out string? s)) { value = s; return true; }
                return false;
        }
        return false;
    }

    /// <summary>The registry default as a JSON node (null when not known or a null string default).</summary>
    public static JsonNode? DefaultNode(RegistrySetting setting)
        => setting.DefaultKnown ? setting.Default?.DeepClone() : null;

    /// <summary>Type-aware equality (floats compare with a tiny tolerance so 1.1999999 equals 1.2).</summary>
    public static bool ValuesEqual(RegistrySetting setting, JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (TryFromJson(setting, a, out var x) && TryFromJson(setting, b, out var y))
        {
            return (x, y) switch
            {
                (double dx, double dy) => Math.Abs(dx - dy) <= FloatTolerance * Math.Max(1.0, Math.Max(Math.Abs(dx), Math.Abs(dy))),
                _ => Equals(x, y),
            };
        }
        return JsonEquals(a, b);
    }

    /// <summary>Structural equality that compares numbers by value regardless of their textual form.</summary>
    public static bool JsonEquals(JsonNode? a, JsonNode? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (a is JsonValue va && b is JsonValue vb)
        {
            var ka = va.GetValueKind();
            if (ka != vb.GetValueKind()) return false;
            return ka switch
            {
                JsonValueKind.Number => TryGetDecimalOrDouble(va, out var na) && TryGetDecimalOrDouble(vb, out var nb) && na == nb,
                JsonValueKind.String => va.TryGetValue(out string? sa) && vb.TryGetValue(out string? sb) && sa == sb,
                _ => true, // true/false/null: kind equality is value equality
            };
        }
        return JsonNode.DeepEquals(a, b);
    }

    public static bool TryGetInt64(JsonValue v, out long result)
    {
        result = 0;
        if (v.GetValueKind() != JsonValueKind.Number) return false;
        if (v.TryGetValue(out long l)) { result = l; return true; }
        if (v.TryGetValue(out int i)) { result = i; return true; }
        if (v.TryGetValue(out short sh)) { result = sh; return true; }
        if (v.TryGetValue(out byte by)) { result = by; return true; }
        if (v.TryGetValue(out sbyte sb)) { result = sb; return true; }
        if (v.TryGetValue(out ushort us)) { result = us; return true; }
        if (v.TryGetValue(out uint ui)) { result = ui; return true; }
        if (v.TryGetValue(out ulong ul) && ul <= long.MaxValue) { result = (long)ul; return true; }
        if (v.TryGetValue(out decimal m) && decimal.Truncate(m) == m && m >= long.MinValue && m <= long.MaxValue) { result = (long)m; return true; }
        if (v.TryGetValue(out double d) && double.IsFinite(d) && Math.Truncate(d) == d && Math.Abs(d) < 9.2e18) { result = (long)d; return true; }
        return false;
    }

    public static bool TryGetDouble(JsonValue v, out double result)
    {
        result = 0;
        if (v.GetValueKind() != JsonValueKind.Number) return false;
        if (v.TryGetValue(out double d)) { result = d; return true; }
        if (v.TryGetValue(out float f)) { result = NormalizeFloat(f); return true; }
        if (v.TryGetValue(out decimal m)) { result = (double)m; return true; }
        if (TryGetInt64(v, out var l)) { result = l; return true; }
        return false;
    }

    private static bool TryGetDecimalOrDouble(JsonValue v, out double result) => TryGetDouble(v, out result);

    /// <summary>
    /// Removes float-widening noise: a float 0.35f (0.3499999940395355 as double) becomes 0.35.
    /// Genuine doubles (not exactly representable as float) pass through unchanged.
    /// </summary>
    public static double NormalizeFloat(object? value)
    {
        var d = value switch
        {
            float f => (double)f,
            double dd => dd,
            decimal m => (double)m,
            _ => Convert.ToDouble(value, CultureInfo.InvariantCulture),
        };
        if (!double.IsFinite(d)) return d;
        var asFloat = (float)d;
        if (asFloat is not (float.PositiveInfinity or float.NegativeInfinity) && (double)asFloat == d)
            return double.Parse(asFloat.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return d;
    }

    private static bool IsIntegral(object? v) => v is sbyte or byte or short or ushort or int or uint or long;
}
