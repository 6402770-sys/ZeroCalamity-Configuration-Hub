using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.Presets;

public sealed record PresetApplyResult(ConfigTransactionResult Result, ChangePlan Plan)
{
    public bool IsSuccess => Result.IsSuccess;
}

/// <summary>Previews, applies and detects performance presets. Presets only touch the settings they list.</summary>
public sealed class PresetEngine(
    IReadOnlyList<PerformancePreset> presets,
    ConfigStore store,
    ModAvailability availability,
    IConfigTransaction transaction,
    AppSettingsStore settingsStore)
{
    public const string ActiveIdPrefix = "preset:";

    private readonly ChangePlanner _planner = new(store, availability);

    public IReadOnlyList<PerformancePreset> Presets => presets;

    public PerformancePreset? Get(string id) => presets.FirstOrDefault(p => p.Id == id);

    public ChangePlan Preview(string id)
    {
        var preset = Get(id) ?? throw new KeyNotFoundException($"Unknown preset '{id}'.");
        return _planner.Plan(preset.Overrides.Select(o => (o.Ref, DesiredValue.Set(o.Value!))));
    }

    public async Task<PresetApplyResult> ApplyAsync(string id, CancellationToken ct = default)
    {
        var preset = Get(id) ?? throw new KeyNotFoundException($"Unknown preset '{id}'.");
        var plan = Preview(id);
        var result = await ChangePlanExecutor.ApplyAsync(plan, $"Preset {preset.Name}", transaction, store, ct).ConfigureAwait(false);
        if (result.IsSuccess)
            await settingsStore.SaveAsync(settingsStore.Current with { LastActiveProfileId = ActiveIdPrefix + preset.Id }, ct)
                .ConfigureAwait(false);
        return new PresetApplyResult(result, plan);
    }

    /// <summary>Id of the preset matching the current effective values, or null (CUSTOM).</summary>
    public string? DetectActive()
    {
        var matches = presets.Where(Matches).Select(p => p.Id).ToList();
        if (matches.Count == 0) return null;
        var last = settingsStore.Current.LastActiveProfileId;
        if (last is not null && last.StartsWith(ActiveIdPrefix, StringComparison.Ordinal))
        {
            var lastId = last[ActiveIdPrefix.Length..];
            if (matches.Contains(lastId)) return lastId;
        }
        return matches[0];
    }

    private bool Matches(PerformancePreset preset)
    {
        var considered = 0;
        foreach (var o in preset.Overrides)
        {
            if (availability.IsMissing(o.Mod)) continue;
            var effective = store.GetEffective(o.Ref);
            if (effective.IsUnknown) return false;
            if (!SettingValueConverter.ValuesEqual(effective.Resolved.Setting, effective.Value, o.Value)) return false;
            considered++;
        }
        return considered > 0;
    }
}
