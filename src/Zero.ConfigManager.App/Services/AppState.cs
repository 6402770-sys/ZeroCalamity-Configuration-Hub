using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Process;

namespace Zero.ConfigManager.App.Services;

/// <summary>
/// The shared, UI-thread view of the app: discovery result, game state, pending count, active preset, counters.
/// Everything here is read by view models; <see cref="AppController"/> keeps it current.
/// </summary>
public sealed partial class AppState : ObservableObject
{
    public const string CustomPresetName = "CUSTOM";

    private readonly ConfigStore _store;
    private readonly PresetEngine _presets;
    private readonly PendingChangeSet _pending;
    private readonly BackupService _backups;
    private readonly IGameProcessMonitor _monitor;
    private readonly ModAvailability _availability;
    private readonly IUiDispatcher _ui;
    private readonly ILogger<AppState> _logger;
    private bool _refreshing;
    private bool _dirty;

    public AppState(ConfigStore store, PresetEngine presets, PendingChangeSet pending, BackupService backups,
        IGameProcessMonitor monitor, ModAvailability availability, IUiDispatcher ui, ILogger<AppState> logger)
    {
        _store = store;
        _presets = presets;
        _pending = pending;
        _backups = backups;
        _monitor = monitor;
        _availability = availability;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Raised on the UI thread after the store, discovery result or derived values changed.</summary>
    public event EventHandler? StoreChanged;

    /// <summary>Raised on the UI thread whenever the pending change set changed.</summary>
    public event EventHandler? PendingChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnvironmentError), nameof(ErrorMessage))]
    private DiscoveryResult? _discoveryResult;

    [ObservableProperty]
    private bool _isGameRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnvironmentError), nameof(ErrorMessage))]
    private bool _isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPending))]
    private int _pendingCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActivePresetName), nameof(IsCustomPreset))]
    private string? _activePresetId;

    [ObservableProperty]
    private int _modifiedCount;

    [ObservableProperty]
    private DateTimeOffset? _lastBackup;

    public bool HasPending => PendingCount > 0;

    public bool IsCustomPreset => ActivePresetId is null;

    public string ActivePresetName => ActivePresetId is null ? CustomPresetName : _presets.Get(ActivePresetId)?.Name ?? ActivePresetId;

    /// <summary>True once loading finished and the ModConfigs folder (or its parent save folder) could not be found.</summary>
    public bool HasEnvironmentError => !IsLoading && DiscoveryResult is not null && DiscoveryResult.ModConfigsDir is null;

    public string? ErrorMessage => HasEnvironmentError
        ? DiscoveryResult!.Problems.FirstOrDefault(p => p.Severity == ProblemSeverity.Error)?.Message
          ?? "The tModLoader save folder was not found."
        : null;

    /// <summary>True when a mod of the registry is reported as missing by the last discovery.</summary>
    public bool IsModMissing(string internalName) => _availability.IsMissing(internalName);

    public void SetGameRunning(bool running) => _ui.Post(() =>
    {
        IsGameRunning = running;
        StoreChanged?.Invoke(this, EventArgs.Empty);
    });

    public void SetDiscovery(DiscoveryResult? result) => _ui.Post(() => DiscoveryResult = result);

    public void SetLoading(bool loading) => _ui.Post(() => IsLoading = loading);

    /// <summary>Cheap sync of the pending count; fires <see cref="PendingChanged"/>.</summary>
    public void SyncPending() => _ui.Post(() =>
    {
        PendingCount = _pending.Count;
        PendingChanged?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>Recomputes counters, the active preset and the last backup, then raises <see cref="StoreChanged"/>.</summary>
    public Task RefreshAsync() => _ui.CheckAccess() ? RefreshCoreAsync() : _ui.InvokeAsync(RefreshCoreAsync);

    private async Task RefreshCoreAsync()
    {
        if (_refreshing)
        {
            _dirty = true;
            return;
        }
        _refreshing = true;
        try
        {
            do
            {
                _dirty = false;
                await ComputeAsync();
            }
            while (_dirty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refreshing the app state failed");
        }
        finally { _refreshing = false; }
    }

    private async Task ComputeAsync()
    {
        var (modified, active) = await Task.Run(() =>
        {
            var count = _store.GetAllEffective().Count(e => e.IsModified && !_availability.IsMissing(e.Resolved.Mod.InternalName));
            return (count, _presets.DetectActive());
        });

        DateTimeOffset? last = null;
        try
        {
            var sets = await _backups.ListAsync();
            if (sets.Count > 0) last = sets[0].CreatedUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not list backups");
        }

        ModifiedCount = modified;
        ActivePresetId = active;
        LastBackup = last;
        PendingCount = _pending.Count;
        IsGameRunning = _monitor.IsGameRunning;
        StoreChanged?.Invoke(this, EventArgs.Empty);
    }
}
