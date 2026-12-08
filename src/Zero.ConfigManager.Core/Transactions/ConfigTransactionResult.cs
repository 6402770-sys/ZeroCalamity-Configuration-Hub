using Zero.ConfigManager.Core.Changes;

namespace Zero.ConfigManager.Core.Transactions;

public enum TransactionStatus
{
    /// <summary>Everything was written and verified (or there was nothing to change).</summary>
    Success,
    /// <summary>The game is running; nothing was touched.</summary>
    BlockedGameRunning,
    /// <summary>A change or file was rejected before anything was written.</summary>
    ValidationFailed,
    /// <summary>Failed before writing (or rollback itself failed; see Errors and BackupSetId).</summary>
    Failed,
    /// <summary>A write or verification failed; every touched file was restored from the backup set.</summary>
    RolledBack,
}

public sealed record ConfigTransactionResult(
    TransactionStatus Status,
    string? BackupSetId,
    IReadOnlyList<string> ChangedFiles,
    IReadOnlyList<string> Errors)
{
    public bool IsSuccess => Status == TransactionStatus.Success;

    public static ConfigTransactionResult Success(string? backupSetId, IReadOnlyList<string> files)
        => new(TransactionStatus.Success, backupSetId, files, []);

    public static ConfigTransactionResult Failure(TransactionStatus status, IEnumerable<string> errors, string? backupSetId = null)
        => new(status, backupSetId, [], errors.ToList());

    public override string ToString() => $"{Status}: {ChangedFiles.Count} file(s)" + (Errors.Count > 0 ? "; " + string.Join(" | ", Errors) : "");
}

/// <summary>Validated, backed-up, verified writes to the ModConfigs folder.</summary>
public interface IConfigTransaction
{
    Task<ConfigTransactionResult> ApplyAsync(IReadOnlyList<ConfigChange> changes, string reason, CancellationToken ct = default);

    /// <summary>
    /// Writes raw file contents (null = delete). Allowed names: registry config files plus
    /// <paramref name="additionalAllowedFileNames"/> (used by restores for names found in a backup manifest).
    /// </summary>
    Task<ConfigTransactionResult> WriteRawAsync(IReadOnlyDictionary<string, byte[]?> files, string reason,
        IReadOnlyCollection<string>? additionalAllowedFileNames = null, CancellationToken ct = default);
}
