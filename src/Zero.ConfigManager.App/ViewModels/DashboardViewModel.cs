using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.ViewModels;

public sealed class ModRowViewModel(ModStatusInfo info)
{
    private readonly ModStatusPresentation _status = ModStatusPresentation.For(info);

    public string Name { get; } = info.Mod.DisplayName;

    public string InstalledVersion { get; } = string.IsNullOrEmpty(info.InstalledVersion) ? "—" : info.InstalledVersion;

    public string TestedVersion { get; } = info.TestedVersion;

    public string StatusText => _status.Text;

    public StatusKind StatusKind => _status.Kind;
}

public sealed class NoticeViewModel(DiscoveryProblem problem)
{
    public string Message { get; } = problem.Message;

    public StatusKind Kind { get; } = problem.Severity switch
    {
        ProblemSeverity.Error => StatusKind.Error,
        ProblemSeverity.Warning => StatusKind.Warning,
        _ => StatusKind.Neutral,
    };
}

public sealed partial class DashboardViewModel : PageViewModelBase
{
    private readonly AppState _state;
    private readonly INavigationService _navigation;
    private readonly AppController _controller;
    private readonly BackupService _backups;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly IShellService _shell;
    private readonly CompatibilityRegistry _registry;
    private readonly TmlEnvironment _environment;
    private readonly ILogger<DashboardViewModel> _logger;

    public DashboardViewModel(AppState state, INavigationService navigation, AppController controller, BackupService backups,
        IDialogService dialogs, IToastService toasts, IShellService shell, CompatibilityRegistry registry, TmlEnvironment environment,
        ILogger<DashboardViewModel> logger)
    {
        _state = state;
        _navigation = navigation;
        _controller = controller;
        _backups = backups;
        _dialogs = dialogs;
        _toasts = toasts;
        _shell = shell;
        _registry = registry;
        _environment = environment;
        _logger = logger;
        _state.PropertyChanged += OnStatePropertyChanged;
        _state.StoreChanged += OnStoreChanged;
        Rebuild();
    }

    public AppState State => _state;

    public ObservableCollection<ModRowViewModel> Mods { get; } = [];

    public ObservableCollection<NoticeViewModel> Notices { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateBackupCommand), nameof(RescanCommand), nameof(ChooseFolderCommand))]
    private bool _isBusy;

    public bool IsLoading => _state.IsLoading;

    public bool HasError => _state.HasEnvironmentError;

    public bool IsReady => !_state.IsLoading && !_state.HasEnvironmentError;

    public string ErrorMessage => _state.ErrorMessage ?? "";

    public string InstallPathText => _state.DiscoveryResult?.InstallDir is { } dir ? dir : "tModLoader install folder not detected";

    public string SavePathText => _state.DiscoveryResult?.SaveDir is { } dir ? dir : "Save folder not detected";

    public string CompatText
    {
        get
        {
            var result = _state.DiscoveryResult;
            if (result is null) return "Checking…";
            var missing = result.Mods.Count(m => m.Status == ModStatus.Missing);
            if (missing > 0) return missing == 1 ? "1 mod missing" : $"{missing} mods missing";
            return result.Mods.Any(m => m.VersionMismatch) ? "Version differences" : "Compatible";
        }
    }

    public StatusKind CompatKind
    {
        get
        {
            var result = _state.DiscoveryResult;
            if (result is null) return StatusKind.Neutral;
            if (result.Mods.Any(m => m.Status == ModStatus.Missing)) return StatusKind.Warning;
            return result.Mods.Any(m => m.VersionMismatch) ? StatusKind.Warning : StatusKind.Success;
        }
    }

    public string SupportedModsText
    {
        get
        {
            var result = _state.DiscoveryResult;
            var detected = result?.Mods.Count(m => m.Status != ModStatus.Missing) ?? 0;
            return $"{detected} / {_registry.Mods.Count}";
        }
    }

    public string ActivePresetText => _state.ActivePresetName;

    public string ModifiedText => _state.ModifiedCount.ToString();

    public string PendingText => _state.PendingCount.ToString();

    public string LastBackupText => RelativeTime.Format(_state.LastBackup);

    private void OnStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.DiscoveryResult)) Rebuild();
        else OnPropertyChanged(string.Empty);
    }

    private void OnStoreChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        var result = _state.DiscoveryResult;
        Mods.Clear();
        if (result is not null)
            foreach (var info in result.Mods.OrderBy(m => m.Status == ModStatus.Enabled && !m.VersionMismatch ? 1 : 0).ThenBy(m => m.Mod.DisplayName))
                Mods.Add(new ModRowViewModel(info));
        Notices.Clear();
        if (result is not null)
            foreach (var problem in result.Problems.Where(p => p.Severity != ProblemSeverity.Info || p.Code != "ModConfigsMissing"))
                Notices.Add(new NoticeViewModel(problem));
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void ChoosePreset() => _navigation.NavigateTo(PageKey.Performance);

    [RelayCommand(CanExecute = nameof(IsNotBusy))]
    private async Task CreateBackupAsync()
    {
        var dir = _environment.ModConfigsDir;
        if (dir is null || !Directory.Exists(dir))
        {
            _toasts.Warning("There is no ModConfigs folder to back up yet.", "Backup");
            return;
        }
        IsBusy = true;
        try
        {
            var files = _registry.ConfigFileNames.Where(f => File.Exists(Path.Combine(dir, f))).ToList();
            if (files.Count == 0)
            {
                _toasts.Info("None of the managed config files exist yet, so there is nothing to back up.", "Backup");
                return;
            }
            var set = await _backups.CreateSetAsync("Manual backup", BackupKind.Manual, files);
            _toasts.Success($"Backup created ({set.Files.Count} config file(s)).", "Backup");
            await _state.RefreshAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Manual backup failed");
            _toasts.Error(ex.Message, "Backup failed");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void OpenModConfigs()
    {
        if (_shell.OpenFolder(_environment.ModConfigsDir)) return;
        if (_shell.OpenFolder(_environment.SaveDir))
            _toasts.Info("The ModConfigs folder does not exist yet, so the save folder was opened instead.", "Open folder");
        else
            _toasts.Warning("The ModConfigs folder could not be found.", "Open folder");
    }

    [RelayCommand(CanExecute = nameof(IsNotBusy))]
    private async Task RescanAsync()
    {
        IsBusy = true;
        try
        {
            await _controller.RescanAsync();
            _toasts.Info("Rescan finished.", "Rescan");
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(IsNotBusy))]
    private async Task ChooseFolderAsync()
    {
        var folder = await _dialogs.PickFolderAsync("Choose the tModLoader save folder (the one that contains ModConfigs)");
        if (folder is null) return;
        IsBusy = true;
        try
        {
            await _controller.SetManualSaveDirAsync(folder);
            if (_state.HasEnvironmentError)
                _toasts.Warning("That folder does not look like a tModLoader save folder.", "Folder");
        }
        finally { IsBusy = false; }
    }

    private bool IsNotBusy() => !IsBusy;

    protected override void Dispose(bool disposing)
    {
        if (!disposing) return;
        _state.PropertyChanged -= OnStatePropertyChanged;
        _state.StoreChanged -= OnStoreChanged;
    }
}
