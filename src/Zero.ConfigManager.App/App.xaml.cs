using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App;

/// <summary>Composition root: single instance, logging, fatal-error handling, DI container, startup.</summary>
public partial class App : Application
{
    private const string MutexBaseName = @"Local\ZeroConfigManager.SingleInstance";
    private const string AppTitle = "ZERO Configuration Manager";

    private Mutex? _singleInstance;
    private FileLoggerProvider? _fileLog;
    private ILogger? _log;
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var overrides = StartupOptions.Parse(e.Args, out var optionError);
        if (overrides is null)
        {
            MessageBox.Show($"{optionError}\n\n{StartupOptions.Usage}", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown(2);
            return;
        }

        // A sandbox (own data root) may run next to the real app, so its instance lock is per data root.
        var mutexName = overrides.DataRoot is null ? MutexBaseName : MutexBaseName + "." + Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(overrides.DataRoot.ToUpperInvariant())))[..16];
        _singleInstance = new Mutex(true, mutexName, out var createdNew);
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
            paths = overrides.DataRoot is { } root ? new AppPaths(root) : AppPaths.CreateDefault();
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
        if (overrides.IsSandbox)
            _log.LogInformation("Sandbox mode: data root {DataRoot}, save folder {SaveDir}", paths.Root, overrides.SaveDir ?? "(automatic)");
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
            _services = BuildServices(paths, registry, presets, overrides);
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

    private ServiceProvider BuildServices(AppPaths paths, CompatibilityRegistry registry, IReadOnlyList<PerformancePreset> presets, RuntimeOverrides overrides)
    {
        var s = new ServiceCollection();

        s.AddLogging(b =>
        {
            b.SetMinimumLevel(LogLevel.Information);
            b.AddFilter("Microsoft", LogLevel.Warning);
            b.AddProvider(_fileLog!);
            b.AddProvider(new DebugLoggerProvider());
        });
        s.AddZeroServices(paths, registry, presets, overrides);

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
