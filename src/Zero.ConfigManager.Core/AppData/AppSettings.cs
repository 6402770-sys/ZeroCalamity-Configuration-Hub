namespace Zero.ConfigManager.Core.AppData;

/// <summary>User-level app settings persisted to settings.json.</summary>
public sealed record AppSettings
{
    public string? ManualSaveDir { get; init; }
    public string? ManualInstallDir { get; init; }
    public int BackupRetention { get; init; } = 50;
    public bool ApplyPendingWhenGameCloses { get; init; } = true;
    public string? LastActiveProfileId { get; init; }
}

/// <summary>Gives services read access to the current settings without depending on the store.</summary>
public interface IAppSettingsProvider
{
    AppSettings Current { get; }
}

/// <summary>Fixed settings, handy for tests and tools.</summary>
public sealed class StaticAppSettingsProvider(AppSettings? settings = null) : IAppSettingsProvider
{
    public AppSettings Current { get; set; } = settings ?? new AppSettings();
}
