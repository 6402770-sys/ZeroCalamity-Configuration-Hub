namespace Zero.ConfigManager.Core.AppData;

/// <summary>Locations of the app's own data (never the game's). The root is injectable so tests use temp dirs.</summary>
public sealed class AppPaths
{
    public const string FolderName = "ZeroConfigManager";

    public AppPaths(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }
    public string Backups => Path.Combine(Root, "Backups");
    public string Profiles => Path.Combine(Root, "Profiles");
    public string Logs => Path.Combine(Root, "Logs");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string PendingFile => Path.Combine(Root, "pending.json");

    /// <summary>Default root: %LOCALAPPDATA%\ZeroConfigManager (composition root only; computes a path, touches no disk).</summary>
    public static AppPaths CreateDefault()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
            local = Path.Combine(Path.GetTempPath(), "LocalAppData");
        return new AppPaths(Path.Combine(local, FolderName));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Backups);
        Directory.CreateDirectory(Profiles);
        Directory.CreateDirectory(Logs);
    }
}
