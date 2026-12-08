using System.Globalization;

namespace Zero.ConfigManager.App.Infrastructure;

/// <summary>Number display/parse rules shared by editors and previews (invariant culture, up to 3 decimals).</summary>
public static class NumberFormat
{
    public static string Format(double value, bool isInteger = false)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
        if (isInteger) return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        if (value == 0) return "0";
        var rounded = Math.Round(value, 3);
        return (rounded == 0 ? value.ToString("0.######", CultureInfo.InvariantCulture) : rounded.ToString("0.###", CultureInfo.InvariantCulture));
    }

    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value);
    }
}
