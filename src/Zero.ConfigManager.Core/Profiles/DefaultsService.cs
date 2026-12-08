using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.Profiles;

/// <summary>Plans and applies "reset to default" (removes the property; tModLoader omits defaults).</summary>
public sealed class DefaultsService(ConfigStore store, ModAvailability availability, IConfigTransaction transaction)
{
    private readonly ChangePlanner _planner = new(store, availability);

    public ChangePlan PlanResetSetting(SettingRef reference)
        => _planner.Plan([(reference, DesiredValue.ResetToDefault)]);

    public ChangePlan PlanResetConfig(string mod, string config)
    {
        var resolved = store.Registry.FindConfig(mod, config)
            ?? throw new KeyNotFoundException($"'{mod}/{config}' is not in the registry.");
        return _planner.Plan(resolved.Config.Settings
            .Select(s => (new SettingRef(mod, config, s.Key), DesiredValue.ResetToDefault)));
    }

    /// <summary>Every currently modified setting of an installed mod.</summary>
    public ChangePlan PlanResetAll()
        => _planner.Plan(store.GetAllEffective()
            .Where(e => e.IsModified && !availability.IsMissing(e.Resolved.Mod.InternalName))
            .Select(e => (e.Ref, DesiredValue.ResetToDefault)));

    public Task<ConfigTransactionResult> ApplyAsync(ChangePlan plan, string reason, CancellationToken ct = default)
        => ChangePlanExecutor.ApplyAsync(plan, reason, transaction, store, ct);
}
