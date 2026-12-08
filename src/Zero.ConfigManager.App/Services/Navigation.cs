using Microsoft.Extensions.DependencyInjection;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.Services;

public enum PageKey
{
    Dashboard,
    Performance,
    Graphics,
    Audio,
    Interface,
    Accessibility,
    Advanced,
    Profiles,
    Server,
    Backups,
    Settings,
    /// <summary>Not in the nav rail: shown while the header search box has text.</summary>
    Search,
}

public enum NavGroup { Overview, Settings, Manage }

/// <summary>Static description of a page: header text, nav icon and nav group.</summary>
public sealed record PageInfo(PageKey Key, string Title, string Subtitle, string Glyph, NavGroup Group);

public static class PageCatalog
{
    public static IReadOnlyList<PageInfo> All { get; } =
    [
        new(PageKey.Dashboard, "Dashboard", "Your ZERO: Calamity Co-op setup at a glance", "", NavGroup.Overview),
        new(PageKey.Performance, "Performance", "Pick a preset that fits your hardware", "", NavGroup.Overview),
        new(PageKey.Graphics, "Graphics & Lighting", "Lighting, shadows and visual effects", "", NavGroup.Settings),
        new(PageKey.Audio, "Audio & Ambience", "Music, sound and ambience", "", NavGroup.Settings),
        new(PageKey.Interface, "Interface & HUD", "Menus, tooltips and on-screen displays", "", NavGroup.Settings),
        new(PageKey.Accessibility, "Accessibility", "Comfort and readability options", "", NavGroup.Settings),
        new(PageKey.Advanced, "Advanced", "Technical and rarely changed options", "", NavGroup.Settings),
        new(PageKey.Profiles, "Profiles", "Save, share and apply setting profiles", "", NavGroup.Manage),
        new(PageKey.Server, "Server", "Apply the ZERO server-side configuration for hosting", "", NavGroup.Manage),
        new(PageKey.Backups, "Backups", "Restore earlier versions of your config files", "", NavGroup.Manage),
        new(PageKey.Settings, "Settings", "Folders, behaviour and about", "", NavGroup.Manage),
    ];

    private static readonly PageInfo SearchInfo = new(PageKey.Search, "Search", "Results across all categories", "E721", NavGroup.Overview);

    public static PageInfo Get(PageKey key) => key == PageKey.Search ? SearchInfo : All.First(p => p.Key == key);

    public static SettingCategory? CategoryOf(PageKey key) => key switch
    {
        PageKey.Graphics => SettingCategory.Graphics,
        PageKey.Audio => SettingCategory.Audio,
        PageKey.Interface => SettingCategory.Interface,
        PageKey.Accessibility => SettingCategory.Accessibility,
        PageKey.Advanced => SettingCategory.Advanced,
        _ => null,
    };

    public static string GroupTitle(NavGroup group) => group switch
    {
        NavGroup.Overview => "Overview",
        NavGroup.Settings => "Settings",
        _ => "Manage",
    };
}

/// <summary>Creates the page view model for a key.</summary>
public interface IPageFactory
{
    object Create(PageKey key);
}

public sealed class PageFactory(IServiceProvider services) : IPageFactory
{
    public object Create(PageKey key) => key switch
    {
        PageKey.Dashboard => services.GetRequiredService<DashboardViewModel>(),
        PageKey.Performance => services.GetRequiredService<PerformanceViewModel>(),
        PageKey.Profiles => services.GetRequiredService<ProfilesViewModel>(),
        PageKey.Server => services.GetRequiredService<ServerViewModel>(),
        PageKey.Backups => services.GetRequiredService<BackupsViewModel>(),
        PageKey.Settings => services.GetRequiredService<SettingsPageViewModel>(),
        PageKey.Search => services.GetRequiredService<SearchViewModel>(),
        _ => ActivatorUtilities.CreateInstance<CategoryPageViewModel>(services, PageCatalog.CategoryOf(key)!.Value, PageCatalog.Get(key).Title),
    };
}

public interface INavigationService
{
    PageKey CurrentKey { get; }

    /// <summary>The view model of the current page (rendered through an implicit DataTemplate).</summary>
    object? CurrentPage { get; }

    event EventHandler? Navigated;

    void NavigateTo(PageKey key);
}

public sealed class NavigationService(IPageFactory factory) : INavigationService
{
    public PageKey CurrentKey { get; private set; } = PageKey.Dashboard;

    public object? CurrentPage { get; private set; }

    public event EventHandler? Navigated;

    public void NavigateTo(PageKey key)
    {
        if (CurrentPage is not null && key == CurrentKey) return;
        var previous = CurrentPage;
        CurrentKey = key;
        CurrentPage = factory.Create(key);
        Navigated?.Invoke(this, EventArgs.Empty);
        (previous as IDisposable)?.Dispose();
    }
}
