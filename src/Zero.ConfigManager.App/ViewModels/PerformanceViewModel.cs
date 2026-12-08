using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>One preset (or the CUSTOM pseudo preset) as a selectable card.</summary>
public sealed partial class PresetCardViewModel : ObservableObject
{
    public const int QualitySegments = 5;

    public PresetCardViewModel(string id, string name, string hardware, string visualSummary, string description, string tradeoffs,
        int qualityLevel, bool isCustom)
    {
        Id = id;
        Name = name;
        Hardware = hardware;
        VisualSummary = visualSummary;
        Description = description;
        Tradeoffs = tradeoffs;
        IsCustom = isCustom;
        QualityLevel = qualityLevel;
        Segments = Enumerable.Range(1, QualitySegments).Select(i => i <= qualityLevel).ToList();
    }

    public string Id { get; }

    public string Name { get; }

    public string Hardware { get; }

    public string VisualSummary { get; }

    public string Description { get; }

    public string Tradeoffs { get; }

    public bool IsCustom { get; }

    /// <summary>1 (POTATO) to 5 (ULTRA); 0 for CUSTOM.</summary>
    public int QualityLevel { get; }

    /// <summary>Filled state of the five meter segments.</summary>
    public IReadOnlyList<bool> Segments { get; }

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A line of the "what will change" preview: "Mod · Setting" and "current → new".</summary>
public sealed class PreviewItemViewModel(string title, string change)
{
    public string Title { get; } = title;

    public string Change { get; } = change;
}

/// <summary>Dialog content shown before a preset is applied.</summary>
public sealed class PresetConfirmViewModel(string summary, string? warning, IReadOnlyList<PreviewItemViewModel> items)
{
    public string Summary { get; } = summary;

    public string? Warning { get; } = warning;

    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    public IReadOnlyList<PreviewItemViewModel> Items { get; } = items;
}

public sealed partial class PerformanceViewModel : PageViewModelBase
{
    private static readonly Dictionary<string, int> KnownQuality = new(StringComparer.OrdinalIgnoreCase)
    {
        ["potato"] = 1,
        ["low"] = 2,
        ["medium"] = 3,
        ["high"] = 4,
        ["ultra"] = 5,
    };

    private readonly PresetEngine _engine;
    private readonly AppState _state;
    private readonly ApplyFlow _flow;
    private PresetCardViewModel? _selected;

    public PerformanceViewModel(PresetEngine engine, AppState state, ApplyFlow flow)
    {
        _engine = engine;
        _state = state;
        _flow = flow;

        OfficialCards = engine.Presets
            .Select((p, i) => new PresetCardViewModel(p.Id, p.Name, p.Hardware, p.VisualSummary, p.Description, p.Tradeoffs,
                KnownQuality.TryGetValue(p.Id, out var q) ? q : Math.Clamp(i + 1, 1, PresetCardViewModel.QualitySegments), false))
            .ToList();
        CustomCard = new PresetCardViewModel("custom", AppState.CustomPresetName, "Your own mix",
            "Settings you tuned yourself.",
            "Your current settings do not match any official preset. Pick a preset to replace them, or fine-tune single settings on the category pages.",
            "Nothing is changed until you choose a preset and confirm.", 0, true);

        UpdateActive();
        Select(OfficialCards.FirstOrDefault(c => c.IsActive) ?? CustomCard);
        _state.StoreChanged += OnStoreChanged;
        _state.PropertyChanged += OnStatePropertyChanged;
    }

    public IReadOnlyList<PresetCardViewModel> OfficialCards { get; }

    public PresetCardViewModel CustomCard { get; }

    public ObservableCollection<PreviewItemViewModel> Changes { get; } = [];

    public ObservableCollection<string> SkippedItems { get; } = [];

    public PresetCardViewModel? SelectedCard => _selected;

    public string SelectedName => _selected?.Name ?? "";

    public string SelectedHardware => _selected?.Hardware ?? "";

    public string SelectedDescription => _selected?.Description ?? "";

    public string SelectedTradeoffs => _selected?.Tradeoffs ?? "";

    public bool IsCustomSelected => _selected?.IsCustom ?? true;

    public bool IsSelectedActive => _selected?.IsActive ?? false;

    public bool HasChanges => Changes.Count > 0;

    public bool HasSkipped => SkippedItems.Count > 0;

    public bool ShowNoChanges => !IsCustomSelected && Changes.Count == 0;

    public bool IsGameRunning => _state.IsGameRunning;

    public string ApplyText => IsCustomSelected ? "Apply" : $"Apply {SelectedName}";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isApplying;

    public bool CanApply => !IsCustomSelected && HasChanges && !_state.IsGameRunning && !IsApplying;

    [RelayCommand]
    private void SelectCard(PresetCardViewModel? card)
    {
        if (card is not null) Select(card);
    }

    private void Select(PresetCardViewModel card)
    {
        if (_selected is not null) _selected.IsSelected = false;
        _selected = card;
        card.IsSelected = true;
        RebuildPreview();
    }

    private void OnStoreChanged(object? sender, EventArgs e)
    {
        UpdateActive();
        RebuildPreview();
    }

    private void OnStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppState.IsGameRunning))
        {
            OnPropertyChanged(nameof(IsGameRunning));
            OnPropertyChanged(nameof(CanApply));
            ApplyCommand.NotifyCanExecuteChanged();
        }
    }

    private void UpdateActive()
    {
        var active = _state.ActivePresetId ?? _engine.DetectActive();
        foreach (var card in OfficialCards) card.IsActive = card.Id == active;
        CustomCard.IsActive = active is null;
    }

    private void RebuildPreview()
    {
        Changes.Clear();
        SkippedItems.Clear();
        if (_selected is { IsCustom: false } card)
        {
            var plan = _engine.Preview(card.Id);
            foreach (var item in ApplyFlow.PreviewItems(plan)) Changes.Add(item);

            foreach (var group in plan.Items
                         .Where(i => i.Status is PlannedChangeStatus.SkippedModMissing or PlannedChangeStatus.SkippedFileCorrupt or PlannedChangeStatus.SkippedInvalidValue)
                         .GroupBy(i => (i.Setting.Mod.DisplayName, i.Status)))
            {
                var reason = group.Key.Status switch
                {
                    PlannedChangeStatus.SkippedModMissing => "not installed",
                    PlannedChangeStatus.SkippedFileCorrupt => "config file is damaged",
                    _ => "value rejected",
                };
                var n = group.Count();
                SkippedItems.Add($"{group.Key.DisplayName} ({reason}): {n} setting{(n == 1 ? "" : "s")} skipped");
            }
        }
        OnPropertyChanged(string.Empty);
        ApplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_selected is not { IsCustom: false } card) return;
        var preset = _engine.Get(card.Id);
        if (preset is null) return;

        var request = new ApplyRequest("Preset", card.Name, _engine.Preview(card.Id), preset.Overrides.Select(o => o.Ref).ToHashSet(),
            async () => (await _engine.ApplyAsync(card.Id)).Result);
        await _flow.RunAsync(request, busy =>
        {
            IsApplying = busy;
            OnPropertyChanged(nameof(CanApply));
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (!disposing) return;
        _state.StoreChanged -= OnStoreChanged;
        _state.PropertyChanged -= OnStatePropertyChanged;
    }
}
