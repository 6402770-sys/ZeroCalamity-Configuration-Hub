using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>Base of every page view model: disposed when the user navigates away.</summary>
public abstract class PageViewModelBase : ObservableObject, IDisposable
{
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) { }
}

public sealed partial class NavItemViewModel(PageInfo info) : ObservableObject
{
    public PageKey Key { get; } = info.Key;

    public string Title { get; } = info.Title;

    public string Glyph { get; } = info.Glyph;

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class NavGroupViewModel(string title, IReadOnlyList<NavItemViewModel> items)
{
    public string Title { get; } = title;

    public IReadOnlyList<NavItemViewModel> Items { get; } = items;
}

/// <summary>The window shell: navigation, header, search text, game status and the hosts for toasts/dialogs/pending bar.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>Below this window width the nav rail collapses to icons.</summary>
    public const double CompactBreakpoint = 1200;

    private readonly INavigationService _navigation;
    private readonly IUiDispatcher _ui;
    private CancellationTokenSource? _searchDelay;
    private PageKey _returnKey = PageKey.Dashboard;
    private bool _suppressSearch;

    /// <summary>Delay between the last keystroke and running the search.</summary>
    public static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(200);

    public MainViewModel(INavigationService navigation, AppState state, PendingBarViewModel pendingBar, ToastService toasts, DialogService dialogs, IUiDispatcher ui,
        RuntimeOverrides? overrides = null)
    {
        _navigation = navigation;
        _ui = ui;
        Overrides = overrides ?? RuntimeOverrides.None;
        State = state;
        PendingBar = pendingBar;
        Toasts = toasts;
        Dialogs = dialogs;

        NavGroups = Enum.GetValues<NavGroup>()
            .Select(g => new NavGroupViewModel(PageCatalog.GroupTitle(g),
                PageCatalog.All.Where(p => p.Group == g).Select(p => new NavItemViewModel(p)).ToList()))
            .ToList();

        _navigation.Navigated += OnNavigated;
        State.PropertyChanged += OnStateChanged;
        _navigation.NavigateTo(PageKey.Dashboard);
    }

    public AppState State { get; }

    public RuntimeOverrides Overrides { get; }

    /// <summary>True when started with --data-root and/or --save-dir (a "Sandbox" chip is shown in the nav rail).</summary>
    public bool IsSandbox => Overrides.IsSandbox;

    public string SandboxTooltip => "Started with sandbox options."
        + "\nData folder: " + (Overrides.DataRoot ?? "default")
        + "\nSave folder: " + (Overrides.SaveDir ?? "automatic");

    public PendingBarViewModel PendingBar { get; }

    public ToastService Toasts { get; }

    public DialogService Dialogs { get; }

    public IReadOnlyList<NavGroupViewModel> NavGroups { get; }

    [ObservableProperty]
    private object? _currentPage;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    /// <summary>Text of the header search box. A non-empty value (after a 200 ms pause) shows the search results page.</summary>
    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private double _windowWidth = 1280;

    [ObservableProperty]
    private bool _isNavCompact;

    /// <summary>True when the current page lays out its own scrolling (virtualized list).</summary>
    [ObservableProperty]
    private bool _pageScrollsItself;

    public string GameStatusText => State.IsGameRunning ? "tModLoader running" : "tModLoader closed";

    partial void OnWindowWidthChanged(double value) => IsNavCompact = value < CompactBreakpoint;

    [RelayCommand]
    private void Navigate(PageKey key)
    {
        // Picking a page from the rail leaves the search: clear the text without bouncing back to the previous page.
        if (SearchText.Length > 0)
        {
            _searchDelay?.Cancel();
            _suppressSearch = true;
            SearchText = "";
            _suppressSearch = false;
        }
        _navigation.NavigateTo(key);
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSearch) return;
        _searchDelay?.Cancel();
        _searchDelay = new CancellationTokenSource();
        _ = RunSearchAfterDelayAsync(value, _searchDelay.Token);
    }

    private async Task RunSearchAfterDelayAsync(string text, CancellationToken token)
    {
        try { await Task.Delay(SearchDebounce, token); }
        catch (OperationCanceledException) { return; }
        _ui.Post(() => { if (!token.IsCancellationRequested) ApplySearch(text); });
    }

    private void ApplySearch(string text)
    {
        var query = text.Trim();
        if (query.Length == 0)
        {
            if (_navigation.CurrentKey == PageKey.Search) _navigation.NavigateTo(_returnKey);
            return;
        }
        if (_navigation.CurrentKey != PageKey.Search)
        {
            _returnKey = _navigation.CurrentKey;
            _navigation.NavigateTo(PageKey.Search);
        }
        (_navigation.CurrentPage as SearchViewModel)?.SetQuery(query);
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    private void OnNavigated(object? sender, EventArgs e)
    {
        var info = PageCatalog.Get(_navigation.CurrentKey);
        Title = info.Title;
        Subtitle = info.Subtitle;
        CurrentPage = _navigation.CurrentPage;
        PageScrollsItself = CurrentPage is ISelfScrollingPage;
        foreach (var item in NavGroups.SelectMany(g => g.Items)) item.IsSelected = item.Key == _navigation.CurrentKey;
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.IsGameRunning)) OnPropertyChanged(nameof(GameStatusText));
    }

    public void Dispose()
    {
        _searchDelay?.Cancel();
        _navigation.Navigated -= OnNavigated;
        State.PropertyChanged -= OnStateChanged;
    }
}

/// <summary>Formats a staged change as "Mod · Setting: current → new".</summary>
public static class ChangeDescriber
{
    public static ReviewItemViewModel? Describe(ConfigChange change, ConfigStore store, Action<ConfigChange> remove)
    {
        if (!store.Registry.TryResolve(change.Ref, out var resolved)) return null;
        var setting = resolved.Setting;
        var current = store.GetEffective(resolved);
        var currentText = SettingValueFormatter.Format(setting, current.Value);
        var newText = change.Kind == ChangeKind.Remove
            ? $"default ({SettingValueFormatter.FormatDefault(setting)})"
            : SettingValueFormatter.Format(setting, change.NewValue);
        return new ReviewItemViewModel(change, resolved.Mod.DisplayName, setting.Label, currentText, newText, remove);
    }
}

public sealed partial class ReviewItemViewModel(ConfigChange change, string modName, string label, string currentText, string newText,
    Action<ConfigChange> remove) : ObservableObject
{
    public string ModName { get; } = modName;

    public string Label { get; } = label;

    public string CurrentText { get; } = currentText;

    public string NewText { get; } = newText;

    public string Title => $"{ModName} · {Label}";

    [RelayCommand]
    private void Remove() => remove(change);
}

/// <summary>Dialog content: the pending changes, each removable.</summary>
public sealed class ReviewChangesViewModel : ObservableObject, IDisposable
{
    private readonly PendingChangeSet _pending;
    private readonly ConfigStore _store;
    private readonly AppState _state;

    public ReviewChangesViewModel(PendingChangeSet pending, ConfigStore store, AppState state)
    {
        _pending = pending;
        _store = store;
        _state = state;
        _state.PendingChanged += OnPendingChanged;
        Rebuild();
    }

    public ObservableCollection<ReviewItemViewModel> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    private void OnPendingChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        Items.Clear();
        foreach (var change in _pending.Snapshot())
            if (ChangeDescriber.Describe(change, _store, c => _pending.Unstage(c.Ref)) is { } item)
                Items.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
    }

    public void Dispose() => _state.PendingChanged -= OnPendingChanged;
}

/// <summary>The floating bar: pending count, Review / Discard / Apply and the "apply when game closes" option.</summary>
public sealed partial class PendingBarViewModel : ObservableObject
{
    private readonly PendingChangeSet _pending;
    private readonly AppState _state;
    private readonly IConfigTransaction _transaction;
    private readonly ConfigStore _store;
    private readonly CompatibilityRegistry _registry;
    private readonly AppSettingsStore _settings;
    private readonly IDialogService _dialogs;
    private readonly IToastService _toasts;
    private readonly ILogger<PendingBarViewModel> _logger;
    private bool? _applyWhenClosedOverride;

    public PendingBarViewModel(PendingChangeSet pending, AppState state, IConfigTransaction transaction, ConfigStore store,
        CompatibilityRegistry registry, AppSettingsStore settings, IDialogService dialogs, IToastService toasts,
        ILogger<PendingBarViewModel> logger)
    {
        _pending = pending;
        _state = state;
        _transaction = transaction;
        _store = store;
        _registry = registry;
        _settings = settings;
        _dialogs = dialogs;
        _toasts = toasts;
        _logger = logger;
        _state.PropertyChanged += OnStateChanged;
        _state.StoreChanged += (_, _) => OnPropertyChanged(nameof(ApplyWhenGameCloses));
    }

    public AppState State => _state;

    public bool HasPending => _state.HasPending;

    public bool IsGameRunning => _state.IsGameRunning;

    public string CountText => _state.PendingCount == 1 ? "1 pending change" : $"{_state.PendingCount} pending changes";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isApplying;

    public bool CanApply => HasPending && !IsGameRunning && !IsApplying;

    /// <summary>Mirrors <see cref="AppSettings.ApplyPendingWhenGameCloses"/>; changing it saves settings.json.</summary>
    public bool ApplyWhenGameCloses
    {
        get => _applyWhenClosedOverride ?? _settings.Current.ApplyPendingWhenGameCloses;
        set
        {
            if (value == ApplyWhenGameCloses) return;
            _applyWhenClosedOverride = value;
            OnPropertyChanged();
            _ = SaveApplyWhenClosedAsync(value);
        }
    }

    private async Task SaveApplyWhenClosedAsync(bool value)
    {
        try { await _settings.SaveAsync(_settings.Current with { ApplyPendingWhenGameCloses = value }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save settings.json");
            _toasts.Error("The setting could not be saved.", "Settings");
        }
        finally
        {
            _applyWhenClosedOverride = null;
            OnPropertyChanged(nameof(ApplyWhenGameCloses));
        }
    }

    private void OnStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppState.PendingCount):
                OnPropertyChanged(nameof(HasPending));
                OnPropertyChanged(nameof(CountText));
                OnPropertyChanged(nameof(CanApply));
                ApplyCommand.NotifyCanExecuteChanged();
                break;
            case nameof(AppState.IsGameRunning):
                OnPropertyChanged(nameof(IsGameRunning));
                OnPropertyChanged(nameof(CanApply));
                ApplyCommand.NotifyCanExecuteChanged();
                break;
        }
    }

    [RelayCommand]
    private async Task ReviewAsync()
    {
        using var content = new ReviewChangesViewModel(_pending, _store, _state);
        await _dialogs.ShowAsync("Review pending changes", content, "Close", cancelText: null);
    }

    [RelayCommand]
    private void Discard()
    {
        var count = _pending.Count;
        _pending.Clear();
        _toasts.Info(count == 1 ? "Discarded 1 pending change." : $"Discarded {count} pending changes.", "Pending changes");
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        var snapshot = _pending.Snapshot();
        if (snapshot.Count == 0) return;
        IsApplying = true;
        OnPropertyChanged(nameof(CanApply));
        try
        {
            var result = await _transaction.ApplyAsync(snapshot, "Pending changes applied from the app");
            switch (result.Status)
            {
                case TransactionStatus.Success:
                    foreach (var file in result.ChangedFiles)
                        if (_registry.IsRegistryFileName(file))
                            await _store.ReloadFileAsync(file);
                    _pending.Remove(snapshot);
                    _toasts.Success(snapshot.Count == 1
                        ? "Applied 1 change."
                        : $"Applied {snapshot.Count} changes to {result.ChangedFiles.Count} config file(s).", "Changes applied");
                    break;
                case TransactionStatus.BlockedGameRunning:
                    _toasts.Warning("tModLoader is running, so nothing was written. Your changes stay pending; close the game to apply them.", "Game is running");
                    break;
                case TransactionStatus.RolledBack:
                    _toasts.Error($"Writing failed and your files were restored. {result.Errors.FirstOrDefault()}", "Changes not applied");
                    break;
                default:
                    _toasts.Error(result.Errors.FirstOrDefault() ?? "The changes could not be applied.", "Changes not applied");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(ex, "Applying pending changes failed");
            _toasts.Error(ex.Message, "Changes not applied");
        }
        finally
        {
            IsApplying = false;
            OnPropertyChanged(nameof(CanApply));
        }
    }
}
