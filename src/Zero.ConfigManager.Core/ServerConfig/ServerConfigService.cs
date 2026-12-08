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

/// <summary>What applying a server preset would do right now (read-only snapshot).</summary>
public sealed class ServerPlan
{
    public static ServerPlan Unavailable(string reason, string presetId = "") => new() { Problems = [reason], PresetId = presetId };

    /// <summary>Id of the preset this plan was computed for.</summary>
    public string PresetId { get; init; } = "";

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
/// Plans and applies the ZERO server presets (declarative: listed keys get the value, other known members go back
/// to default by removing the property, unknown properties are preserved). Every preset manages every ServerSide
/// config of the registry, so switching presets is deterministic. Writes go through
/// <see cref="IConfigTransaction.WriteRawAsync"/>, so the game-running check, the backup set, the atomic write, the
/// verification and the rollback are the same as for every other write of the app.
/// </summary>
public sealed class ServerConfigService(ServerConfigDefinition definition, TmlEnvironment environment, IConfigTransaction transaction,
    ModAvailability availability)
{
    /// <summary>The backup reason of an apply is this prefix followed by the preset name (e.g. "Server preset STANDARD").</summary>
    public const string BackupReasonPrefix = "Server preset ";

    public static string BackupReasonFor(ServerPreset preset) => BackupReasonPrefix + preset.Name;

    public ServerConfigDefinition Definition => definition;

    /// <summary>The presets in page order (RELAXED, STANDARD, CHALLENGE).</summary>
    public IReadOnlyList<ServerPreset> Presets => definition.Presets;

    /// <summary>Names of every managed server config file (the names the transaction may write).</summary>
    public IReadOnlyList<string> ManagedFileNames
        => definition.Metadata.ManagedServerConfigs.Select(c => c.FileName).ToList();

    /// <summary>Plan of the default preset (STANDARD).</summary>
    public ServerPlan Plan() => Plan(definition.DefaultPreset.Id);

    /// <summary>Plans every preset (id to plan, page order). Read-only; does blocking file IO.</summary>
    public IReadOnlyDictionary<string, ServerPlan> PlanAll()
    {
        var all = new Dictionary<string, ServerPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in definition.Presets) all[preset.Id] = Plan(preset.Id);
        return all;
    }

    /// <summary>
    /// The preset whose full plan has no differences (and at least one listed key), or null when none does ("Custom").
    /// When several presets match, the first in page order wins.
    /// </summary>
    public string? DetectActive() => DetectActive(PlanAll());

    public static string? DetectActive(IReadOnlyDictionary<string, ServerPlan> plans)
        => plans.FirstOrDefault(p => p.Value.IsApplied && p.Value.Configs.Count > 0).Key;

    /// <summary>Compares the files on disk with a preset's desired state. Read-only; does blocking file IO.</summary>
    public ServerPlan Plan(string presetId)
    {
        var preset = definition.FindPreset(presetId);
        if (preset is null) return ServerPlan.Unavailable($"Unknown server preset '{presetId}'.", presetId);
        if (!definition.IsValid)
            return ServerPlan.Unavailable("The built-in server configuration is invalid: " + string.Join("; ", definition.Errors), preset.Id);
        var dir = environment.ModConfigsDir;
        if (dir is null) return ServerPlan.Unavailable("The tModLoader ModConfigs folder is not known yet.", preset.Id);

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
            var desired = preset.Validation.Resolved.GetValueOrDefault(cfg.Key) ?? [];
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
            var item = ToConfigPlan(preset, cfg, file);
            if (item.Changes.Count > 0 || item.AlreadyAsDesired.Count > 0) configs.Add(item);
        }

        return new ServerPlan
        {
            PresetId = preset.Id,
            Configs = configs.OrderBy(c => c.ModDisplay, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.ConfigDisplay, StringComparer.OrdinalIgnoreCase).ToList(),
            SkippedMods = skipped, Problems = problems, FilePlans = filePlans,
        };
    }

    /// <summary>Applies the default preset (STANDARD).</summary>
    public Task<ConfigTransactionResult> ApplyAsync(CancellationToken ct = default) => ApplyAsync(definition.DefaultPreset.Id, ct);

    /// <summary>
    /// Plans again from the files on disk and writes everything that differs from the preset in one transaction
    /// (backup set "Server preset &lt;NAME&gt;"). Nothing is written when the plan has problems.
    /// </summary>
    public async Task<ConfigTransactionResult> ApplyAsync(string presetId, CancellationToken ct = default)
    {
        var preset = definition.FindPreset(presetId);
        if (preset is null) return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, [$"Unknown server preset '{presetId}'."]);
        var plan = await Task.Run(() => Plan(preset.Id), ct).ConfigureAwait(false);
        if (plan.HasProblems)
            return ConfigTransactionResult.Failure(TransactionStatus.ValidationFailed, plan.Problems);
        var files = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in plan.FilePlans.Where(f => f.HasChanges && f.NewContent is not null))
            files[file.FileName] = file.NewContent;
        if (files.Count == 0) return ConfigTransactionResult.Success(null, []);
        return await transaction.WriteRawAsync(files, BackupReasonFor(preset), ManagedFileNames, ct).ConfigureAwait(false);
    }

    private static ServerConfigPlan ToConfigPlan(ServerPreset preset, ServerConfigMeta cfg, FilePlan file)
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
            var reason = preset.ReasonFor(cfg.Key, c.Path) ?? (isReset ? "Not set by this preset; goes back to the mod's default." : null);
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
            satisfied.Add(new ServerChange(path, Label(member, path), text, text, false, member.ReloadRequired, preset.ReasonFor(cfg.Key, path)));
        }
        return new ServerConfigPlan { Config = cfg, FileName = file.FileName, FileExists = file.Exists, Changes = changes, AlreadyAsDesired = satisfied };
    }

    private static string Label(ServerMemberMeta? member, string path)
        => member is { Label.Length: > 0 } ? member.Label : path;
}
