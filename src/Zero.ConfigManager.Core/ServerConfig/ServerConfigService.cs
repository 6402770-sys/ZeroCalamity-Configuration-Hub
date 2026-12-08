using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>One property that differs (or is already as desired) in a server config file.</summary>
/// <param name="CurrentText">What the file has now; "X (default)" when the property is absent.</param>
/// <param name="DesiredText">The wanted value; the mod's default for a reset.</param>
/// <param name="IsReset">The property is removed so the mod's default applies (not part of the listed decisions).</param>
/// <param name="Reason">Short Spanish reason from the desired state; null when none is recorded.</param>
public sealed record ServerChange(string Path, string Label, string CurrentText, string DesiredText, bool IsReset,
    bool ReloadRequired, string? Reason);

/// <summary>The plan of one config class (one file): changes plus the listed keys that already have the wanted value.</summary>
public sealed class ServerConfigPlan
{
    public required ServerConfigMeta Config { get; init; }
    public required string FileName { get; init; }
    public bool FileExists { get; init; }
    /// <summary>The file does not exist and will be created.</summary>
    public bool WillCreate => !FileExists && Changes.Count > 0;
    public IReadOnlyList<ServerChange> Changes { get; init; } = [];
    public IReadOnlyList<ServerChange> AlreadyAsDesired { get; init; } = [];
    public string Mod => Config.Mod;
    public string ModDisplay => string.IsNullOrWhiteSpace(Config.ModDisplayName) ? Config.Mod : Config.ModDisplayName;
    public string ConfigDisplay => string.IsNullOrWhiteSpace(Config.DisplayName) ? Config.ConfigType : Config.DisplayName;
}

/// <summary>What applying the ZERO server config would do right now (read-only snapshot).</summary>
public sealed class ServerPlan
{
    public static ServerPlan Unavailable(string reason) => new() { Problems = [reason] };

    /// <summary>Configs with at least one change or one listed key (configs that stay entirely at default are not listed).</summary>
    public IReadOnlyList<ServerConfigPlan> Configs { get; init; } = [];

    /// <summary>Internal names of mods that are not installed: their configs are skipped and no file is created for them.</summary>
    public IReadOnlyList<string> SkippedMods { get; init; } = [];

    /// <summary>Anything that stops the plan from being applied (corrupt file, unknown folder, invalid embedded data).</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public int ChangeCount => Configs.Sum(c => c.Changes.Count);
    public int FileCount => Configs.Count(c => c.Changes.Count > 0);
    public int CreateCount => Configs.Count(c => c.WillCreate);
    public int ResetCount => Configs.Sum(c => c.Changes.Count(x => x.IsReset));
    public int ReloadCount => Configs.Sum(c => c.Changes.Count(x => x.ReloadRequired));
    public int AlreadyAsDesiredCount => Configs.Sum(c => c.AlreadyAsDesired.Count);
    public bool HasProblems => Problems.Count > 0;

    /// <summary>Everything listed already matches and nothing blocks the plan.</summary>
    public bool IsApplied => ChangeCount == 0 && !HasProblems;

    internal IReadOnlyList<FilePlan> FilePlans { get; init; } = [];
}

/// <summary>
/// Plans and applies the ZERO server-side configuration (declarative: listed keys get the value, other known members go back
/// to default by removing the property, unknown properties are preserved). Writes go through
/// <see cref="IConfigTransaction.WriteRawAsync"/>, so the game-running check, the backup set, the atomic write, the
/// verification and the rollback are the same as for every other write of the app.
/// </summary>
public sealed class ServerConfigService(ServerConfigDefinition definition, TmlEnvironment environment, IConfigTransaction transaction,
    ModAvailability availability)
{
    public const string BackupReason = "Server config ZERO";

    public ServerConfigDefinition Definition => definition;

    /// <summary>Names of every managed server config file (the names the transaction may write).</summary>
    public IReadOnlyList<string> ManagedFileNames
        => definition.Metadata.ManagedServerConfigs.Select(c => c.FileName).ToList();

    /// <summary>Compares the files on disk with the desired state. Read-only; does blocking file IO.</summary>
    public ServerPlan Plan()
    {
        if (!definition.IsValid)
            return ServerPlan.Unavailable("The built-in server configuration is invalid: " + string.Join("; ", definition.Validation.Errors));
        var dir = environment.ModConfigsDir;
        if (dir is null) return ServerPlan.Unavailable("The tModLoader ModConfigs folder is not known yet.");

        var configs = new List<ServerConfigPlan>();
        var filePlans = new List<FilePlan>();
        var skipped = new List<string>();
        var problems = new List<string>();
        foreach (var cfg in definition.Metadata.ManagedServerConfigs)
        {
            if (availability.IsNotInstalled(cfg.Mod))
            {
                if (!skipped.Contains(cfg.Mod, StringComparer.Ordinal)) skipped.Add(cfg.Mod);
                continue;
            }
            var desired = definition.Validation.Resolved.GetValueOrDefault(cfg.Key) ?? [];
            FilePlan file;
            try { file = ServerConfigPlanner.BuildOne(cfg, desired, Path.Combine(dir, cfg.FileName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                problems.Add($"{cfg.FileName}: {ex.Message}");
                continue;
            }
            if (file.IsCorrupt)
            {
                problems.Add($"{cfg.FileName} is not valid JSON ({file.ParseError}); it is not touched. Fix or restore it first.");
                continue;
            }
            filePlans.Add(file);
            var item = ToConfigPlan(cfg, file);
            if (item.Changes.Count > 0 || item.AlreadyAsDesired.Count > 0) configs.Add(item);
        }

        return new ServerPlan
        {
            Configs = configs.OrderBy(c => c.ModDisplay, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.ConfigDisplay, StringComparer.OrdinalIgnoreCase).ToList(),
            SkippedMods = skipped, Problems = problems, FilePlans = filePlans,
        };
    }

    /// <summary>
    /// Plans again from the files on disk and writes everything that differs in one transaction (backup set
    /// "Server config ZERO"). Nothing is written when the plan has problems.
    /// </summary>
    public async Task<ConfigTransactionResult> ApplyAsync(CancellationToken ct = default)
    {
        var plan = await Task.Run(Plan, ct).ConfigureAwait(false);
        if (plan.HasProblems)
            return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, plan.Problems);
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan.FilePlans.Where(f => f.HasChanges && f.NewContent is not null))
            files[file.FileName] = file.NewContent;
        if (files.Count == 0) return ConfigTransactionResult.Success(null, []);
        return await transaction.WriteRawAsync(files, BackupReason, ManagedFileNames, ct).ConfigureAwait(false);
    }

    private ServerConfigPlan ToConfigPlan(ServerConfigMeta cfg, FilePlan file)
    {
        var changes = new List<ServerChange>();
        foreach (var c in file.Changes)
        {
            var member = cfg.Members.GetValueOrDefault(c.Path);
            var label = Label(member, c.Path);
            var defaultText = member is null ? "?" : member.DefaultKnown ? ServerValueFormatter.Format(member, member.Default) : "default";
            var current = c.Current is null || member is null ? $"{defaultText} (default)" : ServerValueFormatter.Format(member, c.Current);
            var isReset = c.Kind == PropertyChangeKind.Reset;
            var desired = isReset || member is null ? defaultText : ServerValueFormatter.Format(member, c.New);
            var reason = definition.ReasonFor(cfg.Key, c.Path) ?? (isReset ? "Not part of the ZERO decisions; goes back to the mod's default." : null);
            changes.Add(new ServerChange(c.Path, label, current, desired, isReset, member?.ReloadRequired == true, reason));
        }

        var changed = new HashSet<string>(file.Changes.Select(c => c.Path), StringComparer.Ordinal);
        var satisfied = new List<ServerChange>();
        foreach (var (path, value) in file.Expected)
        {
            if (changed.Contains(path)) continue;
            var member = cfg.Members.GetValueOrDefault(path);
            if (member is null) continue;
            var text = ServerValueFormatter.Format(member, value);
            satisfied.Add(new ServerChange(path, Label(member, path), text, text, false, member.ReloadRequired, definition.ReasonFor(cfg.Key, path)));
        }
        return new ServerConfigPlan { Config = cfg, FileName = file.FileName, FileExists = file.Exists, Changes = changes, AlreadyAsDesired = satisfied };
    }

    private static string Label(ServerMemberMeta? member, string path)
        => member is { Label.Length: > 0 } ? member.Label : path;
}
