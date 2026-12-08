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
        var set = (await host.Backups.ListAsync()).First(s => s.Reason == "Server preset STANDARD");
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
        var set = (await host.Backups.ListAsync()).First(s => s.Reason == "Server preset STANDARD");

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
    public async Task Cards_ShowRelaxedStandardChallenge_WithAComfortMeter_AndNoneActiveOnACustomFolder()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);

        var vm = await host.ServerPageAsync();

        Assert.Equal(["RELAXED", "STANDARD", "CHALLENGE"], vm.Cards.Select(c => c.Name));
        Assert.Equal([3, 2, 1], vm.Cards.Select(c => c.Segments.Count(s => s)));
        Assert.All(vm.Cards, c => { Assert.Equal(3, c.Segments.Count); Assert.False(string.IsNullOrWhiteSpace(c.Description)); });
        Assert.All(vm.Cards, c => Assert.False(c.IsActive));
        Assert.Null(vm.ActivePresetId);
        Assert.True(vm.IsCustom); // the original folder matches no preset
        Assert.Equal("STANDARD", vm.SelectedName); // a custom folder starts on the modpack's decided state
        Assert.Equal("Apply STANDARD", vm.ApplyText);
        Assert.Contains("Vanilla", vm.LivesNoteText);
    }

    [Fact]
    public async Task SelectingAPreset_ShowsItsDifferences_AndWritesNothing()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();
        var challenge = vm.Cards.Single(c => c.Name == "CHALLENGE");
        var expected = host.Get<ServerConfigService>().Plan("challenge");

        vm.SelectCardCommand.Execute(challenge);

        Assert.True(challenge.IsSelected);
        Assert.Single(vm.Cards, c => c.IsSelected);
        Assert.Equal("CHALLENGE", vm.SelectedName);
        Assert.Equal("Apply CHALLENGE", vm.ApplyText);
        Assert.Equal(expected.ChangeCount, vm.DifferenceCount);
        Assert.NotEqual(40, vm.DifferenceCount);
        var rows = vm.Mods.SelectMany(m => m.Configs).SelectMany(c => c.Rows).ToList();
        Assert.Equal(expected.ChangeCount, rows.Count);
        Assert.All(rows, r => Assert.True(r.HasReason, r.Path));
        Assert.Equal("200", rows.Single(r => r.Path == "NoConsume_PotionRequirement").DesiredText);
        Assert.Contains("Vanilla", vm.LivesNoteText); // CHALLENGE keeps Vanilla lives: limited lives would add difficulty
        Assert.True(vm.CanApply);
        Assert.All(ServerFiles.Where(f => f != TestData.ImproveServerFile), f => Assert.False(File.Exists(sandbox.ConfigPath(f))));

        // The selection survives a refresh from disk.
        await vm.ReloadAsync();
        Assert.Equal("CHALLENGE", vm.SelectedName);
    }

    [Fact]
    public async Task ApplyingASelectedPreset_WritesIt_AndTheActiveChipFollows()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();

        vm.SelectCardCommand.Execute(vm.Cards.Single(c => c.Name == "RELAXED"));
        await vm.ApplyCommand.ExecuteAsync(null);

        var confirm = Assert.Single(host.Dialogs.Confirms);
        Assert.Contains("RELAXED", confirm.Title);
        Assert.Equal("Apply RELAXED", confirm.ConfirmText);
        Assert.True(host.Toasts.Has(ToastKind.Success, "RELAXED server preset applied"));
        Assert.Equal("relaxed", vm.ActivePresetId);
        Assert.Equal(["RELAXED"], vm.Cards.Where(c => c.IsActive).Select(c => c.Name));
        Assert.False(vm.IsCustom);
        Assert.True(vm.IsApplied);
        Assert.Equal("Server config applied", vm.StatusText);
        Assert.Equal("relaxed", host.Get<ServerConfigService>().DetectActive());
        Assert.Equal(100, (int)sandbox.ReadConfig(TestData.ImproveServerFile)["BedTimeRate"]!);
        Assert.False(sandbox.ReadConfig(TestData.ImproveServerFile).ContainsKey("NoConsume_PotionRequirement")); // RELAXED = the mod's 30
        Assert.Contains((await host.Backups.ListAsync()), s => s.Reason == "Server preset RELAXED");

        // Switching to CHALLENGE shows its differences first, then applying moves the ACTIVE chip.
        vm.SelectCardCommand.Execute(vm.Cards.Single(c => c.Name == "CHALLENGE"));
        Assert.True(vm.HasDifferences);
        Assert.Equal("relaxed", vm.ActivePresetId); // nothing was written yet
        await vm.ApplyCommand.ExecuteAsync(null);
        Assert.Equal("challenge", vm.ActivePresetId);
        Assert.Equal(["CHALLENGE"], vm.Cards.Where(c => c.IsActive).Select(c => c.Name));
        Assert.Equal(200, (int)sandbox.ReadConfig(TestData.ImproveServerFile)["NoConsume_PotionRequirement"]!);
        Assert.Equal(6, (int)sandbox.ReadConfig("DefinitiveMultiplayer_ServerConfig.json")["BossFightLives"]!); // Vanilla in every preset
    }

    [Fact]
    public async Task ActiveDetection_FollowsChangesMadeOutsideThePage()
    {
        using var sandbox = UnappliedSandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ServerPageAsync();
        Assert.True(vm.IsCustom);

        Assert.True((await host.Get<ServerConfigService>().ApplyAsync("challenge")).IsSuccess); // e.g. the Backups page or the CLI
        await vm.ReloadAsync();
        Assert.Equal("challenge", vm.ActivePresetId);
        Assert.Equal("CHALLENGE", vm.SelectedName); // the user had not chosen: the page follows the active preset
        Assert.True(vm.IsApplied);

        var improve = sandbox.ReadConfig(TestData.ImproveServerFile);
        improve["GrabDistance"] = 9; // a manual tweak: no preset matches any more
        sandbox.WriteConfig(TestData.ImproveServerFile, improve.ToJsonString());
        await vm.ReloadAsync();
        Assert.Null(vm.ActivePresetId);
        Assert.True(vm.IsCustom);
        Assert.Equal(1, vm.DifferenceCount); // CHALLENGE is still the selection and shows the one stray key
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
