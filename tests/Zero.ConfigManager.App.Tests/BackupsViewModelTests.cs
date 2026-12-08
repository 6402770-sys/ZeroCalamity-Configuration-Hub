using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Backups;

namespace Zero.ConfigManager.App.Tests;

public class BackupsViewModelTests
{
    private static string[] FixtureFiles => [TestData.LightsFile, TestData.LootBeamsFile, TestData.TorchesFile];

    [Fact]
    public async Task FirstRun_CreatesOneFullSnapshot_ThatCannotBeDeleted()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();

        var first = Assert.Single(vm.Sets);
        Assert.Equal("First run snapshot", first.Reason);
        Assert.Equal("Full snapshot", first.KindText);
        Assert.True(first.IsValid);
        Assert.False(first.CanDelete);
        Assert.NotNull(first.DeleteTooltip);

        await vm.DeleteCommand.ExecuteAsync(first);

        Assert.Single(vm.Sets);
        Assert.Empty(host.Dialogs.Confirms); // refused before asking
        Assert.True(host.Toasts.Has(ToastKind.Info, "last valid backup"));
        Assert.Equal(BackupDeleteResult.RefusedLastValidSet, await host.Backups.DeleteAsync(first.Id)); // the service says no too
        Assert.True(Directory.Exists(first.Set.DirectoryPath));
    }

    [Fact]
    public async Task CreateBackupNow_BacksUpTheExistingManagedFiles()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();

        await vm.CreateBackupCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.Sets.Count);
        var manual = vm.Sets.Single(s => s.Reason == "Manual backup");
        Assert.Equal("Manual", manual.KindText);
        Assert.Equal("3 files", manual.FileCountText);
        Assert.Equal(FixtureFiles.Order(), manual.Files.Select(f => f.FileName).Order());
        Assert.All(manual.Files, f => Assert.True(f.Existed));
        Assert.True(manual.IsValid);
        foreach (var file in FixtureFiles)
            Assert.Equal(File.ReadAllBytes(sandbox.ConfigPath(file)), File.ReadAllBytes(Path.Combine(manual.Set.DirectoryPath, "files", file)));
        Assert.True(host.Toasts.Has(ToastKind.Success, "Backup created (3 config file"));
        Assert.True(vm.Sets.All(s => s.CanDelete)); // two valid sets now
    }

    [Fact]
    public async Task CreateBackupNow_WithNoConfigFiles_ExplainsInsteadOfCreatingAnEmptySet()
    {
        using var sandbox = new Sandbox(skipFixtures: FixtureFiles);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();

        await vm.CreateBackupCommand.ExecuteAsync(null);

        Assert.Single(vm.Sets);
        Assert.True(host.Toasts.Has(ToastKind.Info, "nothing to back up"));
    }

    [Fact]
    public async Task FullSnapshot_RecordsEveryManagedFile_IncludingTheOnesThatDoNotExist()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();

        await vm.FullSnapshotCommand.ExecuteAsync(null);

        var snapshot = vm.Sets.Single(s => s.Reason == "Manual full snapshot");
        Assert.Equal(BackupKind.Full, snapshot.Set.Kind);
        Assert.Equal(TestData.Registry.ConfigFileNames.Count(), snapshot.Files.Count);
        Assert.Equal(3, snapshot.Files.Count(f => f.Existed));
        var absent = snapshot.Files.First(f => !f.Existed);
        Assert.Equal("New (did not exist)", absent.StateText);
        Assert.True(snapshot.IsValid);
        Assert.True(host.Toasts.Has(ToastKind.Success, "Full snapshot created"));
    }

    [Fact]
    public async Task RestoreFile_PutsTheBackedUpBytesBack_AfterBackingUpTheCurrentState()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        await vm.CreateBackupCommand.ExecuteAsync(null);
        var manual = vm.Sets.Single(s => s.Reason == "Manual backup");
        var original = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        sandbox.WriteConfig(TestData.LightsFile, """{ "lightIntensity": 1.15, "Extra": "changed outside" }""");
        var changed = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));

        await vm.RestoreFileCommand.ExecuteAsync(manual.Files.Single(f => f.FileName == TestData.LightsFile));

        Assert.Equal(original, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
        var confirm = Assert.Single(host.Dialogs.Confirms);
        Assert.True(confirm.IsDanger);
        Assert.Equal($"Restore {TestData.LightsFile}?", confirm.Title);
        var safety = vm.Sets.Single(s => s.Reason.StartsWith("Before restoring " + TestData.LightsFile, StringComparison.Ordinal));
        Assert.Equal("Automatic", safety.KindText);
        Assert.Equal(changed, File.ReadAllBytes(Path.Combine(safety.Set.DirectoryPath, "files", TestData.LightsFile)));
        Assert.True(host.Toasts.Has(ToastKind.Success, $"Restored {TestData.LightsFile}"));
    }

    [Fact]
    public async Task RestoreFile_DeclinedConfirmation_ChangesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        var first = vm.Sets.Single();
        sandbox.WriteConfig(TestData.LightsFile, """{ "lightIntensity": 1.15 }""");
        var before = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        host.Dialogs.ConfirmAnswer = _ => false;

        await vm.RestoreFileCommand.ExecuteAsync(first.Files.Single(f => f.FileName == TestData.LightsFile));

        Assert.Equal(before, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
        Assert.Single(vm.Sets);
    }

    [Fact]
    public async Task RestoreFile_OfAFileThatDidNotExist_DeletesTheCurrentOne()
    {
        using var sandbox = new Sandbox(skipFixtures: [TestData.TorchesFile]);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        var first = vm.Sets.Single();
        var entry = first.Files.Single(f => f.FileName == TestData.TorchesFile);
        Assert.False(entry.Existed);
        sandbox.WriteConfig(TestData.TorchesFile, """{ "DisableTorchFlickering": true }""");
        Assert.True(File.Exists(sandbox.ConfigPath(TestData.TorchesFile)));

        await vm.RestoreFileCommand.ExecuteAsync(entry);

        Assert.False(File.Exists(sandbox.ConfigPath(TestData.TorchesFile)));
        Assert.True(File.Exists(sandbox.ConfigPath(TestData.LightsFile))); // other files untouched
        var safety = vm.Sets.Single(s => s.Reason.StartsWith("Before restoring", StringComparison.Ordinal));
        Assert.Contains(safety.Files, f => f.FileName == TestData.TorchesFile && f.Existed); // the deleted file is in the safety backup
        Assert.True(host.Toasts.Has(ToastKind.Success, "Restored"));
    }

    [Fact]
    public async Task RestoreAll_RestoresEveryFile_AndBacksUpTheCurrentStateFirst()
    {
        using var sandbox = new Sandbox(skipFixtures: [TestData.TorchesFile]);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        var first = vm.Sets.Single();
        var lightsOriginal = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        var lootOriginal = File.ReadAllBytes(sandbox.ConfigPath(TestData.LootBeamsFile));
        sandbox.WriteConfig(TestData.LightsFile, """{ "lightIntensity": 1.15 }""");
        sandbox.WriteConfig(TestData.LootBeamsFile, """{ "MinRarity": 9 }""");
        sandbox.WriteConfig(TestData.TorchesFile, """{ "DisableTorchFlickering": true }""");
        var lightsChanged = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        var torchesChanged = File.ReadAllBytes(sandbox.ConfigPath(TestData.TorchesFile));

        await vm.RestoreAllCommand.ExecuteAsync(first);

        Assert.Equal(lightsOriginal, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
        Assert.Equal(lootOriginal, File.ReadAllBytes(sandbox.ConfigPath(TestData.LootBeamsFile)));
        Assert.False(File.Exists(sandbox.ConfigPath(TestData.TorchesFile)));
        var confirm = Assert.Single(host.Dialogs.Confirms);
        Assert.True(confirm.IsDanger);
        Assert.Equal("Restore all", confirm.ConfirmText);
        Assert.Equal(2, vm.Sets.Count);
        var safety = vm.Sets.Single(s => s.Id != first.Id);
        Assert.StartsWith("Before restoring backup", safety.Reason);
        Assert.Equal(lightsChanged, File.ReadAllBytes(Path.Combine(safety.Set.DirectoryPath, "files", TestData.LightsFile)));
        Assert.Equal(torchesChanged, File.ReadAllBytes(Path.Combine(safety.Set.DirectoryPath, "files", TestData.TorchesFile)));
        Assert.True(host.Toasts.Has(ToastKind.Success, "Restored"));

        // The store follows the files, so the rest of the app sees the restored values.
        Assert.True(await Eventually.WaitAsync(() => (double)host.Store.GetEffective(TestData.Registry.Resolve(TestData.Lights("lightIntensity"))!).Value! == 0.8));
    }

    [Fact]
    public async Task RestoreAll_CanBeUndoneFromTheList()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        var first = vm.Sets.Single();
        sandbox.WriteConfig(TestData.LightsFile, """{ "lightIntensity": 1.15 }""");
        var changed = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        await vm.RestoreAllCommand.ExecuteAsync(first);
        var safety = vm.Sets.Single(s => s.Id != first.Id);

        await vm.RestoreAllCommand.ExecuteAsync(safety);

        Assert.Equal(changed, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
    }

    [Fact]
    public async Task Restore_IsDisabledWhileTheGameRuns()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        var first = vm.Sets.Single();
        var file = first.Files[0];

        host.Monitor.SetRunning(true);

        Assert.False(vm.CanRestore);
        Assert.False(vm.RestoreAllCommand.CanExecute(first));
        Assert.False(vm.RestoreFileCommand.CanExecute(file));

        // Even a forced call (the buttons are disabled, but be safe) writes nothing while the game runs.
        sandbox.WriteConfig(TestData.LightsFile, """{ "lightIntensity": 1.15 }""");
        var before = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        await vm.RestoreAllCommand.ExecuteAsync(first);
        Assert.Equal(before, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
        Assert.True(host.Toasts.Has(ToastKind.Warning, "tModLoader is running"));

        host.Monitor.SetRunning(false);
        Assert.True(vm.CanRestore);
        Assert.True(vm.RestoreAllCommand.CanExecute(first));
    }

    [Fact]
    public async Task Delete_AsksFirst_AndKeepsAtLeastOneValidBackup()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.BackupsPageAsync();
        await vm.CreateBackupCommand.ExecuteAsync(null);
        var manual = vm.Sets.Single(s => s.Reason == "Manual backup");
        var first = vm.Sets.Single(s => s.Reason == "First run snapshot");

        host.Dialogs.ConfirmAnswer = _ => false;
        await vm.DeleteCommand.ExecuteAsync(manual);
        Assert.Equal(2, vm.Sets.Count);

        host.Dialogs.ConfirmAnswer = _ => true;
        await vm.DeleteCommand.ExecuteAsync(manual);

        Assert.Equal(first.Id, Assert.Single(vm.Sets).Id);
        Assert.False(Directory.Exists(manual.Set.DirectoryPath));
        Assert.All(host.Dialogs.Confirms, c => Assert.True(c.IsDanger));
        Assert.False(vm.Sets.Single().CanDelete); // now the last valid one: delete is disabled
        Assert.True(host.Toasts.Has(ToastKind.Info, "Backup deleted"));
    }

    [Fact]
    public async Task DamagedBackup_CanBeDeleted_WhileAValidOneRemains()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var first = (await host.Backups.ListAsync()).Single();
        await host.Backups.CreateSetAsync("Good one", BackupKind.Manual, [TestData.LightsFile]);
        File.WriteAllText(Path.Combine(first.DirectoryPath, "files", TestData.LightsFile), "tampered");
        var vm = await host.BackupsPageAsync();
        var damaged = vm.Sets.Single(s => s.Id == first.Id);
        var good = vm.Sets.Single(s => s.Id != first.Id);

        Assert.False(damaged.IsValid);
        Assert.True(damaged.CanDelete);
        Assert.False(good.CanDelete); // the only valid one

        await vm.DeleteCommand.ExecuteAsync(damaged);

        Assert.Equal(good.Id, Assert.Single(vm.Sets).Id);
    }

    [Fact]
    public async Task DamagedBackup_IsListedAsInvalid_CannotBeRestored_AndDoesNotCountAsValid()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var first = (await host.Backups.ListAsync()).Single();
        File.WriteAllText(Path.Combine(first.DirectoryPath, "files", TestData.LightsFile), "tampered");

        var vm = await host.BackupsPageAsync();

        var set = Assert.Single(vm.Sets);
        Assert.False(set.IsValid);
        Assert.Equal("Damaged", set.ValidityText);
        Assert.NotNull(set.InvalidReason);
        await vm.RestoreAllCommand.ExecuteAsync(set);
        Assert.Equal(0, host.Dialogs.TotalDialogs); // not even offered
    }
}
