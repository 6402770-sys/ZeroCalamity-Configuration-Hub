namespace Zero.ConfigManager.Core.AppData;

/// <summary>
/// Command-line overrides for testing and support: a different app data root and/or a forced save folder.
/// Nothing here is persisted; <see cref="SaveDir"/> wins over the save folder set in Settings.
/// </summary>
public sealed record RuntimeOverrides(string? DataRoot = null, string? SaveDir = null)
{
    public static RuntimeOverrides None { get; } = new();

    public bool IsSandbox => DataRoot is not null || SaveDir is not null;
}
