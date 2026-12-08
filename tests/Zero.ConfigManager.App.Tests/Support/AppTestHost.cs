using Microsoft.Extensions.DependencyInjection;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Profiles;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Tests.Support;

/// <summary>
/// The real app object graph (Core services + view models, composed by <see cref="AppComposition"/>) running on a <see cref="Sandbox"/>,
/// with only the outside world faked: dialogs, toasts, game process, registry, Documents and the UI dispatcher.
/// Creating a second host on the same sandbox simulates restarting the app.
/// </summary>
public sealed class AppTestHost : IAsyncDisposable
{
    private readonly ServiceProvider _services;

    private AppTestHost(Sandbox sandbox, RuntimeOverrides overrides)
    {
        Sandbox = sandbox;
        Dialogs = new FakeDialogService();
        Toasts = new FakeToastService();
        Monitor = new FakeGameMonitor();
        Shell = new FakeShellService();

        var s = new ServiceCollection();
        s.AddLogging();
        s.AddZeroServices(new AppPaths(sandbox.DataRoot), TestData.Registry, TestData.Presets, overrides);
        // Fakes registered last win over the composition's defaults.
        s.AddSingleton<IUiDispatcher>(new InlineDispatcher());
        s.AddSingleton<IRegistryReader>(new NoRegistryReader());
        s.AddSingleton<IUserFolders>(new SandboxUserFolders(sandbox.Documents));
        s.AddSingleton<IGameProcessMonitor>(Monitor);
        s.AddSingleton<IDialogService>(Dialogs);
        s.AddSingleton<IToastService>(Toasts);
        s.AddSingleton<IShellService>(Shell);
        _services = s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public Sandbox Sandbox { get; }
    public FakeDialogService Dialogs { get; }
    public FakeToastService Toasts { get; }
    public FakeGameMonitor Monitor { get; }
    public FakeShellService Shell { get; }

    public T Get<T>() where T : notnull => _services.GetRequiredService<T>();

    public AppState State => Get<AppState>();
    public AppSettingsStore Settings => Get<AppSettingsStore>();
    public ConfigStore Store => Get<ConfigStore>();
    public PendingChangeSet Pending => Get<PendingChangeSet>();
    public BackupService Backups => Get<BackupService>();
    public ProfileService ProfileService => Get<ProfileService>();
    public IConfigTransaction Transaction => Get<IConfigTransaction>();
    public PendingChangePersistence Persistence => Get<PendingChangePersistence>();
    public SettingsViewModelFactory SettingsFactory => Get<SettingsViewModelFactory>();

    /// <summary>
    /// Builds the graph and runs the controller's startup (settings, discovery, config load, pending restore, first-run snapshot).
    /// <paramref name="forceSaveDir"/> passes the sandbox save folder as <c>--save-dir</c>; pass false to test the saved Settings override instead.
    /// </summary>
    public static async Task<AppTestHost> StartAsync(Sandbox sandbox, bool forceSaveDir = true)
    {
        var host = new AppTestHost(sandbox, new RuntimeOverrides(sandbox.DataRoot, forceSaveDir ? sandbox.SaveDir : null));
        await host.Get<AppController>().StartAsync();
        return host;
    }

    public async Task<ProfilesViewModel> ProfilesPageAsync()
    {
        var vm = Get<ProfilesViewModel>();
        Assert.True(await Eventually.WaitAsync(() => vm.IsLoaded), "The profiles page did not finish loading.");
        return vm;
    }

    public async Task<BackupsViewModel> BackupsPageAsync()
    {
        var vm = Get<BackupsViewModel>();
        Assert.True(await Eventually.WaitAsync(() => vm.IsLoaded), "The backups page did not finish loading.");
        return vm;
    }

    public async Task<ServerViewModel> ServerPageAsync()
    {
        var vm = Get<ServerViewModel>();
        Assert.True(await Eventually.WaitAsync(() => vm.IsLoaded), "The server page did not finish loading.");
        return vm;
    }

    public SettingsPageViewModel SettingsPage() => Get<SettingsPageViewModel>();

    public CategoryPageViewModel CategoryPage(SettingCategory category, string title)
        => new(category, title, TestData.Registry, SettingsFactory);

    /// <summary>Reloads the store from disk after a test changed a config file behind the app's back.</summary>
    public Task ReloadStoreAsync() => Store.LoadAllAsync();

    public ValueTask DisposeAsync()
    {
        _services.Dispose();
        return ValueTask.CompletedTask;
    }
}
