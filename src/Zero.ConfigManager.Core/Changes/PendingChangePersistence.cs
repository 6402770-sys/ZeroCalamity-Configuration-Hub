using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Changes;

/// <summary>
/// Keeps <c>pending.json</c> (under the app data root) in step with the <see cref="PendingChangeSet"/>: every change schedules an
/// atomic write after a short pause; an empty set deletes the file. Nothing is written until <see cref="RestoreAsync"/> ran,
/// so an empty startup state can never wipe the file before it was read.
/// </summary>
public sealed class PendingChangePersistence : IDisposable
{
    public static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(300);

    private readonly AppPaths _paths;
    private readonly PendingChangeSet _pending;
    private readonly CompatibilityRegistry _registry;
    private readonly ConfigStore _store;
    private readonly ILogger<PendingChangePersistence> _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _debounce;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private CancellationTokenSource? _delay;
    private volatile bool _enabled;
    private volatile bool _dirty;
    private volatile bool _disposed;

    public PendingChangePersistence(AppPaths paths, PendingChangeSet pending, CompatibilityRegistry registry, ConfigStore store,
        ILogger<PendingChangePersistence> logger, TimeProvider? timeProvider = null, TimeSpan? debounce = null)
    {
        _paths = paths;
        _pending = pending;
        _registry = registry;
        _store = store;
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
        _debounce = debounce ?? DefaultDebounce;
        _pending.Changed += OnChanged;
    }

    /// <summary>
    /// Stages the entries of pending.json that are still valid (see <see cref="PendingChangeSerializer.Filter"/>), rewrites the file
    /// to match and starts persisting. Call once, after the config store was loaded. Returns how many changes were restored.
    /// </summary>
    public async Task<int> RestoreAsync(CancellationToken ct = default)
    {
        var restored = 0;
        try
        {
            if (File.Exists(_paths.PendingFile))
            {
                var bytes = await AtomicFile.ReadAllBytesSharedAsync(_paths.PendingFile, ct).ConfigureAwait(false);
                var content = PendingChangeSerializer.Deserialize(bytes);
                if (!content.IsUsable)
                {
                    _logger.LogWarning("pending.json was ignored: {Error}", content.Error);
                }
                else
                {
                    var result = PendingChangeSerializer.Filter(content.Changes, _registry, _store);
                    foreach (var change in result.Restored)
                    {
                        if (_pending.Contains(change.Ref)) continue; // an edit made since startup is newer than the file
                        _pending.Stage(change);
                        restored++;
                    }
                    _logger.LogInformation("Restored {Restored} pending change(s); dropped {Dropped} stale and {Malformed} malformed entries",
                        restored, result.Dropped, content.Malformed);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not read pending.json");
        }
        finally
        {
            _enabled = true;
        }
        await WriteNowAsync(ct).ConfigureAwait(false); // file now mirrors the restored (filtered) set
        return restored;
    }

    /// <summary>Writes the current set now (cancels a scheduled write). Safe to call at any time after <see cref="RestoreAsync"/>.</summary>
    public Task FlushAsync(CancellationToken ct = default)
    {
        CancelDelay();
        return WriteNowAsync(ct);
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        if (!_enabled || _disposed) return;
        _dirty = true;
        CancellationTokenSource cts;
        lock (_lock)
        {
            _delay?.Cancel();
            cts = _delay = new CancellationTokenSource();
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(_debounce, _time, cts.Token).ConfigureAwait(false);
                await WriteNowAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* superseded by a newer change */ }
            catch (Exception ex) { _logger.LogWarning(ex, "Could not save pending.json"); }
        });
    }

    private void CancelDelay()
    {
        lock (_lock)
        {
            _delay?.Cancel();
            _delay = null;
        }
    }

    private async Task WriteNowAsync(CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _dirty = false;
            var snapshot = _pending.Snapshot();
            if (snapshot.Count == 0)
            {
                AtomicFile.TryDelete(_paths.PendingFile);
                AtomicFile.TryDelete(AtomicFile.TempPathFor(_paths.PendingFile));
                return;
            }
            Directory.CreateDirectory(_paths.Root);
            await AtomicFile.WriteAsync(_paths.PendingFile, PendingChangeSerializer.Serialize(snapshot), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _dirty = true;
            _logger.LogWarning(ex, "Could not save pending.json");
        }
        finally { _writeGate.Release(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending.Changed -= OnChanged;
        CancelDelay();
        if (_enabled && _dirty)
        {
            try { WriteNowAsync().GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { /* best effort at exit */ }
        }
    }
}
