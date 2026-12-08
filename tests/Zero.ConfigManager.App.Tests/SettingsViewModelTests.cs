using System.Text.Json.Nodes;
using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.AppData;

namespace Zero.ConfigManager.App.Tests;

public class SettingsViewModelTests
{
    private static bool SamePath(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task WithoutAnySaveFolder_DiscoveryReportsAnEnvironmentError()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        var vm = host.SettingsPage();

        Assert.True(host.State.HasEnvironmentError);
        Assert.Equal("Not found", vm.SaveDirText);
        Assert.Equal("Not found", vm.ModConfigsDirText);
        Assert.Equal("Detected automatically", vm.SaveSourceText);
        Assert.False(vm.IsSaveManual);
    }

    [Fact]
    public async Task BrowseSave_RemembersTheFolder_AndRerunsDiscoveryAgainstIt()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        var vm = host.SettingsPage();
        host.Dialogs.FolderAnswer = _ => sandbox.SaveDir;

        await vm.BrowseSaveCommand.ExecuteAsync(null);

        Assert.Equal("Choose the tModLoader save folder", host.Dialogs.FolderPicks.Single().Title);
        Assert.True(SamePath(sandbox.SaveDir, host.State.DiscoveryResult!.SaveDir));
        Assert.True(SamePath(Path.Combine(sandbox.SaveDir, "ModConfigs"), host.State.DiscoveryResult.ModConfigsDir));
        Assert.True(SamePath(sandbox.SaveDir, vm.SaveDirText));
        Assert.True(SamePath(Path.Combine(sandbox.SaveDir, "ModConfigs"), vm.ModConfigsDirText));
        Assert.True(vm.IsSaveManual);
        Assert.Equal("Set manually", vm.SaveSourceText);
        Assert.False(host.State.HasEnvironmentError);
        Assert.True(SamePath(sandbox.SaveDir, host.Settings.Current.ManualSaveDir));
        Assert.True(host.Toasts.Has(ToastKind.Success, "Folders updated"));

        // The configs were reloaded from the sandbox, and the first-run snapshot now exists.
        var lights = TestData.Registry.Resolve(TestData.Lights("lightIntensity"))!;
        Assert.Equal(0.8, (double)host.Store.GetEffective(lights).Value!);
        Assert.Single(await host.Backups.ListAsync());

        // The choice survives a restart (it is in settings.json).
        var saved = JsonNode.Parse(File.ReadAllText(Path.Combine(sandbox.DataRoot, "settings.json")))!;
        Assert.True(SamePath(sandbox.SaveDir, (string?)saved["manualSaveDir"]));
        await host.DisposeAsync();
        await using var again = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        Assert.True(SamePath(sandbox.SaveDir, again.State.DiscoveryResult!.SaveDir));
    }

    [Fact]
    public async Task BrowseSave_Cancelled_ChangesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        var vm = host.SettingsPage();
        host.Dialogs.FolderAnswer = _ => null;

        await vm.BrowseSaveCommand.ExecuteAsync(null);

        Assert.Null(host.Settings.Current.ManualSaveDir);
        Assert.Null(host.State.DiscoveryResult!.SaveDir);
        Assert.Empty(host.Toasts.Toasts);
    }

    [Fact]
    public async Task BrowseSave_ToAFolderThatDoesNotExist_WarnsAndFallsBack()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        var vm = host.SettingsPage();
        host.Dialogs.FolderAnswer = _ => Path.Combine(sandbox.Root, "does-not-exist");

        await vm.BrowseSaveCommand.ExecuteAsync(null);

        Assert.True(host.Toasts.Has(ToastKind.Warning, "does not exist"));
        Assert.Null(host.State.DiscoveryResult!.SaveDir);
    }

    [Fact]
    public async Task UseAutomatic_ClearsTheOverride_AndRerunsDiscovery()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox, forceSaveDir: false);
        var vm = host.SettingsPage();
        host.Dialogs.FolderAnswer = _ => sandbox.SaveDir;
        await vm.BrowseSaveCommand.ExecuteAsync(null);
        Assert.True(vm.IsSaveManual);

        await vm.AutoSaveCommand.ExecuteAsync(null);

        Assert.Null(host.Settings.Current.ManualSaveDir);
        Assert.False(vm.IsSaveManual);
        Assert.Equal("Detected automatically", vm.SaveSourceText);
        Assert.Null(host.State.DiscoveryResult!.SaveDir); // the fake Documents folder holds no tModLoader data
        Assert.Equal("Not found", vm.SaveDirText);
        var saved = JsonNode.Parse(File.ReadAllText(Path.Combine(sandbox.DataRoot, "settings.json")))!;
        Assert.Null(saved["manualSaveDir"]);
    }

    [Fact]
    public async Task InstallFolder_BrowseAndAutomatic_WorkTheSameWay()
    {
        using var sandbox = new Sandbox();
        var fakeInstall = Directory.CreateDirectory(Path.Combine(sandbox.Root, "tml")).FullName;
        File.WriteAllText(Path.Combine(fakeInstall, "tModLoader.dll"), "x");
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = host.SettingsPage();
        host.Dialogs.FolderAnswer = _ => fakeInstall;

        await vm.BrowseInstallCommand.ExecuteAsync(null);

        Assert.True(SamePath(fakeInstall, host.State.DiscoveryResult!.InstallDir));
        Assert.True(vm.IsInstallManual);
        Assert.Equal("Set manually", vm.InstallSourceText);

        await vm.AutoInstallCommand.ExecuteAsync(null);

        Assert.Null(host.State.DiscoveryResult!.InstallDir);
        Assert.False(vm.IsInstallManual);
        Assert.Equal("Not found", vm.InstallDirText);
    }

    [Fact]
    public async Task SaveDirOption_ForcesTheFolder_ShowsItsSource_AndIsNeverPersisted()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox); // --save-dir
        var vm = host.SettingsPage();

        Assert.True(SamePath(sandbox.SaveDir, host.State.DiscoveryResult!.SaveDir));
        Assert.Contains("--save-dir", vm.SaveSourceText);
        Assert.Null(host.Settings.Current.ManualSaveDir);
        Assert.False(File.Exists(Path.Combine(sandbox.DataRoot, "settings.json")) && File.ReadAllText(Path.Combine(sandbox.DataRoot, "settings.json")).Contains(sandbox.SaveDir.Replace("\\", "\\\\")));
    }

    [Fact]
    public async Task BackupRetention_IsClampedBetween10And500_WhenSaved()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = host.SettingsPage();
        Assert.Equal(10, vm.RetentionMinimum);
        Assert.Equal(500, vm.RetentionMaximum);
        Assert.Equal(50, vm.BackupRetention); // default

        vm.BackupRetention = 5;
        Assert.True(await Eventually.WaitAsync(() => host.Settings.Current.BackupRetention == 10));
        vm.BackupRetention = 9999;
        Assert.True(await Eventually.WaitAsync(() => host.Settings.Current.BackupRetention == 500));
        vm.BackupRetention = 250.4;
        Assert.True(await Eventually.WaitAsync(() => host.Settings.Current.BackupRetention == 250));
        vm.BackupRetention = 10;
        Assert.True(await Eventually.WaitAsync(() => host.Settings.Current.BackupRetention == 10));
        vm.BackupRetention = 500;
        Assert.True(await Eventually.WaitAsync(() => host.Settings.Current.BackupRetention == 500));

        var saved = JsonNode.Parse(File.ReadAllText(Path.Combine(sandbox.DataRoot, "settings.json")))!;
        Assert.Equal(500, (int)saved["backupRetention"]!);
    }

    [Theory]
    [InlineData(3, 10)]
    [InlineData(10, 10)]
    [InlineData(123, 123)]
    [InlineData(500, 500)]
    [InlineData(5000, 500)]
    public async Task BackupRetention_FromSettingsFile_IsShownWithinTheBounds(int stored, int shown)
    {
        using var sandbox = new Sandbox();
        File.WriteAllText(Path.Combine(sandbox.DataRoot, "settings.json"), $$"""{ "backupRetention": {{stored}} }""");
        await using var host = await AppTestHost.StartAsync(sandbox);

        Assert.Equal(shown, host.SettingsPage().BackupRetention);
    }

    [Fact]
    public async Task ApplyWhenClosed_IsSaved()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = host.SettingsPage();
        Assert.True(vm.ApplyWhenClosed);

        vm.ApplyWhenClosed = false;

        Assert.True(await Eventually.WaitAsync(() => !host.Settings.Current.ApplyPendingWhenGameCloses));
        var again = new AppSettingsStore(new AppPaths(sandbox.DataRoot), Microsoft.Extensions.Logging.Abstractions.NullLogger<AppSettingsStore>.Instance);
        Assert.False((await again.LoadAsync()).ApplyPendingWhenGameCloses);
    }

    [Fact]
    public async Task OpenFolders_GoThroughTheShellService()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = host.SettingsPage();

        vm.OpenLogsCommand.Execute(null);
        vm.OpenBackupsCommand.Execute(null);

        Assert.Equal([Path.Combine(sandbox.DataRoot, "Logs"), Path.Combine(sandbox.DataRoot, "Backups")], host.Shell.Opened.Select(p => p!));
    }
}

public class StartupOptionsTests
{
    [Fact]
    public void NoArguments_MeansNoSandbox()
    {
        var o = Infrastructure_Parse([]);
        Assert.False(o.IsSandbox);
    }

    [Fact]
    public void BothOptions_AreParsed_InEitherForm()
    {
        var o = Infrastructure_Parse(["--data-root", @"C:\x\data", "--save-dir=C:\\x\\save"]);
        Assert.Equal(@"C:\x\data", o.DataRoot);
        Assert.Equal(@"C:\x\save", o.SaveDir);
        Assert.True(o.IsSandbox);
    }

    [Fact]
    public void RelativePaths_BecomeAbsolute()
    {
        var o = Infrastructure_Parse(["--data-root", "rel-data"]);
        Assert.Equal(Path.GetFullPath("rel-data"), o.DataRoot);
        Assert.Null(o.SaveDir);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--data-root")]
    [InlineData("--save-dir", "--data-root", "x")]
    [InlineData("--data-root=")]
    public void BadArguments_AreRejectedWithAMessage(params string[] args)
    {
        var result = StartupOptions.Parse(args, out var error);
        Assert.Null(result);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    private static RuntimeOverrides Infrastructure_Parse(string[] args)
    {
        var result = StartupOptions.Parse(args, out var error);
        Assert.True(result is not null, error);
        return result!;
    }
}
