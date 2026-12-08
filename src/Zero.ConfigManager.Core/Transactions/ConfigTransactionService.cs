using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Transactions;

/// <summary>
/// The only component that writes config files. Pipeline: game-running check, group by file, fresh reload,
/// validate everything, backup set, temp write + atomic replace, verify, rollback from the backup set on failure.
/// </summary>
public sealed class ConfigTransactionService : IConfigTransaction
{
    private readonly CompatibilityRegistry _registry;
    private readonly TmlEnvironment _environment;
    private readonly BackupStore _backups;
    private readonly IGameProcessMonitor _monitor;
    private readonly IAppSettingsProvider _settings;
    private readonly ILogger<ConfigTransactionService> _logger;
    private readonly IConfigWriteNotifier? _notifier;
    private readonly SettingValidator _validator;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public ConfigTransactionService(CompatibilityRegistry registry, TmlEnvironment environment, BackupStore backups,
        IGameProcessMonitor monitor, IAppSettingsProvider settings, ILogger<ConfigTransactionService> logger,
        IConfigWriteNotifier? notifier = null)
    {
        _registry = registry;
        _environment = environment;
        _backups = backups;
        _monitor = monitor;
        _settings = settings;
        _logger = logger;
        _notifier = notifier;
        _validator = new SettingValidator(registry);
    }

    /// <summary>Test seam: invoked after each file was written (before verification). Throwing simulates a fault.</summary>
    internal Func<string, Task>? AfterFileWritten { get; set; }

    /// <summary>Raised after every transaction that reached the write stage or finished (success or not), e.g. to reload the store.</summary>
    public event EventHandler<ConfigTransactionResult>? Completed;

    public async Task<ConfigTransactionResult> ApplyAsync(IReadOnlyList<ConfigChange> changes, string reason, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await ApplyCoreAsync(changes, reason, ct).ConfigureAwait(false);
            RaiseCompleted(result);
            return result;
        }
        finally { _gate.Release(); }
    }

    public async Task<ConfigTransactionResult> WriteRawAsync(IReadOnlyDictionary<string, byte[]?> files, string reason,
        IReadOnlyCollection<string>? additionalAllowedFileNames = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = await WriteRawCoreAsync(files, reason, additionalAllowedFileNames, ct).ConfigureAwait(false);
            RaiseCompleted(result);
            return result;
        }
        finally { _gate.Release(); }
    }

    private async Task<ConfigTransactionResult> ApplyCoreAsync(IReadOnlyList<ConfigChange> changes, string reason, CancellationToken ct)
    {
        if (changes.Count == 0) return ConfigTransactionResult.Success(null, []);
        var dir = _environment.ModConfigsDir;
        if (dir is null)
            return ConfigTransactionResult.Failure(TransactionStatus.Failed, ["The tModLoader ModConfigs folder is not known; run discovery first."]);
        if (IsGameRunning()) return Blocked();

        // Group by file, resolve every ref against the registry.
        var errors = new List<string>();
        var byFile = new Dictionary<string, List<(ConfigChange Change, ResolvedSetting Setting)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var change in changes)
        {
            if (!_registry.TryResolve(change.Ref, out var resolved))
            {
                errors.Add($"'{change.Ref}' is not a setting managed by this app.");
                continue;
            }
            if (!byFile.TryGetValue(resolved.FileName, out var list))
                byFile[resolved.FileName] = list = [];
            list.Add((change, resolved));
        }
        if (errors.Count > 0) return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, errors);

        // Reload each document fresh from disk, validate and apply in memory.
        var docs = new Dictionary<string, ModConfigDocument>(StringComparer.OrdinalIgnoreCase);
        var originals = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in byFile.Keys)
            {
                var path = Path.Combine(dir, file);
                var bytes = File.Exists(path) ? await AtomicFile.ReadAllBytesSharedAsync(path, ct).ConfigureAwait(false) : null;
                originals[file] = bytes;
                docs[file] = ModConfigDocument.FromBytes(file, bytes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ConfigTransactionResult.Failure(TransactionStatus.Failed, [$"Could not read config files: {ex.Message}"]);
        }

        foreach (var (file, items) in byFile)
        {
            var doc = docs[file];
            if (doc.IsCorrupt)
            {
                errors.Add($"'{file}' is not valid JSON ({doc.ParseError}). It was not modified; fix or restore the file first.");
                continue;
            }
            foreach (var (change, setting) in items)
            {
                var check = _validator.ValidateChange(change, doc);
                if (!check.IsValid) { errors.Add(check.Error!); continue; }
                if (change.Kind == ChangeKind.Set) doc.Set(setting.Setting.Key, change.NewValue);
                else doc.Remove(setting.Setting.Key);
            }
        }
        if (errors.Count > 0) return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, errors);

        // Only files whose content really changes are written.
        var targets = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, doc) in docs)
            if (doc.IsDirty) targets[file] = doc.ToBytes();
        if (targets.Count == 0) return ConfigTransactionResult.Success(null, []);

        Func<string, byte[], string?> semantic = (file, written) =>
        {
            var reread = ModConfigDocument.FromBytes(file, written);
            if (reread.IsCorrupt) return $"'{file}' does not parse after writing.";
            foreach (var (_, setting) in byFile[file])
            {
                var key = setting.Setting.Key;
                // Later changes to the same key win; only verify against the final state of the in-memory doc.
                var expected = docs[file].Get(key);
                var actual = reread.Get(key);
                if (!SettingValueConverter.JsonEquals(expected, actual) || reread.Contains(key) != docs[file].Contains(key))
                    return $"'{file}': {key} does not have the expected value after writing.";
            }
            return null;
        };

        return await CommitAsync(dir, targets, reason, semantic, _registry.IsRegistryFileName, ct).ConfigureAwait(false);
    }

    private async Task<ConfigTransactionResult> WriteRawCoreAsync(IReadOnlyDictionary<string, byte[]?> files, string reason,
        IReadOnlyCollection<string>? extraAllowed, CancellationToken ct)
    {
        if (files.Count == 0) return ConfigTransactionResult.Success(null, []);
        var dir = _environment.ModConfigsDir;
        if (dir is null)
            return ConfigTransactionResult.Failure(TransactionStatus.Failed, ["The tModLoader ModConfigs folder is not known; run discovery first."]);

        var extra = new HashSet<string>(extraAllowed ?? [], StringComparer.OrdinalIgnoreCase);
        bool Allowed(string name) => _registry.IsRegistryFileName(name) || extra.Contains(name);

        if (IsGameRunning()) return Blocked();

        // Skip files whose content is already identical.
        var targets = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, content) in files)
        {
            var error = CheckName(dir, name, Allowed);
            if (error is not null) return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, [error]);
            var path = Path.Combine(dir, name);
            byte[]? current;
            try { current = File.Exists(path) ? await AtomicFile.ReadAllBytesSharedAsync(path, ct).ConfigureAwait(false) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return ConfigTransactionResult.Failure(TransactionStatus.Failed, [$"Could not read '{name}': {ex.Message}"]);
            }
            var same = content is null ? current is null : current is not null && current.AsSpan().SequenceEqual(content);
            if (!same) targets[name] = content;
        }
        if (targets.Count == 0) return ConfigTransactionResult.Success(null, []);

        return await CommitAsync(dir, targets, reason, null, Allowed, ct).ConfigureAwait(false);
    }

    /// <summary>Backup, write, verify; roll back on any failure. Callers must have validated everything already.</summary>
    private async Task<ConfigTransactionResult> CommitAsync(string dir, Dictionary<string, byte[]?> targets, string reason,
        Func<string, byte[], string?>? semanticCheck, Func<string, bool> allowed, CancellationToken ct)
    {
        foreach (var name in targets.Keys)
        {
            var nameError = CheckName(dir, name, allowed);
            if (nameError is not null) return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, [nameError]);
        }

        // 1. backup set of every affected file (records files that do not exist yet)
        BackupSet set;
        try { set = await _backups.CreateSetAsync(reason, BackupKind.Auto, targets.Keys, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Backup before write failed; nothing was changed");
            return ConfigTransactionResult.Failure(TransactionStatus.Failed, [$"Could not create the safety backup, so nothing was changed: {ex.Message}"]);
        }
        if (!set.IsValid)
            return ConfigTransactionResult.Failure(TransactionStatus.Failed, [$"The safety backup is not valid ({set.InvalidReason}), so nothing was changed."], set.Id);

        // The game may have started while we were preparing.
        if (IsGameRunning()) return Blocked(set.Id);

        // 2. write + verify (no cancellation from here on: a half-applied state must be resolved)
        var written = new List<string>();
        var errors = new List<string>();
        try
        {
            foreach (var (name, content) in targets)
            {
                var path = Path.Combine(dir, name);
                if (content is null)
                {
                    _notifier?.NotifyWritten(name, null);
                    if (File.Exists(path)) File.Delete(path);
                }
                else
                {
                    var tmp = await AtomicFile.WriteTempAsync(path, content, CancellationToken.None).ConfigureAwait(false);
                    _notifier?.NotifyWritten(name, content);
                    AtomicFile.Publish(tmp, path);
                }
                written.Add(name);
                if (AfterFileWritten is { } hook) await hook(name).ConfigureAwait(false);
            }

            foreach (var (name, content) in targets)
            {
                var path = Path.Combine(dir, name);
                if (content is null)
                {
                    if (File.Exists(path)) errors.Add($"'{name}' still exists after deleting it.");
                    continue;
                }
                var reread = File.Exists(path) ? await AtomicFile.ReadAllBytesSharedAsync(path).ConfigureAwait(false) : null;
                if (reread is null || !reread.AsSpan().SequenceEqual(content))
                {
                    errors.Add($"'{name}' does not contain the data that was written.");
                    continue;
                }
                var semantic = semanticCheck?.Invoke(name, reread);
                if (semantic is not null) errors.Add(semantic);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Writing config files failed");
            errors.Add($"Writing failed: {ex.Message}");
        }

        if (errors.Count == 0)
        {
            await TryPruneAsync().ConfigureAwait(false);
            return ConfigTransactionResult.Success(set.Id, written);
        }

        // 3. roll back every touched file from the backup set
        var rollbackErrors = await RollbackAsync(dir, set, targets.Keys).ConfigureAwait(false);
        if (rollbackErrors.Count == 0)
            return new ConfigTransactionResult(TransactionStatus.RolledBack, set.Id, [], errors);

        errors.Add($"ROLLBACK INCOMPLETE - restore backup '{set.Id}' manually.");
        errors.AddRange(rollbackErrors);
        return new ConfigTransactionResult(TransactionStatus.Failed, set.Id, [], errors);
    }

    private async Task<List<string>> RollbackAsync(string dir, BackupSet set, IEnumerable<string> names)
    {
        var errors = new List<string>();
        foreach (var name in names)
        {
            var path = Path.Combine(dir, name);
            try
            {
                AtomicFile.TryDelete(AtomicFile.TempPathFor(path));
                var original = await _backups.ReadFileAsync(set, name).ConfigureAwait(false);
                if (original is null)
                {
                    _notifier?.NotifyWritten(name, null);
                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(path)) errors.Add($"Could not remove '{name}' while rolling back.");
                }
                else
                {
                    var current = File.Exists(path) ? await AtomicFile.ReadAllBytesSharedAsync(path).ConfigureAwait(false) : null;
                    if (current is not null && current.AsSpan().SequenceEqual(original)) continue;
                    _notifier?.NotifyWritten(name, original);
                    await AtomicFile.WriteAsync(path, original).ConfigureAwait(false);
                    var check = await AtomicFile.ReadAllBytesSharedAsync(path).ConfigureAwait(false);
                    if (!check.AsSpan().SequenceEqual(original)) errors.Add($"'{name}' differs from its backup after rolling back.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Rollback of {File} failed", name);
                errors.Add($"Could not restore '{name}': {ex.Message}");
            }
        }
        return errors;
    }

    private async Task TryPruneAsync()
    {
        try { await _backups.PruneAsync(_settings.Current.BackupRetention).ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogWarning(ex, "Pruning old backups failed"); }
    }

    private bool IsGameRunning()
    {
        try { _monitor.RefreshNow(); }
        catch (Exception ex) { _logger.LogWarning(ex, "Process refresh failed; using last known state"); }
        return _monitor.IsGameRunning;
    }

    private static ConfigTransactionResult Blocked(string? backupSetId = null)
        => ConfigTransactionResult.Failure(TransactionStatus.BlockedGameRunning,
            ["tModLoader is running. Close the game first; nothing was changed."], backupSetId);

    /// <summary>Plain .json file name inside the ModConfigs folder that is in the allowed set.</summary>
    private static string? CheckName(string dir, string name, Func<string, bool> allowed)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name is "." or ".."
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return $"'{name}' is not a valid config file name.";
        if (!allowed(name))
            return $"'{name}' is not a config file managed by this app; refusing to write it.";
        var full = Path.GetFullPath(Path.Combine(dir, name));
        if (!string.Equals(Path.GetDirectoryName(full), Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), StringComparison.OrdinalIgnoreCase))
            return $"'{name}' resolves outside the ModConfigs folder.";
        return null;
    }

    private void RaiseCompleted(ConfigTransactionResult result)
    {
        try { Completed?.Invoke(this, result); }
        catch (Exception ex) { _logger.LogWarning(ex, "A transaction Completed handler threw"); }
    }
}
