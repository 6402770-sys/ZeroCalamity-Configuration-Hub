using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.ViewModels;

public sealed class BackupFileViewModel(BackupSetViewModel owner, string fileName, bool existed)
{
    public BackupSetViewModel Owner { get; } = owner;

    public string FileName { get; } = fileName;

    public bool Existed { get; } = existed;

    public string StateText => Existed ? "Existed" : "New (did not exist)";

    public string StateTooltip => Existed ? "This file was saved in the backup." : "The file did not exist then; restoring it removes the current file.";
}

public sealed partial class BackupSetViewModel : ObservableObject
{
    public BackupSetViewModel(BackupSet set, bool canDelete)
    {
        Set = set;
        CanDelete = canDelete;
        Files = set.Files.Select(f => new BackupFileViewModel(this, f.FileName, f.Existed)).ToList();
    }

    public BackupSet Set { get; }

    public string Id => Set.Id;

    public string DateText => Set.CreatedUtc.ToLocalTime().ToString("ddd d MMM yyyy, HH:mm");

    public string Reason => string.IsNullOrWhiteSpace(Set.Reason) ? "No reason recorded" : Set.Reason;

    public string KindText => Set.Kind switch { BackupKind.Auto => "Automatic", BackupKind.Manual => "Manual", _ => "Full snapshot" };

    public StatusKind KindTone => Set.Kind == BackupKind.Auto ? StatusKind.Neutral : StatusKind.Success;

    public string FileCountText => Set.Files.Count == 1 ? "1 file" : $"{Set.Files.Count} files";

    public bool IsValid => Set.IsValid;

    public string ValidityText => Set.IsValid ? "Valid" : "Damaged";

    public StatusKind ValidityTone => Set.IsValid ? StatusKind.Success : StatusKind.Error;

    public string? InvalidReason => Set.InvalidReason;

    public IReadOnlyList<BackupFileViewModel> Files { get; }

    /// <summary>False for the last valid backup (the service refuses to delete it).</summary>
    public bool CanDelete { get; }

    public string? DeleteTooltip => CanDelete ? "Delete this backup" : "This is the last valid backup, so it is kept.";

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}

public sealed partial class BackupsViewModel : PageViewModelBase
{
    private readonly BackupService _backups;
    private readonly AppState _state;
    private readonly CompatibilityRegistry _registry;
    private readonly TmlEnvironment _environment;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly ILogger<BackupsViewModel> _logger;

    public BackupsViewModel(BackupService backups, AppState state, CompatibilityRegistry registry, TmlEnvironment environment,
        IDialogService dialogs, IToastService toasts, ILogger<BackupsViewModel> logger)
    {
        _backups = backups;
        _state = state;
        _registry = registry;
        _environment = environment;
        _dialogs = dialogs;
        _toasts = toasts;
        _logger = logger;
        _state.PropertyChanged += OnStatePropertyChanged;
        _ = ReloadAsync();
    }

    public ObservableCollection<BackupSetViewModel> Sets { get; } = [];

    public bool HasSets => Sets.Count > 0;

    public bool IsGameRunning => _state.IsGameRunning;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRestore))]
    private bool _isBusy;

    public bool CanRestore => !_state.IsGameRunning && !IsBusy;

    private void OnStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.IsGameRunning)) return;
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(CanRestore));
        RestoreAllCommand.NotifyCanExecuteChanged();
        RestoreFileCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value)
    {
        RestoreAllCommand.NotifyCanExecuteChanged();
        RestoreFileCommand.NotifyCanExecuteChanged();
    }

    private async Task ReloadAsync()
    {
        try
        {
            var all = (await _backups.ListAsync()).OrderByDescending(s => s.CreatedUtc).ToList();
            var validCount = all.Count(s => s.IsValid);
            var expanded = Sets.Where(s => s.IsExpanded).Select(s => s.Id).ToHashSet();
            Sets.Clear();
            foreach (var set in all)
                Sets.Add(new BackupSetViewModel(set, canDelete: !(set.IsValid && validCount <= 1)) { IsExpanded = expanded.Contains(set.Id) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not list backups");
            _toasts.Error("The backups folder could not be read.", "Backups");
        }
        OnPropertyChanged(nameof(HasSets));
        IsLoaded = true;
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        var dir = _environment.ModConfigsDir;
        if (dir is null || !Directory.Exists(dir))
        {
            _toasts.Warning("There is no ModConfigs folder to back up yet.", "Backup");
            return;
        }
        var files = _registry.ConfigFileNames.Where(f => File.Exists(Path.Combine(dir, f))).ToList();
        if (files.Count == 0)
        {
            _toasts.Info("None of the managed config files exist yet, so there is nothing to back up.", "Backup");
            return;
        }
        await RunAsync(async () =>
        {
            var set = await _backups.CreateSetAsync("Manual backup", BackupKind.Manual, files);
            _toasts.Success($"Backup created ({set.Files.Count} config file(s)).", "Backup");
        });
    }

    [RelayCommand]
    private async Task FullSnapshotAsync()
    {
        if (_environment.ModConfigsDir is null)
        {
            _toasts.Warning("There is no ModConfigs folder to back up yet.", "Backup");
            return;
        }
        await RunAsync(async () =>
        {
            var set = await _backups.CreateFullSnapshotAsync("Manual full snapshot");
            _toasts.Success($"Full snapshot created ({set.Files.Count} config file(s) recorded).", "Backup");
        });
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAllAsync(BackupSetViewModel? set)
    {
        if (set is not { IsValid: true }) return;
        var ok = await _dialogs.ConfirmAsync($"Restore the backup from {set.DateText}?",
            $"All {set.FileCountText} of this backup are written back to your ModConfigs folder, replacing your current settings. " +
            "A backup of the current state is taken first, so you can undo this from the list.", "Restore all", isDanger: true);
        if (!ok) return;
        await RunAsync(async () => Report(await _backups.RestoreSetAsync(set.Id), $"Restored {set.FileCountText}."));
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreFileAsync(BackupFileViewModel? file)
    {
        if (file is null) return;
        var set = file.Owner;
        var ok = await _dialogs.ConfirmAsync($"Restore {file.FileName}?",
            $"This file is written back from the backup of {set.DateText}, replacing the current one. A backup of the current state is taken first.",
            "Restore file", isDanger: true);
        if (!ok) return;
        await RunAsync(async () => Report(await _backups.RestoreFileAsync(set.Id, file.FileName), $"Restored {file.FileName}."));
    }

    [RelayCommand]
    private async Task DeleteAsync(BackupSetViewModel? set)
    {
        if (set is null) return;
        if (!set.CanDelete)
        {
            _toasts.Info("This is the last valid backup, so it is kept.", "Backups");
            return;
        }
        var ok = await _dialogs.ConfirmAsync("Delete this backup?",
            $"The backup from {set.DateText} ({set.FileCountText}) is removed permanently. Your current settings are not changed.", "Delete", isDanger: true);
        if (!ok) return;
        await RunAsync(async () =>
        {
            switch (await _backups.DeleteAsync(set.Id))
            {
                case BackupDeleteResult.Deleted: _toasts.Info("Backup deleted.", "Backups"); break;
                case BackupDeleteResult.RefusedLastValidSet: _toasts.Warning("The last valid backup is always kept.", "Backups"); break;
                default: _toasts.Warning("That backup no longer exists.", "Backups"); break;
            }
        });
    }

    private void Report(ConfigTransactionResult result, string success)
    {
        switch (result.Status)
        {
            case TransactionStatus.Success: _toasts.Success(success, "Backup restored"); break;
            case TransactionStatus.BlockedGameRunning:
                _toasts.Warning("tModLoader is running, so nothing was restored. Close the game and try again.", "Game is running");
                break;
            case TransactionStatus.RolledBack:
                _toasts.Error($"Restoring failed and your files were put back. {result.Errors.FirstOrDefault()}", "Not restored");
                break;
            default: _toasts.Error(result.Errors.FirstOrDefault() ?? "The backup could not be restored.", "Not restored"); break;
        }
    }

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        try
        {
            await work();
            await _state.RefreshAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Backup operation failed");
            _toasts.Error(ex.Message, "Backups");
        }
        finally { IsBusy = false; }
        await ReloadAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _state.PropertyChanged -= OnStatePropertyChanged;
    }
}
