namespace Zero.ConfigManager.Core.Discovery;

/// <summary>
/// Shared, mutable view of where tModLoader lives. Updated by <see cref="DiscoveryService"/> (or set directly in
/// tests); read by the config store, backups, transactions and the process monitor.
/// </summary>
public sealed class TmlEnvironment
{
    private volatile string? _installDir;
    private volatile string? _saveDir;
    private volatile string? _modConfigsDir;

    public event EventHandler? Changed;

    public string? InstallDir => _installDir;
    public string? SaveDir => _saveDir;
    public string? ModConfigsDir => _modConfigsDir;

    public void Set(string? installDir, string? saveDir, string? modConfigsDir)
    {
        _installDir = installDir;
        _saveDir = saveDir;
        _modConfigsDir = modConfigsDir;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Convenience for tests/tools: sets only the ModConfigs directory.</summary>
    public static TmlEnvironment ForModConfigs(string modConfigsDir)
    {
        var env = new TmlEnvironment();
        env.Set(null, null, modConfigsDir);
        return env;
    }

    public string RequireModConfigsDir()
        => _modConfigsDir ?? throw new InvalidOperationException("The tModLoader ModConfigs folder is not known yet.");
}
