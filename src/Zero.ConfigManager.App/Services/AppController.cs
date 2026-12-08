using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Services;

/// <summary>
/// Startup orchestration and the single place where Core events are marshalled to the UI thread:
/// settings, discovery, config load, game monitor, config watcher, deferred apply, first-run snapshot.
/// </summary>
public sealed class AppController : IDisposable
{
    private readonly AppSettingsStore _settings;
    private readonly DiscoveryService _discovery;
    private readonly TmlEnvironment _environment;
    private readonly ModAvailability _availability;
    private readonly ConfigStore _store;
    private readonly CompatibilityRegistry _registry;
    private readonly IGameProcessMonitor _monitor;
    private readonly ConfigWatcher _watcher;
    private readonly DeferredApplyCoordinator _deferred;
    private readonly ConfigTransactionService _transaction;
    private readonly PendingChangeSet _pending;
    private readonly PendingChangePersistence _persistence;
    private readonly BackupService _backups;
    private readonly AppState _state;
    private readonly IToastService _toasts;
    private readonly IUiDispatcher _ui;
    private readonly ILogger<AppController> _logger;
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private bool _started;
    private bool _disposed;

    public AppController(AppSettingsStore settings, DiscoveryService discovery, TmlEnvironment environment, ModAvailability availability,
        ConfigStore store, CompatibilityRegistry registry, IGameProcessMonitor monitor, ConfigWatcher watcher,
        DeferredApplyCoordinator deferred, ConfigTransactionService transaction, PendingChangeSet pending, PendingChangePersistence persistence,
        BackupService backups,
        AppState state, IToastService toasts, IUiDispatcher ui, ILogger<AppController> logger)
    {
        _settings = settings;
        _discovery = discovery;
        _environment = environment;
        _availability = availability;
        _store = store;
        _registry = registry;
        _monitor = monitor;
        _watcher = watcher;
        _deferred = deferred;
        _transaction = transaction;
        _pending = pending;
        _persistence = persistence;
        _backups = backups;
        _state = state;
        _toasts = toasts;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>Loads settings, discovers the install, loads every config, starts monitor/watcher. Never throws.</summary>
    public async Task StartAsync()
    {
        if (_started) return;
        _started = true;
        _state.SetLoading(true);
        try
        {
            await _settings.LoadAsync();
            await DiscoverAndLoadAsync();
            var restored = await _persistence.RestoreAsync();
            WireEvents();
            _monitor.Start();
            _state.SetGameRunning(_monitor.IsGameRunning);
            _state.SyncPending();
            if (restored > 0)
                _toasts.Info($"Restored {restored} pending change{(restored == 1 ? "" : "s")} from your last session.", "Pending changes");
            await EnsureFirstRunSnapshotAsync();
            await _state.RefreshAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Startup failed");
            _toasts.Error("Startup did not finish cleanly. Details are in the log file.", "Startup problem");
        }
        finally
        {
            _state.SetLoading(false);
        }
    }

    /// <summary>Runs discovery again (e.g. after the user chose a folder) and reloads every config.</summary>
    public async Task RescanAsync()
    {
        await _scanGate.WaitAsync();
        try
        {
            await DiscoverAndLoadAsync();
            await EnsureFirstRunSnapshotAsync();
            await _state.RefreshAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rescan failed");
            _toasts.Error("The rescan failed. Details are in the log file.", "Rescan");
        }
        finally { _scanGate.Release(); }
    }

    /// <summary>Remembers a manually chosen save folder and rescans.</summary>
    public async Task SetManualSaveDirAsync(string? folder)
    {
        await _settings.SaveAsync(_settings.Current with { ManualSaveDir = folder });
        await RescanAsync();
    }

    private async Task DiscoverAndLoadAsync()
    {
        var result = await _discovery.DiscoverAsync();
        _availability.Update(result);
        _state.SetDiscovery(result);
        await _store.LoadAllAsync();

        _watcher.Stop();
        if (result.ModConfigsDir is { } dir) _watcher.Start(dir);
    }

    private async Task EnsureFirstRunSnapshotAsync()
    {
        if (_environment.ModConfigsDir is null) return;
        try
        {
            var existing = await _backups.ListAsync();
            if (existing.Count > 0) return;
            var set = await _backups.CreateFullSnapshotAsync("First run snapshot");
            _logger.LogInformation("Created first run snapshot {Id} ({Files} files)", set.Id, set.Files.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not create the first run snapshot");
        }
    }

    private bool _wired;

    private void WireEvents()
    {
        if (_wired) return;
        _wired = true;
        _monitor.StateChanged += (_, running) => RunOnUi(() =>
        {
            _state.SetGameRunning(running);
            return Task.CompletedTask;
        });
        _pending.Changed += (_, _) => _state.SyncPending();
        _store.Reloaded += (_, _) => RunOnUi(_state.RefreshAsync);
        _watcher.ExternalChange += (_, file) => RunOnUi(() => OnExternalChangeAsync(file));
        _transaction.Completed += (_, result) => RunOnUi(() => OnTransactionCompletedAsync(result));
        _deferred.DeferredApplyCompleted += (_, result) => RunOnUi(() =>
        {
            ReportDeferredResult(result);
            return Task.CompletedTask;
        });
    }

    private void RunOnUi(Func<Task> work)
    {
        if (_disposed) return;
        _ = _ui.InvokeAsync(async () =>
        {
            try { await work(); }
            catch (Exception ex) { _logger.LogError(ex, "A background event handler failed"); }
        });
    }

    private async Task OnExternalChangeAsync(string fileName)
    {
        if (!_registry.IsRegistryFileName(fileName))
        {
            // Not a client config of the registry (e.g. a server config file): pages that plan from disk refresh through the state.
            await _state.RefreshAsync();
            return;
        }
        await _store.ReloadFileAsync(fileName);

        var owner = _registry.FindConfigByFileName(fileName);
        var name = owner is null ? fileName : $"{owner.Mod.DisplayName} settings";
        var touched = _pending.Snapshot().Any(c =>
            _registry.Resolve(c.Ref) is { } r && string.Equals(r.FileName, fileName, StringComparison.OrdinalIgnoreCase));
        if (touched)
            _toasts.Warning($"{name} were changed outside the app. Some of your pending changes touch this file, so review them before applying.", "Changed outside the app");
        else
            _toasts.Info($"{name} were changed outside the app. The new values are loaded.", "Changed outside the app");
    }

    private async Task OnTransactionCompletedAsync(ConfigTransactionResult result)
    {
        foreach (var file in result.ChangedFiles)
            if (_registry.IsRegistryFileName(file))
                await _store.ReloadFileAsync(file);
        await _state.RefreshAsync();
    }

    private void ReportDeferredResult(ConfigTransactionResult result)
    {
        switch (result.Status)
        {
            case TransactionStatus.Success:
                _toasts.Success($"Applied your pending changes ({result.ChangedFiles.Count} config file(s) updated) after tModLoader closed.", "Pending changes applied");
                break;
            case TransactionStatus.BlockedGameRunning:
                _toasts.Warning("tModLoader started again, so your pending changes were kept for later.", "Pending changes kept");
                break;
            default:
                _toasts.Error(result.Errors.FirstOrDefault() ?? "The pending changes could not be applied.", "Pending changes not applied");
                break;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _monitor.Stop();
        _watcher.Stop();
        _deferred.Dispose();
    }
}
