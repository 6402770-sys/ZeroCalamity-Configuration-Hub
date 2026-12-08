using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.AppData;

/// <summary>Loads (tolerantly) and saves (atomically) settings.json under the app data root.</summary>
public sealed class AppSettingsStore(AppPaths paths, ILogger<AppSettingsStore> logger) : IAppSettingsProvider
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile AppSettings _current = new();

    public AppSettings Current => _current;

    /// <summary>Missing, empty or corrupt files yield defaults; values are clamped to sane ranges.</summary>
    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var loaded = new AppSettings();
            if (File.Exists(paths.SettingsFile))
            {
                try
                {
                    var bytes = await AtomicFile.ReadAllBytesSharedAsync(paths.SettingsFile, ct).ConfigureAwait(false);
                    loaded = JsonSerializer.Deserialize<AppSettings>(bytes, Json) ?? new AppSettings();
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    logger.LogWarning(ex, "settings.json could not be read; using defaults");
                    loaded = new AppSettings();
                }
            }
            _current = Sanitize(loaded);
            return _current;
        }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var clean = Sanitize(settings);
            Directory.CreateDirectory(paths.Root);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(clean, Json);
            await AtomicFile.WriteAsync(paths.SettingsFile, bytes, ct).ConfigureAwait(false);
            _current = clean;
        }
        finally { _gate.Release(); }
    }

    private static AppSettings Sanitize(AppSettings s) => s with
    {
        BackupRetention = Math.Clamp(s.BackupRetention, 1, 10_000),
        ManualSaveDir = string.IsNullOrWhiteSpace(s.ManualSaveDir) ? null : s.ManualSaveDir,
        ManualInstallDir = string.IsNullOrWhiteSpace(s.ManualInstallDir) ? null : s.ManualInstallDir,
    };
}
