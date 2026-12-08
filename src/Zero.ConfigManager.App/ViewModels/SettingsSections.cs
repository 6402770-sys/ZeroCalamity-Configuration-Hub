using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>Tone of a status chip.</summary>
public enum StatusKind { Neutral, Success, Warning, Error }

/// <summary>Text and tone for a mod's discovery status (shared by the dashboard table and the settings sections).</summary>
public sealed record ModStatusPresentation(string Text, StatusKind Kind)
{
    public static ModStatusPresentation For(ModStatusInfo? info) => info switch
    {
        null => new("Unknown", StatusKind.Neutral),
        { Status: ModStatus.Missing } => new("Not installed", StatusKind.Error),
        { Status: ModStatus.InstalledDisabled } => new("Disabled", StatusKind.Warning),
        { VersionMismatch: true } => new("Version differs", StatusKind.Warning),
        _ => new("Compatible", StatusKind.Success),
    };
}

/// <summary>Marker: the page lays out its own scrolling (virtualized list), so the shell must not wrap it in a ScrollViewer.</summary>
public interface ISelfScrollingPage;

/// <summary>Overline separator inside a config: the registry header of the setting that follows.</summary>
public sealed class SeparatorRowViewModel(string text)
{
    public string Text { get; } = text;
}

/// <summary>Blank space at the end of a list so the last card is not hidden behind the pending bar.</summary>
public sealed class FooterRowViewModel
{
    public static FooterRowViewModel Instance { get; } = new();
}

/// <summary>Sub-header naming one config of a mod (only when the mod has several configs on the page).</summary>
public sealed class ConfigRowViewModel(string name)
{
    public string Name { get; } = name;
}

/// <summary>Category heading on the search results page.</summary>
public sealed class CategoryRowViewModel(string title, int count)
{
    public string Title { get; } = title;

    public string CountText { get; } = count == 1 ? "1 result" : $"{count} results";
}

/// <summary>
/// One mod's header row. Its <see cref="Children"/> (config headers, separators, setting cards) are shown by the owning page
/// while <see cref="IsExpanded"/> is true. Missing mods start collapsed.
/// </summary>
public sealed partial class SectionRowViewModel : ObservableObject, IDisposable
{
    private readonly AppState _state;
    private readonly Func<SectionRowViewModel, Task> _reset;

    public SectionRowViewModel(RegistryMod mod, ModStatusInfo? status, IReadOnlyList<object> children, AppState state,
        Func<SectionRowViewModel, Task> reset)
    {
        Mod = mod;
        Children = children;
        Items = children.OfType<SettingItemViewModel>().ToList();
        _state = state;
        _reset = reset;
        var presentation = ModStatusPresentation.For(status);
        StatusText = presentation.Text;
        StatusKind = presentation.Kind;
        InstalledVersion = status?.InstalledVersion;
        IsMissing = status is { Status: ModStatus.Missing };
        _isExpanded = !IsMissing;
        _state.StoreChanged += OnStateChanged;
        _state.PendingChanged += OnStateChanged;
    }

    public RegistryMod Mod { get; }

    public string ModName => Mod.DisplayName;

    public string? InstalledVersion { get; }

    public string VersionText => string.IsNullOrEmpty(InstalledVersion) ? $"tested {Mod.TestedVersion}" : $"v{InstalledVersion}";

    public string StatusText { get; }

    public StatusKind StatusKind { get; }

    public bool IsMissing { get; }

    public IReadOnlyList<object> Children { get; }

    public IReadOnlyList<SettingItemViewModel> Items { get; }

    public string CountText => Items.Count == 1 ? "1 setting" : $"{Items.Count} settings";

    [ObservableProperty]
    private bool _isExpanded;

    public bool CanReset => !IsMissing && Items.Any(i => i.IsModified && i.CanReset && i.IsEnabled);

    public int ModifiedCount => Items.Count(i => i.IsModified);

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private Task ResetModAsync() => _reset(this);

    private void OnStateChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(ModifiedCount));
        ResetModCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        _state.StoreChanged -= OnStateChanged;
        _state.PendingChanged -= OnStateChanged;
        foreach (var item in Items) item.Dispose();
    }
}

/// <summary>Builds setting view models and the flat row lists (section, config header, separator, setting) used by every settings page.</summary>
public sealed class SettingsViewModelFactory(ConfigStore store, PendingChangeSet pending, ModAvailability availability, AppState state,
    IDialogService dialogs, IToastService toasts)
{
    public SettingItemViewModel CreateItem(ResolvedSetting resolved) => new(resolved, store, pending, availability, state);

    /// <summary>
    /// Groups the settings by mod (order of first appearance); inside a mod the settings keep their registry declaration order.
    /// A registry header becomes a separator right before the setting that carries it. Callers must dispose the sections.
    /// </summary>
    public IReadOnlyList<SectionRowViewModel> CreateSections(IEnumerable<ResolvedSetting> settings)
    {
        var sections = new List<SectionRowViewModel>();
        foreach (var modGroup in settings.GroupBy(s => s.Mod.InternalName))
        {
            var mod = modGroup.First().Mod;
            var configCount = modGroup.Select(s => s.Config.ClassName).Distinct().Count();
            var children = new List<object>();
            foreach (var configGroup in modGroup.GroupBy(s => s.Config.ClassName))
            {
                if (configCount > 1) children.Add(new ConfigRowViewModel(configGroup.First().Config.DisplayName));
                string? lastHeader = null;
                foreach (var resolved in configGroup)
                {
                    var header = string.IsNullOrWhiteSpace(resolved.Setting.Header) ? null : resolved.Setting.Header.Trim();
                    if (header is not null && header != lastHeader) children.Add(new SeparatorRowViewModel(header));
                    if (header is not null) lastHeader = header;
                    children.Add(CreateItem(resolved));
                }
            }
            var status = availability.Current?.Mods.FirstOrDefault(m => m.Mod.InternalName == mod.InternalName);
            sections.Add(new SectionRowViewModel(mod, status, children, state, ResetSectionAsync));
        }
        return sections;
    }

    private async Task ResetSectionAsync(SectionRowViewModel section)
    {
        var targets = section.Items.Where(i => i.IsModified && i.CanReset && i.IsEnabled).ToList();
        if (targets.Count == 0)
        {
            toasts.Info($"Nothing to reset: every {section.ModName} setting on this page is already at its default.", "Reset mod");
            return;
        }
        var text = targets.Count == 1
            ? $"1 modified {section.ModName} setting on this page will be set back to its default."
            : $"{targets.Count} modified {section.ModName} settings on this page will be set back to their defaults.";
        var ok = await dialogs.ConfirmAsync($"Reset {section.ModName}?",
            text + " The changes are added to your pending changes; nothing is written until you apply them.", "Stage reset");
        if (!ok) return;
        foreach (var item in targets) item.ResetCommand.Execute(null);
        toasts.Info($"{targets.Count} reset{(targets.Count == 1 ? "" : "s")} added to your pending changes.", section.ModName);
    }
}

/// <summary>Base of the pages that show a flat, virtualized list of settings (category pages and search results).</summary>
public abstract class SettingsListViewModelBase : PageViewModelBase, ISelfScrollingPage
{
    private IReadOnlyList<SectionRowViewModel> _sections = [];

    /// <summary>The visible rows. Collapsing or expanding a section inserts/removes only its children so the scroll position holds.</summary>
    public ObservableCollection<object> Rows { get; } = [];

    private bool _isEmpty = true;

    public bool IsEmpty => _isEmpty;

    public abstract string EmptyTitle { get; }

    public abstract string EmptyText { get; }

    private string _summary = "";

    public string Summary
    {
        get => _summary;
        protected set => SetProperty(ref _summary, value);
    }

    /// <summary>Replaces the whole list. <paramref name="topLevel"/> holds category rows and section rows in display order.</summary>
    protected void SetRows(IReadOnlyList<object> topLevel)
    {
        DisposeSections();
        _sections = topLevel.OfType<SectionRowViewModel>().ToList();
        var list = new List<object>(topLevel.Count + 64);
        foreach (var top in topLevel)
        {
            list.Add(top);
            if (top is SectionRowViewModel { IsExpanded: true } section) list.AddRange(section.Children);
        }
        Rows.Clear();
        foreach (var row in list) Rows.Add(row);
        _isEmpty = list.Count == 0;
        if (!_isEmpty) Rows.Add(FooterRowViewModel.Instance); // keeps the last card clear of the floating pending bar
        foreach (var section in _sections) section.PropertyChanged += OnSectionChanged;
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void OnSectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SectionRowViewModel.IsExpanded) || sender is not SectionRowViewModel section) return;
        var index = Rows.IndexOf(section);
        if (index < 0) return;
        if (section.IsExpanded)
        {
            for (var i = 0; i < section.Children.Count; i++) Rows.Insert(index + 1 + i, section.Children[i]);
        }
        else
        {
            for (var i = 0; i < section.Children.Count && index + 1 < Rows.Count; i++) Rows.RemoveAt(index + 1);
        }
    }

    private void DisposeSections()
    {
        foreach (var section in _sections)
        {
            section.PropertyChanged -= OnSectionChanged;
            section.Dispose();
        }
        _sections = [];
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeSections();
    }
}
