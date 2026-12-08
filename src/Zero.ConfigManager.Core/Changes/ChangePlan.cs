using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Changes;

/// <summary>Holds the last discovery result so planners can skip settings of mods that are not installed.</summary>
public sealed class ModAvailability
{
    private volatile DiscoveryResult? _result;

    public DiscoveryResult? Current => _result;

    public void Update(DiscoveryResult? result) => _result = result;

    /// <summary>True only when discovery ran and reports the mod as missing. No result yet: everything is available.</summary>
    public bool IsMissing(string mod)
    {
        var info = _result?.Mods.FirstOrDefault(m => string.Equals(m.Mod.InternalName, mod, StringComparison.Ordinal));
        return info is { Status: ModStatus.Missing };
    }

    /// <summary>
    /// Like <see cref="IsMissing"/> but also true for mods the registry does not track (server-only mods): discovery ran and
    /// found neither an enabled entry nor a .tmod file for the mod. No result yet: everything is available.
    /// </summary>
    public bool IsNotInstalled(string mod)
    {
        var result = _result;
        if (result is null) return false;
        if (IsMissing(mod)) return true;
        var installed = result.InstalledMods.FirstOrDefault(m => string.Equals(m.InternalName, mod, StringComparison.OrdinalIgnoreCase));
        return installed is null || (!installed.IsEnabled && !installed.HasTmodFile);
    }

    public string? InstalledVersion(string mod)
        => _result?.Mods.FirstOrDefault(m => string.Equals(m.Mod.InternalName, mod, StringComparison.Ordinal))?.InstalledVersion;
}

public enum PlannedChangeStatus { Change, Unchanged, SkippedModMissing, SkippedFileCorrupt, SkippedInvalidValue }

public sealed record PlannedChange(
    ResolvedSetting Setting,
    JsonNode? Current,
    ValueSource CurrentSource,
    JsonNode? New,
    PlannedChangeStatus Status,
    string? Note = null)
{
    public SettingRef Ref => Setting.Ref;
    public bool IsReset => New is null;
}

public sealed class ChangePlan(IReadOnlyList<PlannedChange> items, IReadOnlyList<string>? warnings = null)
{
    public static ChangePlan Empty { get; } = new([], []);

    public IReadOnlyList<PlannedChange> Items { get; } = items;
    public IReadOnlyList<string> Warnings { get; } = warnings ?? [];

    public IEnumerable<PlannedChange> Changes => Items.Where(i => i.Status == PlannedChangeStatus.Change);

    public IReadOnlyList<ConfigChange> ToConfigChanges()
        => Changes.Select(c => c.New is null ? ConfigChange.Remove(c.Ref) : ConfigChange.Set(c.Ref, c.New.DeepClone())).ToList();

    public IReadOnlyList<string> AffectedFiles()
        => Changes.Select(c => c.Setting.FileName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}

/// <summary>What a setting should become: a concrete value or its default (property removed).</summary>
public readonly record struct DesiredValue(JsonNode? Value)
{
    public bool IsReset => Value is null;
    public static DesiredValue Set(JsonNode value) => new(value);
    public static DesiredValue ResetToDefault => new(null);
}

/// <summary>Shared planning for presets, profiles and resets: compares desired values with the current effective state.</summary>
public sealed class ChangePlanner(ConfigStore store, ModAvailability availability)
{
    public ChangePlan Plan(IEnumerable<(SettingRef Ref, DesiredValue Desired)> desired, IEnumerable<string>? warnings = null)
    {
        var items = new List<PlannedChange>();
        var seen = new HashSet<SettingRef>();
        var warns = warnings?.ToList() ?? [];
        foreach (var (reference, want) in desired)
        {
            if (!seen.Add(reference)) continue;
            if (!store.Registry.TryResolve(reference, out var resolved))
            {
                warns.Add($"'{reference}' is not a managed setting and was ignored.");
                continue;
            }
            items.Add(PlanOne(resolved, want));
        }
        return new ChangePlan(items, warns);
    }

    private PlannedChange PlanOne(ResolvedSetting resolved, DesiredValue want)
    {
        var effective = store.GetEffective(resolved);
        PlannedChange Make(PlannedChangeStatus status, string? note = null)
            => new(resolved, effective.Value, effective.Source, want.Value?.DeepClone(), status, note);

        if (availability.IsMissing(resolved.Mod.InternalName))
            return Make(PlannedChangeStatus.SkippedModMissing, $"{resolved.Mod.DisplayName} is not installed.");
        if (store.GetDocument(resolved.FileName).IsCorrupt)
            return Make(PlannedChangeStatus.SkippedFileCorrupt, $"{resolved.FileName} is not valid JSON and will not be modified.");

        if (want.IsReset)
            return effective.Source == ValueSource.File && effective.IsModified
                ? Make(PlannedChangeStatus.Change)
                : Make(PlannedChangeStatus.Unchanged);

        var validation = SettingValidator.ValidateValue(resolved.Setting, want.Value);
        if (!validation.IsValid)
            return Make(PlannedChangeStatus.SkippedInvalidValue, validation.Error);

        if (!effective.IsUnknown && SettingValueConverter.ValuesEqual(resolved.Setting, effective.Value, want.Value))
            return Make(PlannedChangeStatus.Unchanged);
        return Make(PlannedChangeStatus.Change);
    }
}

/// <summary>Applies a plan through the transaction and refreshes the store for the files that were written.</summary>
public static class ChangePlanExecutor
{
    public static async Task<Transactions.ConfigTransactionResult> ApplyAsync(
        ChangePlan plan, string reason, Transactions.IConfigTransaction transaction, ConfigStore store, CancellationToken ct = default)
    {
        var changes = plan.ToConfigChanges();
        if (changes.Count == 0) return Transactions.ConfigTransactionResult.Success(null, []);
        var result = await transaction.ApplyAsync(changes, reason, ct).ConfigureAwait(false);
        if (result.IsSuccess)
            foreach (var file in plan.AffectedFiles())
                await store.ReloadFileAsync(file, ct).ConfigureAwait(false);
        return result;
    }
}
