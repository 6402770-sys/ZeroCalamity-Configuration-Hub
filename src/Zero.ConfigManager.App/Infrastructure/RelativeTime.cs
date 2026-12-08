namespace Zero.ConfigManager.App.Infrastructure;

public static class RelativeTime
{
    public static string Format(DateTimeOffset? when, DateTimeOffset? now = null)
    {
        if (when is null) return "Never";
        var delta = (now ?? DateTimeOffset.UtcNow) - when.Value;
        if (delta < TimeSpan.Zero) delta = TimeSpan.Zero;
        if (delta < TimeSpan.FromMinutes(1)) return "Just now";
        if (delta < TimeSpan.FromHours(1)) return Plural((int)delta.TotalMinutes, "minute");
        if (delta < TimeSpan.FromDays(1)) return Plural((int)delta.TotalHours, "hour");
        if (delta < TimeSpan.FromDays(30)) return Plural((int)delta.TotalDays, "day");
        return when.Value.ToLocalTime().ToString("d MMM yyyy");
    }

    private static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";
}
