using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.ViewModels;

public enum SettingEditorKind { Toggle, Slider, Number, Choice, Text }

/// <summary>One selectable value of a choice setting.</summary>
public sealed class SettingOptionViewModel(string label, JsonNode value, bool isCustom = false)
{
    public string Label { get; } = label;

    public JsonNode Value { get; } = value;

    /// <summary>True for the display-only entry shown when the current value is not in the option list.</summary>
    public bool IsCustom { get; } = isCustom;

    public override string ToString() => Label;
}

/// <summary>
/// One setting as the UI edits it. Editing stages a <see cref="ConfigChange"/> in the shared pending set (a value equal to the
/// current effective value unstages instead); the view model follows store reloads and pending-set changes.
/// </summary>
public sealed partial class SettingItemViewModel : ObservableObject, IDisposable
{
    private readonly ConfigStore _store;
    private readonly PendingChangeSet _pending;
    private readonly ModAvailability _availability;
    private readonly AppState _state;
    private readonly RegistrySetting _setting;
    private readonly IReadOnlyList<SettingOptionViewModel> _baseOptions;
    private IReadOnlyList<SettingOptionViewModel> _options;
    private bool _refreshing;
    private bool _boolValue;
    private double _numberValue;
    private SettingOptionViewModel? _selectedOption;
    private string _textValue = "";
    private bool _isModified;
    private bool _isPending;
    private bool _canReset;
    private bool _isEnabled = true;
    private string? _disabledReason;

    public SettingItemViewModel(ResolvedSetting resolved, ConfigStore store, PendingChangeSet pending, ModAvailability availability, AppState state)
    {
        Resolved = resolved;
        _setting = resolved.Setting;
        _store = store;
        _pending = pending;
        _availability = availability;
        _state = state;

        _baseOptions = _setting.Options
            .Where(o => o.Value is not null)
            .Select(o => new SettingOptionViewModel(o.Label, o.Value!.DeepClone()))
            .ToList();
        _options = _baseOptions;

        EditorKind = _setting.Type switch
        {
            SettingType.Bool => SettingEditorKind.Toggle,
            SettingType.Int or SettingType.Float => UseSliderCore ? SettingEditorKind.Slider : SettingEditorKind.Number,
            SettingType.Enum => _baseOptions.Count > 0 ? SettingEditorKind.Choice : (_setting.EnumAsString ? SettingEditorKind.Text : SettingEditorKind.Number),
            _ => _baseOptions.Count > 0 ? SettingEditorKind.Choice : SettingEditorKind.Text,
        };

        FullDescription = (_setting.Description ?? "").Trim();
        Description = FullDescription.Split('\n', 2)[0].Trim();
        DefaultText = SettingValueFormatter.FormatDefault(_setting);
        Refresh();
        _state.StoreChanged += OnStateChanged;
        _state.PendingChanged += OnStateChanged;
    }

    public ResolvedSetting Resolved { get; }

    public SettingRef Ref => Resolved.Ref;

    public string Label => _setting.Label;

    /// <summary>Description on one line (line breaks collapsed), for the card body.</summary>
    public string Description { get; }

    /// <summary>Full description (all lines), for the tooltip; <see cref="Description"/> is its first line.</summary>
    public string FullDescription { get; }

    public bool HasDescription => Description.Length > 0;

    public string? Header => string.IsNullOrWhiteSpace(_setting.Header) ? null : _setting.Header;

    public string ModName => Resolved.Mod.DisplayName;

    public string ConfigName => Resolved.Config.DisplayName;

    public SettingType Type => _setting.Type;

    public SettingEditorKind EditorKind { get; }

    public bool ReloadRequired => _setting.ReloadRequired;

    public bool DefaultUnknown => !_setting.DefaultKnown;

    public string DefaultText { get; }

    public string ResetTooltip => $"Reset to default ({DefaultText})";

    public double? Min => _setting.Min;

    public double? Max => _setting.Max;

    public double? Step => _setting.Step;

    public bool IsInteger => _setting.Type == SettingType.Int || (_setting.Type == SettingType.Enum && !_setting.EnumAsString);

    /// <summary>A slider is offered when both bounds are known.</summary>
    public bool UseSlider => UseSliderCore;

    private bool UseSliderCore => _setting.Type is SettingType.Int or SettingType.Float
                                  && _setting.Min is { } min && _setting.Max is { } max && max > min;

    public double NumberMinimum => _setting.Min ?? double.MinValue;

    public double NumberMaximum => _setting.Max ?? double.MaxValue;

    public double SliderMinimum => _setting.Min ?? 0;

    public double SliderMaximum => _setting.Max ?? 1;

    /// <summary>Snap interval of the slider/arrow keys; 0 means continuous.</summary>
    public double SliderStep => EffectiveStep;

    public bool HasSliderStep => EffectiveStep > 0;

    public double SliderSmallChange => EffectiveStep > 0 ? EffectiveStep : Math.Max((SliderMaximum - SliderMinimum) / 100d, 0.001);

    public double SliderLargeChange => EffectiveStep > 0 ? EffectiveStep * 10 : Math.Max((SliderMaximum - SliderMinimum) / 10d, 0.01);

    public double NumberStep => EffectiveStep > 0 ? EffectiveStep : (IsInteger ? 1 : 0.1);

    private double EffectiveStep => IsInteger
        ? Math.Max(1, Math.Round(_setting.Step ?? 1))
        : _setting.Step is > 0 ? _setting.Step.Value : 0;

    public IReadOnlyList<SettingOptionViewModel> Options => _options;

    // ----- Editable values (typed). Only the one matching EditorKind is meaningful. -----

    /// <summary>The editable value: bool, double, <see cref="SettingOptionViewModel"/> or string depending on <see cref="EditorKind"/>.</summary>
    public object? Value
    {
        get => EditorKind switch
        {
            SettingEditorKind.Toggle => _boolValue,
            SettingEditorKind.Slider or SettingEditorKind.Number => _numberValue,
            SettingEditorKind.Choice => _selectedOption,
            _ => _textValue,
        };
        set
        {
            switch (EditorKind)
            {
                case SettingEditorKind.Toggle when value is bool b: BoolValue = b; break;
                case SettingEditorKind.Slider or SettingEditorKind.Number when value is double d: NumberValue = d; break;
                case SettingEditorKind.Choice when value is SettingOptionViewModel o: SelectedOption = o; break;
                case SettingEditorKind.Text when value is string s: TextValue = s; break;
            }
        }
    }

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (_refreshing || value == _boolValue) return;
            _boolValue = value;
            OnPropertyChanged(string.Empty);
            Stage(SettingValueConverter.ToJson(_setting, value));
        }
    }

    public double NumberValue
    {
        get => _numberValue;
        set
        {
            if (_refreshing) return;
            var v = Normalize(value);
            if (v == _numberValue) return;
            _numberValue = v;
            OnPropertyChanged(string.Empty);
            Stage(NumberNode(v));
        }
    }

    /// <summary>Slider-facing alias of <see cref="NumberValue"/> that ignores range-coercion echoes from the control.</summary>
    public double SliderValue
    {
        get => Math.Clamp(_numberValue, SliderMinimum, SliderMaximum);
        set
        {
            if (_refreshing) return;
            var v = Normalize(value);
            if (v == Math.Clamp(_numberValue, SliderMinimum, SliderMaximum)) return;
            NumberValue = v;
        }
    }

    public SettingOptionViewModel? SelectedOption
    {
        get => _selectedOption;
        set
        {
            if (_refreshing || value is null || value.IsCustom || ReferenceEquals(value, _selectedOption)) return;
            _selectedOption = value;
            OnPropertyChanged(string.Empty);
            Stage(value.Value.DeepClone());
        }
    }

    public string TextValue
    {
        get => _textValue;
        set
        {
            value ??= "";
            if (_refreshing || value == _textValue) return;
            _textValue = value;
            OnPropertyChanged(string.Empty);
            Stage(JsonValue.Create(value));
        }
    }

    // ----- State flags -----

    public bool IsModified => _isModified;

    public bool IsPending => _isPending;

    public bool CanReset => _canReset;

    public bool IsEnabled => _isEnabled;

    public string? DisabledReason => _disabledReason;

    [RelayCommand]
    private void Reset()
    {
        if (!_isEnabled) return;
        var effective = _store.GetEffective(Resolved);
        var document = _store.GetDocument(Resolved.FileName);
        var fileHolds = !document.IsCorrupt && document.Contains(_setting.Key);
        if (fileHolds && (effective.IsModified || !_setting.DefaultKnown))
            _pending.Stage(ConfigChange.Remove(Ref));
        else
            _pending.Unstage(Ref);
    }

    public void Dispose()
    {
        _state.StoreChanged -= OnStateChanged;
        _state.PendingChanged -= OnStateChanged;
    }

    private void OnStateChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Re-reads the effective value, the pending change and availability, and updates every bound property.</summary>
    public void Refresh()
    {
        var effective = _store.GetEffective(Resolved);
        var document = _store.GetDocument(Resolved.FileName);
        var hasPending = _pending.TryGet(Ref, out var change);
        var fileHolds = !document.IsCorrupt && document.Contains(_setting.Key);
        var defaultNode = SettingValueConverter.DefaultNode(_setting);

        JsonNode? shown = effective.Value;
        if (hasPending && change is { Kind: ChangeKind.Set }) shown = change.NewValue;
        else if (hasPending && change is { Kind: ChangeKind.Remove }) shown = defaultNode ?? effective.Value;

        var modified = hasPending
            ? change!.Kind == ChangeKind.Set && _setting.DefaultKnown && !SettingValueConverter.ValuesEqual(_setting, shown, _setting.Default)
            : effective.IsModified;
        var pendingIsRemove = hasPending && change!.Kind == ChangeKind.Remove;

        string? reason = null;
        if (_availability.IsMissing(Resolved.Mod.InternalName)) reason = $"{Resolved.Mod.DisplayName} is not installed.";
        else if (document.IsCorrupt) reason = $"{Resolved.FileName} is not valid JSON, so this setting cannot be edited. Restore or fix the file first.";

        _refreshing = true;
        try
        {
            ApplyShown(shown);
            _isModified = modified;
            _isPending = hasPending;
            _canReset = reason is null && !pendingIsRemove && (hasPending || (fileHolds && (effective.IsModified || !_setting.DefaultKnown)));
            _isEnabled = reason is null;
            _disabledReason = reason;
            OnPropertyChanged(string.Empty);
        }
        finally { _refreshing = false; }
    }

    private void ApplyShown(JsonNode? shown)
    {
        switch (EditorKind)
        {
            case SettingEditorKind.Toggle:
                _boolValue = SettingValueConverter.TryFromJson(_setting, shown, out var b) && b is true;
                break;
            case SettingEditorKind.Slider or SettingEditorKind.Number:
                if (SettingValueConverter.TryFromJson(_setting, shown, out var n))
                    _numberValue = n is long l ? l : (double)n!;
                else
                    _numberValue = DefaultNumber ?? _setting.Min ?? 0;
                break;
            case SettingEditorKind.Choice:
                ApplyChoice(shown);
                break;
            default:
                _textValue = SettingValueConverter.TryFromJson(_setting, shown, out var t) && t is string s ? s : "";
                break;
        }
    }

    private void ApplyChoice(JsonNode? shown)
    {
        var match = shown is null
            ? null
            : _baseOptions.FirstOrDefault(o => SettingValueConverter.ValuesEqual(_setting, o.Value, shown));
        if (match is null && shown is not null)
        {
            // Value outside the known options: show it as a display-only entry so the box is not blank.
            var text = SettingValueFormatter.Format(_setting, shown);
            if (_selectedOption is { IsCustom: true } existing && existing.Label == $"Custom ({text})")
            {
                match = existing;
            }
            else
            {
                match = new SettingOptionViewModel($"Custom ({text})", shown.DeepClone(), isCustom: true);
                _options = [.. _baseOptions, match];
            }
        }
        else if (_options.Count != _baseOptions.Count)
        {
            _options = _baseOptions;
        }
        _selectedOption = match;
    }

    private double? DefaultNumber
        => _setting.DefaultKnown && SettingValueConverter.TryFromJson(_setting, _setting.Default, out var d)
            ? (d is long l ? l : (double)d!)
            : null;

    private double Normalize(double value)
    {
        if (!double.IsFinite(value)) return _numberValue;
        if (DefaultNumber is { } def && Math.Abs(value - def) <= 1e-9) return def;
        var v = value;
        if (_setting.Min is { } min && v < min) v = min;
        if (_setting.Max is { } max && v > max) v = max;
        if (IsInteger)
        {
            v = Math.Round(v);
            if (EffectiveStep > 1)
            {
                var origin = _setting.Min ?? 0;
                v = origin + Math.Round((v - origin) / EffectiveStep) * EffectiveStep;
            }
        }
        else if (EffectiveStep > 0)
        {
            var origin = _setting.Min ?? 0;
            v = Math.Round(origin + Math.Round((v - origin) / EffectiveStep) * EffectiveStep, 6);
        }
        else
        {
            v = Math.Round(v, 4);
        }
        if (_setting.Min is { } lo && v < lo) v = lo;
        if (_setting.Max is { } hi && v > hi) v = hi;
        return v;
    }

    private JsonNode NumberNode(double v)
        => IsInteger ? SettingValueConverter.ToJson(_setting, (long)Math.Round(v)) : SettingValueConverter.ToJson(_setting, v);

    private void Stage(JsonNode node)
    {
        if (!_isEnabled || !SettingValidator.ValidateValue(_setting, node).IsValid)
        {
            Refresh();
            return;
        }
        var effective = _store.GetEffective(Resolved);
        if (!effective.IsUnknown && SettingValueConverter.ValuesEqual(_setting, effective.Value, node))
            _pending.Unstage(Ref);
        else
            _pending.Stage(ConfigChange.Set(Ref, node));
    }
}
