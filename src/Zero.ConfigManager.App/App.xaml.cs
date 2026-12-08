using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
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
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App;

/// <summary>Composition root: single instance, logging, fatal-error handling, DI container, startup.</summary>
public partial class App : Application
{
    private const string MutexName = @"Local\ZeroConfigManager.SingleInstance";
    private const string AppTitle = "ZERO Configuration Manager";

    private Mutex? _singleInstance;
    private FileLoggerProvider? _fileLog;
    private ILogger? _log;
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            MessageBox.Show($"{AppTitle} is already running. Switch to the open window instead.", AppTitle,
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppPaths paths;
        try
        {
            paths = AppPaths.CreateDefault();
            paths.EnsureCreated();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The app data folder could not be created:\n{ex.Message}", AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _fileLog = new FileLoggerProvider(paths.Logs, keepFiles: 7);
        _log = _fileLog.CreateLogger("App");
        InstallGlobalHandlers();

        CompatibilityRegistry registry;
        IReadOnlyList<PerformancePreset> presets;
        try
        {
            registry = RegistryLoader.LoadEmbedded();
            presets = PresetLoader.LoadEmbedded(registry);
        }
        catch (Exception ex) when (ex is RegistryLoadException or PresetLoadException)
        {
            _log.LogCritical(ex, "The embedded registry or presets are invalid");
            var details = ex is RegistryLoadException r ? r.Errors : ((PresetLoadException)ex).Errors;
            MessageBox.Show($"The built-in settings data is damaged and the app cannot start.\n\n{ex.Message}\n{string.Join("\n", details.Take(5))}",
                AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        try
        {
            _services = BuildServices(paths, registry, presets);
            var window = new MainWindow(_services.GetRequiredService<MainViewModel>());
            MainWindow = window;
            window.Show();
            _ = StartCoreAsync();
        }
        catch (Exception ex)
        {
            _log.LogCritical(ex, "The app could not start");
            MessageBox.Show($"The app could not start:\n{ex.Message}", AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task StartCoreAsync()
    {
        try { await _services!.GetRequiredService<AppController>().StartAsync(); }
        catch (Exception ex) { ReportUnhandled(ex, "startup"); }
    }

    private ServiceProvider BuildServices(AppPaths paths, CompatibilityRegistry registry, IReadOnlyList<PerformancePreset> presets)
    {
        var s = new ServiceCollection();

        s.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Information);
            b.AddFilter("Microsoft", LogLevel.Warning);
            b.AddProvider(_fileLog!);
            b.AddProvider(new DebugLoggerProvider());
        });

        // Core
        s.AddSingleton(paths);
        s.AddSingleton(registry);
        s.AddSingleton(presets);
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
        s.AddSingleton<PresetEngine>();
        s.AddSingleton<ProfileService>();
        s.AddSingleton<DefaultsService>();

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
        s.AddTransient<SettingsPageViewModel>();
        s.AddTransient<SearchViewModel>();

        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = false });
    }

    private void InstallGlobalHandlers()
    {
        DispatcherUnhandledException += (_, e) =>
        {
            ReportUnhandled(e.Exception, "UI");
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            _log?.LogCritical(e.ExceptionObject as Exception, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ReportUnhandled(e.Exception, "background task");
            e.SetObserved();
        };
    }

    private void ReportUnhandled(Exception ex, string source)
    {
        _log?.LogError(ex, "Unhandled exception in {Source}", source);
        try
        {
            _services?.GetService<IToastService>()?.Error("Something went wrong. The details were written to the log file.", "Unexpected error");
        }
        catch (Exception toastEx) when (toastEx is InvalidOperationException or ObjectDisposedException)
        {
            // The toast host is not available (shutting down); the log already has the details.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _services?.GetService<AppController>()?.Dispose(); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException) { /* shutting down */ }
        _services?.Dispose();
        _fileLog?.Dispose();
        if (_singleInstance is not null)
        {
            try { _singleInstance.ReleaseMutex(); }
            catch (ApplicationException) { /* not owned */ }
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
