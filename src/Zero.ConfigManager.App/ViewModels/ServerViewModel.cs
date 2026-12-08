using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.ServerConfig;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>One property row of the Server page (a difference, or a key that already has the wanted value).</summary>
public sealed class ServerChangeViewModel(ServerChange change)
{
    public string Label { get; } = change.Label;

    public string CurrentText { get; } = change.CurrentText;

    public string DesiredText { get; } = change.DesiredText;

    public bool IsReset { get; } = change.IsReset;

    public bool ReloadRequired { get; } = change.ReloadRequired;

    public string? Reason { get; } = change.Reason;

    public bool HasReason => !string.IsNullOrWhiteSpace(Reason);

    public string Path { get; } = change.Path;
}

/// <summary>One config class (one file) with its rows.</summary>
public sealed class ServerConfigGroupViewModel(ServerConfigPlan plan, bool showTitle, bool differences)
{
    public string FileName { get; } = plan.FileName;

    public string Title { get; } = plan.ConfigDisplay;

    /// <summary>Config sub-header is shown only when the mod has more than one listed config.</summary>
    public bool ShowTitle { get; } = showTitle;

    public bool WillCreate { get; } = differences && plan.WillCreate;

    public IReadOnlyList<ServerChangeViewModel> Rows { get; } =
        (differences ? plan.Changes : plan.AlreadyAsDesired).Select(c => new ServerChangeViewModel(c)).ToList();
}

/// <summary>A mod header with its configs.</summary>
public sealed class ServerModGroupViewModel(string title, IReadOnlyList<ServerConfigGroupViewModel> configs)
{
    public string Title { get; } = title;

    public IReadOnlyList<ServerConfigGroupViewModel> Configs { get; } = configs;

    public string CountText
    {
        get
        {
            var n = Configs.Sum(c => c.Rows.Count);
            return n == 1 ? "1 setting" : $"{n} settings";
        }
    }
}

/// <summary>The Server page: shows what the ZERO server-side configuration would change and applies it in one transaction.</summary>
public sealed partial class ServerViewModel : PageViewModelBase
{
    private readonly ServerConfigService _service;
    private readonly AppState _state;
    private readonly TmlEnvironment _environment;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly IShellService _shell;
    private readonly ApplyFlow _flow;
    private readonly ILogger<ServerViewModel> _logger;
    private int _loadVersion;
    private Task? _latestLoad;
    private ServerPlan? _plan;

    public ServerViewModel(ServerConfigService service, AppState state, TmlEnvironment environment, IDialogService dialogs,
        IToastService toasts, IShellService shell, ApplyFlow flow, ILogger<ServerViewModel> logger)
    {
        _service = service;
        _state = state;
        _environment = environment;
        _dialogs = dialogs;
        _toasts = toasts;
        _shell = shell;
        _flow = flow;
        _logger = logger;
        _state.StoreChanged += OnStoreChanged;
        _state.PropertyChanged += OnStatePropertyChanged;
        _ = ReloadAsync();
    }

    /// <summary>Differences grouped by mod, then config.</summary>
    public ObservableCollection<ServerModGroupViewModel> Mods { get; } = [];

    /// <summary>The listed keys that already have the wanted value, grouped the same way (collapsed on the page).</summary>
    public ObservableCollection<ServerModGroupViewModel> AlreadyMods { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    public bool IsGameRunning => _state.IsGameRunning;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApply), nameof(ApplyTooltip))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDifferences), nameof(IsApplied), nameof(CanApply), nameof(ApplyTooltip), nameof(StatusText), nameof(StatusKind), nameof(SummaryText))]
    private int _differenceCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblems), nameof(IsApplied), nameof(CanApply), nameof(ApplyTooltip), nameof(StatusText), nameof(StatusKind))]
    private int _problemCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AlreadyText), nameof(HasAlready))]
    private int _alreadyCount;

    [ObservableProperty]
    private string _skippedText = "";

    [ObservableProperty]
    private string _detailText = "";

    public bool HasDifferences => DifferenceCount > 0;

    public bool HasProblems => ProblemCount > 0;

    public bool HasAlready => AlreadyCount > 0;

    public bool HasSkipped => SkippedText.Length > 0;

    public bool IsApplied => IsLoaded && DifferenceCount == 0 && ProblemCount == 0;

    public string AlreadyText => $"Already as desired ({AlreadyCount})";

    public bool CanApply => IsLoaded && !IsBusy && !_state.IsGameRunning && DifferenceCount > 0 && ProblemCount == 0;

    public string? ApplyTooltip =>
        _state.IsGameRunning ? "tModLoader is running. Close the game to apply the server config."
        : ProblemCount > 0 ? "Fix the problem listed above first."
        : IsLoaded && DifferenceCount == 0 ? "The server config is already applied."
        : null;

    public string StatusText =>
        !IsLoaded ? "Checking…"
        : ProblemCount > 0 ? "Needs attention"
        : DifferenceCount > 0 && _state.IsGameRunning ? "Game running"
        : DifferenceCount > 0 ? (DifferenceCount == 1 ? "1 difference" : $"{DifferenceCount} differences")
        : "Server config applied";

    public StatusKind StatusKind =>
        !IsLoaded ? StatusKind.Neutral
        : ProblemCount > 0 ? StatusKind.Error
        : DifferenceCount > 0 ? StatusKind.Warning
        : StatusKind.Success;

    public string SummaryText => DifferenceCount == 0 ? "" : DetailText;

    private void OnStoreChanged(object? sender, EventArgs e) => _ = ReloadAsync();

    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.IsGameRunning)) return;
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(ApplyTooltip));
        OnPropertyChanged(nameof(StatusText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => ApplyCommand.NotifyCanExecuteChanged();

    partial void OnIsLoadedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsApplied));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(ApplyTooltip));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusKind));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Plans again from the files on disk (the latest call wins when several overlap).</summary>
    public Task ReloadAsync() => _latestLoad = LoadAsync(++_loadVersion);

    private async Task LoadAsync(int version)
    {
        ServerPlan plan;
        try { plan = await Task.Run(_service.Plan); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Planning the server config failed");
            plan = ServerPlan.Unavailable($"The server config could not be checked: {ex.Message}");
        }
        if (version != _loadVersion)
        {
            // A newer plan was requested meanwhile: finish together with it so callers see the final state.
            if (_latestLoad is { } latest) await latest;
            return;
        }
        Show(plan);
    }

    private void Show(ServerPlan plan)
    {
        _plan = plan;
        Fill(Mods, plan.Configs.Where(c => c.Changes.Count > 0), differences: true);
        Fill(AlreadyMods, plan.Configs.Where(c => c.AlreadyAsDesired.Count > 0), differences: false);
        Problems.Clear();
        foreach (var p in plan.Problems) Problems.Add(p);
        SkippedText = plan.SkippedMods.Count == 0
            ? ""
            : $"Skipped (not installed): {string.Join(", ", plan.SkippedMods)}. No files are created for them.";
        OnPropertyChanged(nameof(HasSkipped));

        var parts = new List<string> { $"{plan.ChangeCount} setting{(plan.ChangeCount == 1 ? "" : "s")} in {plan.FileCount} file{(plan.FileCount == 1 ? "" : "s")}" };
        if (plan.ResetCount > 0) parts.Add($"{plan.ResetCount} reset to default");
        if (plan.CreateCount > 0) parts.Add($"{plan.CreateCount} new file{(plan.CreateCount == 1 ? "" : "s")}");
        if (plan.ReloadCount > 0) parts.Add($"{plan.ReloadCount} need a mod reload");
        DetailText = string.Join(" · ", parts);

        AlreadyCount = plan.AlreadyAsDesiredCount;
        ProblemCount = plan.Problems.Count;
        DifferenceCount = plan.ChangeCount;
        IsLoaded = true;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusKind));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(IsApplied));
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(ApplyTooltip));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    private static void Fill(ObservableCollection<ServerModGroupViewModel> target, IEnumerable<ServerConfigPlan> configs, bool differences)
    {
        target.Clear();
        foreach (var mod in configs.GroupBy(c => c.Mod, StringComparer.Ordinal))
        {
            var list = mod.ToList();
            var groups = list.Select(c => new ServerConfigGroupViewModel(c, list.Count > 1, differences)).ToList();
            target.Add(new ServerModGroupViewModel(list[0].ModDisplay, groups));
        }
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private void OpenFolder()
    {
        if (_shell.OpenFolder(_environment.ModConfigsDir)) return;
        if (_shell.OpenFolder(_environment.SaveDir))
            _toasts.Info("The ModConfigs folder does not exist yet, so the save folder was opened instead.", "Open folder");
        else
            _toasts.Warning("The ModConfigs folder could not be found.", "Open folder");
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_plan is not { ChangeCount: > 0 } plan) return;
        var reload = plan.ReloadCount > 0
            ? $"\n\n{plan.ReloadCount} of them are marked \"reload required\": tModLoader asks everyone to reload the mods the next time a world is loaded."
            : "";
        var resets = plan.ResetCount > 0 ? $", {plan.ResetCount} of them reset to the mod's default" : "";
        var creates = plan.CreateCount > 0 ? $" {plan.CreateCount} new config file{(plan.CreateCount == 1 ? " is" : "s are")} created." : "";
        var ok = await _dialogs.ConfirmAsync("Apply the ZERO server config?",
            $"{plan.ChangeCount} setting{(plan.ChangeCount == 1 ? "" : "s")} in {plan.FileCount} file{(plan.FileCount == 1 ? "" : "s")} will change{resets}.{creates} " +
            $"Properties this app does not know are kept. A backup is created before anything is written.{reload}",
            "Apply server config");
        if (!ok) return;

        IsBusy = true;
        try
        {
            var result = await _service.ApplyAsync();
            _flow.ReportResult(result, "Server config", "ZERO server config", plan.ChangeCount);
            await _state.RefreshAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Applying the server config failed");
            _toasts.Error(ex.Message, "Server config not applied");
        }
        finally { IsBusy = false; }
        await ReloadAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing) return;
        _state.StoreChanged -= OnStoreChanged;
        _state.PropertyChanged -= OnStatePropertyChanged;
        _loadVersion++;
    }
}
