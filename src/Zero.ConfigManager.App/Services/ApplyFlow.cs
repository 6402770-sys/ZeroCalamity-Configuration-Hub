using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Services;

/// <summary>What <see cref="ApplyFlow"/> needs to preview, confirm, apply and report one preset or profile.</summary>
/// <param name="Noun">"Preset" or "Profile": used in titles and toasts.</param>
/// <param name="Name">Display name of the preset/profile.</param>
/// <param name="Plan">The plan whose Status==Change items are listed in the confirm dialog.</param>
/// <param name="Touched">Every setting the preset/profile speaks for; pending changes on these are dropped after a successful apply.</param>
/// <param name="Apply">Performs the write (the plan is not re-applied by the flow).</param>
public sealed record ApplyRequest(string Noun, string Name, ChangePlan Plan, IReadOnlySet<SettingRef> Touched, Func<Task<ConfigTransactionResult>> Apply);

/// <summary>
/// The shared "preview → confirm → apply → toast" flow of presets and profiles (Performance and Profiles pages).
/// </summary>
public sealed class ApplyFlow(PendingChangeSet pending, IDialogService dialogs, IToastService toasts, ILogger<ApplyFlow> logger)
{
    public static IReadOnlyList<PreviewItemViewModel> PreviewItems(ChangePlan plan)
        => plan.Changes.Select(c => new PreviewItemViewModel(
            $"{c.Setting.Mod.DisplayName} · {c.Setting.Setting.Label}",
            $"{SettingValueFormatter.Format(c.Setting.Setting, c.Current)} → {SettingValueFormatter.Format(c.Setting.Setting, c.New)}")).ToList();

    /// <summary>Confirms and applies. Returns true when the write succeeded. <paramref name="busy"/> is called with true/false around the write.</summary>
    public async Task<bool> RunAsync(ApplyRequest request, Action<bool>? busy = null)
    {
        var items = PreviewItems(request.Plan);
        if (items.Count == 0)
        {
            toasts.Info($"{request.Name} already matches your settings.", request.Noun);
            return false;
        }

        var overlap = pending.Snapshot().Where(c => request.Touched.Contains(c.Ref)).ToList();
        var warnings = new List<string>();
        if (overlap.Count > 0)
            warnings.Add($"{overlap.Count} pending change{(overlap.Count == 1 ? "" : "s")} touch settings of this {request.Noun.ToLowerInvariant()} and will be discarded.");
        warnings.AddRange(request.Plan.Warnings);
        var warning = warnings.Count == 0 ? null : string.Join("\n", warnings);
        var summary = $"{items.Count} setting{(items.Count == 1 ? "" : "s")} will change. A backup is created before anything is written.";
        var confirmed = await dialogs.ShowAsync($"Apply {request.Name}?", new PresetConfirmViewModel(summary, warning, items), $"Apply {request.Name}");
        if (!confirmed) return false;

        busy?.Invoke(true);
        try
        {
            var result = await request.Apply();
            var ok = ReportResult(result, request.Noun, request.Name, items.Count);
            if (ok) foreach (var change in overlap) pending.Unstage(change.Ref);
            return ok;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logger.LogError(ex, "Applying {Noun} {Name} failed", request.Noun, request.Name);
            toasts.Error(ex.Message, $"{request.Noun} not applied");
        }
        finally { busy?.Invoke(false); }
        return false;
    }

    /// <summary>Shows the toast for a finished preset/profile write; returns true on success.</summary>
    public bool ReportResult(ConfigTransactionResult result, string noun, string name, int changeCount)
    {
        switch (result.Status)
        {
            case TransactionStatus.Success:
                toasts.Success(changeCount == 0 ? $"{name} applied." : $"{name} applied: {changeCount} setting(s) changed.", $"{noun} applied");
                return true;
            case TransactionStatus.BlockedGameRunning:
                toasts.Warning($"tModLoader is running, so nothing was written. Close the game and apply the {noun.ToLowerInvariant()} again.", "Game is running");
                return false;
            case TransactionStatus.RolledBack:
                toasts.Error($"Writing failed and your files were restored. {result.Errors.FirstOrDefault()}", $"{noun} not applied");
                return false;
            default:
                toasts.Error(result.Errors.FirstOrDefault() ?? $"The {noun.ToLowerInvariant()} could not be applied.", $"{noun} not applied");
                return false;
        }
    }
}
