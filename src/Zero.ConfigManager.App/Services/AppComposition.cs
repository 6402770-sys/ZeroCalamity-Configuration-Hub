using Microsoft.Extensions.DependencyInjection;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Profiles;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Services;

/// <summary>
/// Registers every Core and App service except logging. Shared by the app and the view model tests; tests register their fakes
/// afterwards (the last registration of a service wins).
/// </summary>
public static class AppComposition
{
    public static IServiceCollection AddZeroServices(this IServiceCollection s, AppPaths paths, CompatibilityRegistry registry,
        IReadOnlyList<PerformancePreset> presets, RuntimeOverrides overrides, ServerConfigDefinition? serverConfig = null)
    {
        // Core
        s.AddSingleton(paths);
        s.AddSingleton(overrides);
        s.AddSingleton(registry);
        s.AddSingleton(presets);
        s.AddSingleton(serverConfig ?? ServerConfigDefinition.LoadEmbedded());
        s.AddSingleton<AppSettingsStore>();
        s.AddSingleton<IAppSettingsProvider>(sp => sp.GetRequiredService<AppSettingsStore>());
        s.AddSingleton<TmlEnvironment>();
        s.AddSingleton<ModAvailability>();
        s.AddSingleton<PendingChangeSet>();
        s.AddSingleton<IRegistryReader, WindowsRegistryReader>();
        s.AddSingleton<SteamLocator>();
        s.AddSingleton<TmlInstallLocator>();
        s.AddSingleton<IUserFolders, EnvironmentUserFolders>();
        s.AddSingleton<TmlSaveDirResolver>();
        s.AddSingleton<InstalledModScanner>();
        s.AddSingleton<DiscoveryService>();
        s.AddSingleton<ConfigStore>();
        s.AddSingleton<ConfigWatcher>();
        s.AddSingleton<IConfigWriteNotifier>(sp => sp.GetRequiredService<ConfigWatcher>());
        s.AddSingleton<BackupStore>();
        s.AddSingleton<BackupService>();
        s.AddSingleton<IProcessProbe, SystemProcessProbe>();
        s.AddSingleton<GameProcessMonitor>();
        s.AddSingleton<IGameProcessMonitor>(sp => sp.GetRequiredService<GameProcessMonitor>());
        s.AddSingleton<ConfigTransactionService>();
        s.AddSingleton<IConfigTransaction>(sp => sp.GetRequiredService<ConfigTransactionService>());
        s.AddSingleton<DeferredApplyCoordinator>();
        s.AddSingleton<PendingChangePersistence>();
        s.AddSingleton<PresetEngine>();
        s.AddSingleton<ProfileService>();
        s.AddSingleton<DefaultsService>();
        s.AddSingleton<ServerConfigService>();

        // App services
        s.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        s.AddSingleton<ToastService>();
        s.AddSingleton<IToastService>(sp => sp.GetRequiredService<ToastService>());
        s.AddSingleton<DialogService>();
        s.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogService>());
        s.AddSingleton<IShellService, ShellService>();
        s.AddSingleton<IPageFactory, PageFactory>();
        s.AddSingleton<INavigationService, NavigationService>();
        s.AddSingleton<AppState>();
        s.AddSingleton<AppController>();
        s.AddSingleton<SettingsViewModelFactory>();
        s.AddSingleton<ApplyFlow>();

        // View models
        s.AddSingleton<PendingBarViewModel>();
        s.AddSingleton<MainViewModel>();
        s.AddTransient<DashboardViewModel>();
        s.AddTransient<PerformanceViewModel>();
        s.AddTransient<ProfilesViewModel>();
        s.AddTransient<BackupsViewModel>();
        s.AddTransient<ServerViewModel>();
        s.AddTransient<SettingsPageViewModel>();
        s.AddTransient<SearchViewModel>();
        return s;
    }
}
