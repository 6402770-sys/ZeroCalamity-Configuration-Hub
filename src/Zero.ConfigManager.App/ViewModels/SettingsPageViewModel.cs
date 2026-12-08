using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>The Settings page: folder overrides, apply-when-closed, backup retention, shortcuts and About.</summary>
public sealed partial class SettingsPageViewModel : PageViewModelBase
{
    public const int MinRetention = 10;
    public const int MaxRetention = 500;

    private readonly AppSettingsStore _settings;
    private readonly AppController _controller;
    private readonly AppState _state;
    private readonly AppPaths _paths;
    private readonly RuntimeOverrides _overrides;
    private readonly CompatibilityRegistry _registry;
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IToastService _toasts;
    private readonly ILogger<SettingsPageViewModel> _logger;
    private bool _loading = true;

    public SettingsPageViewModel(AppSettingsStore settings, AppController controller, AppState state, AppPaths paths, CompatibilityRegistry registry,
        IDialogService dialogs, IShellService shell, IToastService toasts, ILogger<SettingsPageViewModel> logger,
        RuntimeOverrides? overrides = null)
    {
        _overrides = overrides ?? RuntimeOverrides.None;
        _settings = settings;
        _controller = controller;
        _state = state;
        _paths = paths;
        _registry = registry;
        _dialogs = dialogs;
        _shell = shell;
        _toasts = toasts;
        _logger = logger;
        _applyWhenClosed = settings.Current.ApplyPendingWhenGameCloses;
        _backupRetention = Math.Clamp(settings.Current.BackupRetention, MinRetention, MaxRetention);
        _state.PropertyChanged += OnStatePropertyChanged;
        _loading = false;
    }

    public double RetentionMinimum => MinRetention;

    public double RetentionMaximum => MaxRetention;

    public string InstallDirText => _state.DiscoveryResult?.InstallDir ?? "Not found";

    public string SaveDirText => _state.DiscoveryResult?.SaveDir ?? "Not found";

    public string ModConfigsDirText => _state.DiscoveryResult?.ModConfigsDir ?? "Not found";

    public bool IsInstallManual => !string.IsNullOrWhiteSpace(_settings.Current.ManualInstallDir);

    public bool IsSaveManual => !string.IsNullOrWhiteSpace(_settings.Current.ManualSaveDir);

    public string InstallSourceText => IsInstallManual ? "Set manually" : "Detected automatically";

    public string SaveSourceText => _overrides.SaveDir is not null
        ? "Forced by --save-dir (sandbox, not remembered)"
        : IsSaveManual ? "Set manually" : "Detected automatically";

    [ObservableProperty]
    private bool _applyWhenClosed;

    [ObservableProperty]
    private double _backupRetention;

    public string AppVersion
    {
        get
        {
            var info = typeof(SettingsPageViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(info)) return "1.0.0";
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
    }

    public string ModpackName => string.IsNullOrWhiteSpace(_registry.ModpackName) ? "Unknown" : _registry.ModpackName;

    public string ModpackId => string.IsNullOrWhiteSpace(_registry.ModpackId) ? "Unknown" : _registry.ModpackId;

    public string RegistryGenerated => _registry.GeneratedUtc is { } t ? t.ToLocalTime().ToString("d MMM yyyy, HH:mm") : "Unknown";

    public string SchemaVersion => _registry.SchemaVersion.ToString();

    public string PrivacyText => "No telemetry. Works offline. Only client-side config files in ModConfigs are modified.";

    partial void OnApplyWhenClosedChanged(bool value)
    {
        if (_loading) return;
        _ = SaveAsync(s => s with { ApplyPendingWhenGameCloses = value }, refreshState: true);
    }

    partial void OnBackupRetentionChanged(double value)
    {
        if (_loading) return;
        var clamped = (int)Math.Clamp(Math.Round(value), MinRetention, MaxRetention);
        if (clamped != _settings.Current.BackupRetention) _ = SaveAsync(s => s with { BackupRetention = clamped }, refreshState: false);
    }

    private void OnStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppState.DiscoveryResult)) RaisePaths();
    }

    private void RaisePaths()
    {
        OnPropertyChanged(nameof(InstallDirText));
        OnPropertyChanged(nameof(SaveDirText));
        OnPropertyChanged(nameof(ModConfigsDirText));
        OnPropertyChanged(nameof(IsInstallManual));
        OnPropertyChanged(nameof(IsSaveManual));
        OnPropertyChanged(nameof(InstallSourceText));
        OnPropertyChanged(nameof(SaveSourceText));
    }

    private async Task SaveAsync(Func<AppSettings, AppSettings> change, bool refreshState)
    {
        try
        {
            await _settings.SaveAsync(change(_settings.Current));
            if (refreshState) await _state.RefreshAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save settings.json");
            _toasts.Error("The setting could not be saved.", "Settings");
        }
    }

    [RelayCommand]
    private Task BrowseSaveAsync() => BrowseAsync("Choose the tModLoader save folder", SaveDirText, (s, p) => s with { ManualSaveDir = p });

    [RelayCommand]
    private Task BrowseInstallAsync() => BrowseAsync("Choose the tModLoader install folder", InstallDirText, (s, p) => s with { ManualInstallDir = p });

    private async Task BrowseAsync(string title, string current, Func<AppSettings, string, AppSettings> set)
    {
        var folder = await _dialogs.PickFolderAsync(title, Directory.Exists(current) ? current : null);
        if (string.IsNullOrWhiteSpace(folder)) return;
        await SaveAndRescanAsync(s => set(s, folder));
    }

    [RelayCommand]
    private Task AutoSaveAsync() => SaveAndRescanAsync(s => s with { ManualSaveDir = null });

    [RelayCommand]
    private Task AutoInstallAsync() => SaveAndRescanAsync(s => s with { ManualInstallDir = null });

    private async Task SaveAndRescanAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await _settings.SaveAsync(change(_settings.Current));
            await _controller.RescanAsync();
            RaisePaths();
            var warning = _state.DiscoveryResult?.Problems.FirstOrDefault(p => p.Code is "ManualInstallInvalid" or "ManualSaveInvalid");
            if (warning is not null) _toasts.Warning(warning.Message, "Folder not used");
            else _toasts.Success("Folders updated and your configs were reloaded.", "Settings");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save settings.json");
            _toasts.Error("The folder could not be saved.", "Settings");
        }
    }

    [RelayCommand]
    private void OpenLogs()
    {
        if (!_shell.OpenFolder(_paths.Logs)) _toasts.Warning("The logs folder does not exist yet.", "Open folder");
    }

    [RelayCommand]
    private void OpenBackups()
    {
        if (!_shell.OpenFolder(_paths.Backups)) _toasts.Warning("The backups folder does not exist yet.", "Open folder");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _state.PropertyChanged -= OnStatePropertyChanged;
    }
}
