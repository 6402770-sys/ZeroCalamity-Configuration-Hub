using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>One category page (Graphics, Audio, Interface, Accessibility, Advanced). Accessibility also shows <c>alsoIn</c> settings.</summary>
public sealed class CategoryPageViewModel : SettingsListViewModelBase
{
    public CategoryPageViewModel(SettingCategory category, string title, CompatibilityRegistry registry, SettingsViewModelFactory factory)
    {
        Title = title;
        var sections = factory.CreateSections(registry.SettingsOfCategory(category));
        SetRows([.. sections]);
        var count = sections.Sum(s => s.Items.Count);
        Summary = count == 0 ? "" : $"{count} settings across {sections.Count} mod{(sections.Count == 1 ? "" : "s")}";
    }

    public string Title { get; }

    public override string EmptyTitle => "Nothing to configure here";

    public override string EmptyText => $"None of the supported mods has {Title} settings.";
}

/// <summary>Search results: every category, grouped by category then mod, same cards as the category pages.</summary>
public sealed class SearchViewModel(CompatibilityRegistry registry, SettingsViewModelFactory factory) : SettingsListViewModelBase
{
    private static readonly string[] CategoryTitles =
    [
        "Graphics & Lighting", "Audio & Ambience", "Interface & HUD", "Accessibility", "Advanced",
    ];

    private string _query = "";
    private int _resultCount;

    public string Query => _query;

    public int ResultCount => _resultCount;

    public override string EmptyTitle => "No matching settings";

    public override string EmptyText => $"Nothing matches \"{_query.Trim()}\". Try a shorter or different word.";

    /// <summary>Re-runs the search (no-op when the text did not change).</summary>
    public void SetQuery(string query)
    {
        if (string.Equals(query, _query, StringComparison.Ordinal)) return;
        _query = query;
        var terms = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var matches = terms.Length == 0
            ? []
            : registry.AllSettings.Where(s => Matches(s, terms)).ToList();
        _resultCount = matches.Count;

        var top = new List<object>();
        foreach (var group in matches.GroupBy(s => s.Setting.Category).OrderBy(g => g.Key))
        {
            top.Add(new CategoryRowViewModel(CategoryTitles[(int)group.Key], group.Count()));
            top.AddRange(factory.CreateSections(group));
        }
        SetRows(top);
        Summary = matches.Count == 0 ? "" : $"{(matches.Count == 1 ? "1 result" : $"{matches.Count} results")} for \"{query.Trim()}\"";
        OnPropertyChanged(nameof(Query));
        OnPropertyChanged(nameof(ResultCount));
        OnPropertyChanged(nameof(EmptyText));
    }

    private static bool Matches(ResolvedSetting s, string[] terms)
    {
        var setting = s.Setting;
        foreach (var term in terms)
        {
            if (Has(setting.Label, term) || Has(setting.Description, term) || Has(setting.Key, term)
                || Has(s.Mod.DisplayName, term) || Has(s.Mod.InternalName, term))
                continue;
            return false;
        }
        return true;
    }

    private static bool Has(string? text, string term) => text is not null && text.Contains(term, StringComparison.OrdinalIgnoreCase);
}
