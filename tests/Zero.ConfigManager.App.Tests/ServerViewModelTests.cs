using System.Text.Json.Nodes;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Tests;

public class ServerViewModelTests
{
    /// <summary>A sandbox shaped like the real folder before the server config was applied (ImproveGame file present, the rest absent).</summary>
    private static Sandbox UnappliedSandbox(IEnumerable<string>? missingServerMods = null)
    {
        var sandbox = new Sandbox();
        sandbox.EnableServerMods(missingServerMods);
        sandbox.WriteOriginalImproveConfigs();
        return sandbox;
    }

    private static string[] ServerFiles => ServerConfigDefinition.LoadEmbedded().Metadata.ManagedServerConfigs.Select(c => c.FileName).ToArray();

    [Fact]
    public async Task Page_ShowsTheDifferencesGroupedByModAndConfig()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);

        var vm = await host.ServerPageAsync();

        Assert.Equal(40, vm.DifferenceCount);
        Assert.Equal("40 differences", vm.StatusText);
        Assert.Equal(StatusKind.Warning, vm.StatusKind);
        Assert.False(vm.IsApplied);
        Assert.True(vm.CanApply);
        Assert.Null(vm.ApplyTooltip);
        Assert.Equal(10, vm.Mods.Count);
        Assert.Contains("18 reset to default", vm.SummaryText);
        var improve = vm.Mods.Single(m => m.Configs.Any(c => c.FileName == TestData.ImproveServerFile));
        var rows = improve.Configs.Single().Rows;
        Assert.Equal(24, rows.Count);
        var ammo = rows.Single(r => r.Path == "NoConsume_Ammo");
        Assert.Equal("On (default)", ammo.CurrentText); // absent from the file = default
        Assert.Equal("Off", ammo.DesiredText);
        Assert.False(string.IsNullOrWhiteSpace(ammo.Reason));
        Assert.True(rows.Single(r => r.Path == "TownNPCSpawnSpeed").IsReset);
        Assert.All(vm.Mods.SelectMany(m => m.Configs).SelectMany(c => c.Rows), r => Assert.True(r.HasReason, r.Path));
        Assert.Equal(14, vm.AlreadyCount);
        Assert.False(vm.IsExpanded); // "Already as desired" starts collapsed
        Assert.All(ServerFiles.Where(f => f != TestData.ImproveServerFile), f => Assert.False(File.Exists(sandbox.ConfigPath(f)))); // planning writes nothing
    }

    [Fact]
    public async Task Apply_WritesTheFilesAndABackupSet_ThenShowsTheAppliedState()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();
        var beforeImprove = File.ReadAllBytes(sandbox.ConfigPath(TestData.ImproveServerFile));

        await vm.ApplyCommand.ExecuteAsync(null);

        var confirm = Assert.Single(host.Dialogs.Confirms);
        Assert.Contains("40 settings in 10 files", confirm.Message);
        Assert.Contains("18 of them reset", confirm.Message);
        Assert.True(host.Toasts.Has(ToastKind.Success, "40 setting(s) changed"));
        Assert.Equal(JsonValue.Create(6)!.ToJsonString(), sandbox.ReadConfig("DefinitiveMultiplayer_ServerConfig.json")["BossFightLives"]!.ToJsonString());
        var improve = sandbox.ReadConfig(TestData.ImproveServerFile);
        Assert.False((bool)improve["NoConsume_Ammo"]!);
        Assert.False(improve.ContainsKey("TownNPCSpawnSpeed"));
        Assert.True((bool)improve["SuperVault"]!); // kept
        var set = (await host.Backups.ListAsync()).First(s => s.Reason == ServerConfigService.BackupReason);
        Assert.Equal(10, set.Files.Count);
        Assert.True(set.IsValid);
        Assert.Equal(beforeImprove, await File.ReadAllBytesAsync(Path.Combine(set.DirectoryPath, "files", TestData.ImproveServerFile)));

        // Refreshed by itself: the page now says applied.
        Assert.Equal(0, vm.DifferenceCount);
        Assert.True(vm.IsApplied);
        Assert.Equal("Server config applied", vm.StatusText);
        Assert.Equal(StatusKind.Success, vm.StatusKind);
        Assert.Empty(vm.Mods);
        Assert.False(vm.CanApply);
        Assert.Equal(36, vm.AlreadyCount);
    }

    [Fact]
    public async Task Apply_IsDisabledWhileTheGameRuns_AndNothingIsWritten()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();

        host.Monitor.SetRunning(true);
        host.State.SetGameRunning(true);

        Assert.False(vm.CanApply);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Contains("tModLoader is running", vm.ApplyTooltip);
        Assert.Equal("Game running", vm.StatusText);
        Assert.Equal(StatusKind.Warning, vm.StatusKind);

        // Even a direct write is refused by the shared transaction.
        var result = await host.Get<ServerConfigService>().ApplyAsync();
        Assert.Equal(TransactionStatus.BlockedGameRunning, result.Status);
        Assert.Empty(host.Dialogs.Confirms);
        Assert.False(File.Exists(sandbox.ConfigPath("DefinitiveMultiplayer_ServerConfig.json")));
        Assert.Equal(40, (await host.ServerPageAsync()).DifferenceCount);
    }

    [Fact]
    public async Task DecliningTheConfirmation_ChangesNothing()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();
        host.Dialogs.ConfirmAnswer = _ => false;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Single(host.Dialogs.Confirms);
        Assert.Empty(host.Toasts.Toasts);
        Assert.False(File.Exists(sandbox.ConfigPath("DefinitiveMultiplayer_ServerConfig.json")));
        Assert.Equal(40, vm.DifferenceCount);
    }

    [Fact]
    public async Task RestoringTheBackupFromTheBackupsPage_MakesThePageShowTheDifferencesAgain()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.True(vm.IsApplied);
        var set = (await host.Backups.ListAsync()).First(s => s.Reason == ServerConfigService.BackupReason);

        var backups = await host.BackupsPageAsync();
        var row = backups.Sets.Single(s => s.Id == set.Id);
        await backups.RestoreAllCommand.ExecuteAsync(row);

        Assert.True(host.Toasts.Has(ToastKind.Success, "Restored"));
        Assert.False(File.Exists(sandbox.ConfigPath("DefinitiveMultiplayer_ServerConfig.json"))); // did not exist before the apply
        Assert.True(await Eventually.WaitAsync(() => vm.DifferenceCount == 40), "The page did not refresh after the restore."); // refreshed by the transaction
        Assert.Equal("40 differences", vm.StatusText);
    }

    [Fact]
    public async Task ModsThatAreNotInstalled_AreSkipped_AndGetNoFile()
    {
        using var sandbox = UnappliedSandbox(missingServerMods: ["WeaponDisplay", "UsefulNPCs"]);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();

        Assert.Contains("WeaponDisplay", vm.SkippedText);
        Assert.Contains("UsefulNPCs", vm.SkippedText);
        Assert.Equal(36, vm.DifferenceCount);
        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.False(File.Exists(sandbox.ConfigPath("WeaponDisplay_ConfigurationServer.json")));
        Assert.False(File.Exists(sandbox.ConfigPath("UsefulNPCs_UsefulConfig.json")));
        Assert.True(vm.IsApplied);
    }

    [Fact]
    public async Task CorruptFile_ShowsAProblem_AndBlocksApply()
    {
        using var sandbox = UnappliedSandbox();
        sandbox.WriteConfig("FancyWhips_FancyWhipsConfig.json", "{ broken");
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();

        Assert.True(vm.HasProblems);
        Assert.Equal("Needs attention", vm.StatusText);
        Assert.False(vm.CanApply);
        Assert.Contains("FancyWhips_FancyWhipsConfig.json", Assert.Single(vm.Problems));
        Assert.Equal("{ broken", File.ReadAllText(sandbox.ConfigPath("FancyWhips_FancyWhipsConfig.json")));
    }

    [Fact]
    public async Task OpenFolder_UsesTheModConfigsFolder()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();

        vm.OpenFolderCommand.Execute(null);

        Assert.Equal(sandbox.ModConfigs, host.Shell.Opened.Last(), ignoreCase: true);
    }
}
