using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Profiles;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>One of the read-only official profiles (a performance preset).</summary>
public sealed partial class OfficialProfileRowViewModel(OfficialProfile profile) : ObservableObject
{
    public OfficialProfile Profile { get; } = profile;

    public string Name => Profile.Name;

    public string Description => Profile.Description;

    [ObservableProperty]
    private bool _isActive;
}

/// <summary>A personal profile card; invalid files show <see cref="Error"/> and only allow Delete.</summary>
public sealed partial class PersonalProfileViewModel(ProfileInfo info, bool isActive) : ObservableObject
{
    public ProfileInfo Info { get; } = info;

    public string Id => Info.Id;

    public string Name => Info.Name;

    public string Description => Info.Document?.Description ?? "";

    public bool HasDescription => Description.Length > 0;

    public bool IsValid => Info.IsValid;

    public string? Error => Info.Error;

    public bool IsActive { get; } = isActive;

    public string CreatedText => Info.Document?.CreatedUtc is { } t ? $"Created {t.ToLocalTime():d MMM yyyy, HH:mm}" : "";

    public string CountText
    {
        get
        {
            var n = Info.Document?.Settings.Values.Sum(s => s.Count) ?? 0;
            return n == 1 ? "1 setting" : $"{n} settings";
        }
    }
}

public sealed partial class ProfilesViewModel : PageViewModelBase
{
    private const string ProfileFilter = "ZERO profile (*.zcprofile.json)|*.zcprofile.json|All files (*.*)|*.*";

    private readonly ProfileService _profiles;
    private readonly PresetEngine _engine;
    private readonly AppSettingsStore _settings;
    private readonly AppState _state;
    private readonly PendingChangeSet _pending;
    private readonly ApplyFlow _flow;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly ILogger<ProfilesViewModel> _logger;

    public ProfilesViewModel(ProfileService profiles, PresetEngine engine, AppSettingsStore settings, AppState state, PendingChangeSet pending,
        ApplyFlow flow, IDialogService dialogs, IToastService toasts, ILogger<ProfilesViewModel> logger)
    {
        _profiles = profiles;
        _engine = engine;
        _settings = settings;
        _state = state;
        _pending = pending;
        _flow = flow;
        _dialogs = dialogs;
        _toasts = toasts;
        _logger = logger;
        Official = profiles.OfficialProfiles.Select(p => new OfficialProfileRowViewModel(p)).ToList();
        UpdateOfficialActive();
        _state.PropertyChanged += OnStatePropertyChanged;
        _state.StoreChanged += OnStoreChanged;
        _ = ReloadAsync();
    }

    public IReadOnlyList<OfficialProfileRowViewModel> Official { get; }

    public ObservableCollection<PersonalProfileViewModel> Personal { get; } = [];

    public bool HasPersonal => Personal.Count > 0;

    public bool IsGameRunning => _state.IsGameRunning;

    [ObservableProperty]
    private bool _isLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyNow))]
    private bool _isBusy;

    public bool CanApplyNow => !_state.IsGameRunning && !IsBusy;

    private void OnStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppState.IsGameRunning)) return;
        OnPropertyChanged(nameof(IsGameRunning));
        OnPropertyChanged(nameof(CanApplyNow));
        NotifyApplyCommands();
    }

    private void OnStoreChanged(object? sender, EventArgs e) => UpdateOfficialActive();

    private void UpdateOfficialActive()
    {
        var active = _state.ActivePresetId ?? _engine.DetectActive();
        foreach (var row in Official) row.IsActive = row.Profile.PresetId == active;
    }

    private void NotifyApplyCommands()
    {
        ApplyOfficialCommand.NotifyCanExecuteChanged();
        ApplyPersonalCommand.NotifyCanExecuteChanged();
    }

    partial void OnIsBusyChanged(bool value) => NotifyApplyCommands();

    private async Task ReloadAsync()
    {
        try
        {
            var list = await _profiles.ListAsync();
            var activeId = _settings.Current.LastActiveProfileId;
            Personal.Clear();
            foreach (var info in list.OrderBy(i => i.Document?.CreatedUtc ?? DateTimeOffset.MinValue).Reverse())
                Personal.Add(new PersonalProfileViewModel(info, activeId == ProfileService.ActiveIdPrefix + info.Id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not list profiles");
            _toasts.Error("The profiles folder could not be read.", "Profiles");
        }
        OnPropertyChanged(nameof(HasPersonal));
        IsLoaded = true;
    }

    // ---- official -------------------------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanApplyNow))]
    private async Task ApplyOfficialAsync(OfficialProfileRowViewModel? row)
    {
        if (row is null) return;
        var preset = _engine.Get(row.Profile.PresetId);
        if (preset is null) return;
        var request = new ApplyRequest("Preset", row.Name, _engine.Preview(preset.Id), preset.Overrides.Select(o => o.Ref).ToHashSet(),
            async () => (await _engine.ApplyAsync(preset.Id)).Result);
        await _flow.RunAsync(request, busy => IsBusy = busy);
        await ReloadAsync();
    }

    // ---- personal -------------------------------------------------------------------------------------------------

    [RelayCommand(CanExecute = nameof(CanApplyNow))]
    private async Task ApplyPersonalAsync(PersonalProfileViewModel? card)
    {
        if (card is not { IsValid: true }) return;
        try
        {
            var plan = await _profiles.PreviewApplyAsync(card.Id);
            var request = new ApplyRequest("Profile", card.Name, plan, plan.Items.Select(i => i.Ref).ToHashSet(),
                async () => (await _profiles.ApplyAsync(card.Id)).Result);
            await _flow.RunAsync(request, busy => IsBusy = busy);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Applying profile {Id} failed", card.Id);
            _toasts.Error(ex.Message, "Profile not applied");
        }
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task RenameAsync(PersonalProfileViewModel? card)
    {
        if (card is not { IsValid: true }) return;
        var content = new ProfileDetailsDialogViewModel(false, card.Name);
        if (!await _dialogs.ShowAsync("Rename profile", content, "Rename")) return;
        await RunAsync(async () =>
        {
            await _profiles.RenameAsync(card.Id, Trim(content.Name));
            _toasts.Success($"Renamed to {Trim(content.Name)}.", "Profile");
        });
    }

    [RelayCommand]
    private async Task DuplicateAsync(PersonalProfileViewModel? card)
    {
        if (card is not { IsValid: true }) return;
        await RunAsync(async () =>
        {
            var copy = await _profiles.DuplicateAsync(card.Id);
            _toasts.Success($"Created {copy.Name}.", "Profile duplicated");
        });
    }

    [RelayCommand]
    private async Task ExportAsync(PersonalProfileViewModel? card)
    {
        if (card is not { IsValid: true }) return;
        var suggested = Slug(card.Name) + ProfileService.FileSuffix;
        var path = await _dialogs.PickSaveFileAsync("Export profile", ProfileFilter, suggested);
        if (path is null) return;
        await RunAsync(async () =>
        {
            await _profiles.ExportAsync(card.Id, path);
            _toasts.Success($"Saved to {Path.GetFileName(path)}.", "Profile exported");
        }, reload: false);
    }

    [RelayCommand]
    private async Task DeleteAsync(PersonalProfileViewModel? card)
    {
        if (card is null) return;
        var ok = await _dialogs.ConfirmAsync($"Delete {card.Name}?",
            "The profile file is removed from your profiles folder. Your current game settings are not changed.", "Delete", isDanger: true);
        if (!ok) return;
        await RunAsync(async () =>
        {
            await _profiles.DeleteAsync(card.Id);
            _toasts.Info($"Deleted {card.Name}.", "Profile");
        });
    }

    [RelayCommand]
    private async Task SaveCurrentAsync()
    {
        var content = new ProfileDetailsDialogViewModel(true);
        if (!await _dialogs.ShowAsync("Save current settings as profile", content, "Save")) return;
        await RunAsync(async () =>
        {
            var info = await _profiles.CreateFromCurrentAsync(Trim(content.Name), content.Description.Trim());
            _toasts.Success($"Saved {info.Name} with {new PersonalProfileViewModel(info, false).CountText}.", "Profile saved");
        });
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var path = await _dialogs.PickOpenFileAsync("Import profile", "ZERO profile (*.zcprofile.json;*.json)|*.zcprofile.json;*.json|All files (*.*)|*.*");
        if (path is null) return;
        try
        {
            var preview = await _profiles.ImportPreviewAsync(path);
            var content = new ImportPreviewViewModel(preview);
            var choice = await _dialogs.ShowChoiceAsync($"Import {content.ProfileName}", content, "Save and apply", "Save only");
            if (choice == DialogChoice.Cancel || !preview.CanImport) return;

            var apply = choice == DialogChoice.Primary;
            var result = await _profiles.ImportAsync(preview, apply);
            if (result.Applied is { } applied)
            {
                var changed = applied.Plan.Changes.Count();
                if (_flow.ReportResult(applied.Result, "Profile", result.Saved.Name, changed))
                {
                    var touched = applied.Plan.Items.Select(i => i.Ref).ToHashSet();
                    foreach (var c in _pending.Snapshot().Where(c => touched.Contains(c.Ref))) _pending.Unstage(c.Ref);
                }
                else
                {
                    _toasts.Info($"{result.Saved.Name} was saved but not applied.", "Profile imported");
                }
            }
            else
            {
                _toasts.Success($"{result.Saved.Name} was added to your profiles.", "Profile imported");
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "Importing a profile failed");
            _toasts.Error(ex.Message, "Import failed");
        }
        await ReloadAsync();
    }

    private async Task RunAsync(Func<Task> work, bool reload = true)
    {
        try { await work(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogError(ex, "Profile operation failed");
            _toasts.Error(ex.Message, "Profile");
        }
        if (reload) await ReloadAsync();
    }

    private static string Trim(string name)
    {
        var t = name.Trim();
        return t.Length > ProfileDetailsDialogViewModel.MaxNameLength ? t[..ProfileDetailsDialogViewModel.MaxNameLength] : t;
    }

    private static string Slug(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => invalid.Contains(c) || c == ' ' ? '-' : c).ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length == 0 ? "profile" : slug.ToLowerInvariant();
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing) return;
        _state.PropertyChanged -= OnStatePropertyChanged;
        _state.StoreChanged -= OnStoreChanged;
    }
}
