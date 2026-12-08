using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.Changes;

/// <summary>
/// When the game goes running to stopped and edits are pending (and the setting allows it), applies them through
/// the transaction. Applied changes leave the pending set; on any other outcome they stay staged.
/// </summary>
public sealed class DeferredApplyCoordinator : IDisposable
{
    private readonly IGameProcessMonitor _monitor;
    private readonly PendingChangeSet _pending;
    private readonly IConfigTransaction _transaction;
    private readonly IAppSettingsProvider _settings;
    private readonly ILogger<DeferredApplyCoordinator> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public DeferredApplyCoordinator(IGameProcessMonitor monitor, PendingChangeSet pending, IConfigTransaction transaction,
        IAppSettingsProvider settings, ILogger<DeferredApplyCoordinator> logger)
    {
        _monitor = monitor;
        _pending = pending;
        _transaction = transaction;
        _settings = settings;
        _logger = logger;
        _monitor.StateChanged += OnStateChanged;
    }

    /// <summary>Raised with the transaction result after a deferred apply was attempted.</summary>
    public event EventHandler<ConfigTransactionResult>? DeferredApplyCompleted;

    public void Dispose() => _monitor.StateChanged -= OnStateChanged;

    private async void OnStateChanged(object? sender, bool isRunning)
    {
        if (isRunning) return;
        try { await TryApplyAsync().ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogError(ex, "Deferred apply failed unexpectedly"); }
    }

    /// <summary>Applies pending changes now if allowed; returns null when nothing was attempted.</summary>
    public async Task<ConfigTransactionResult?> TryApplyAsync(CancellationToken ct = default)
    {
        if (!_settings.Current.ApplyPendingWhenGameCloses) return null;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var snapshot = _pending.Snapshot();
            if (snapshot.Count == 0) return null;

            var result = await _transaction.ApplyAsync(snapshot, "Pending changes applied after the game closed", ct).ConfigureAwait(false);
            if (result.IsSuccess) _pending.Remove(snapshot);
            else _logger.LogWarning("Deferred apply did not succeed: {Result}", result);

            DeferredApplyCompleted?.Invoke(this, result);
            return result;
        }
        finally { _gate.Release(); }
    }
}
