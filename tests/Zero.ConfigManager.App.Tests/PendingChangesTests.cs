using System.Text.Json.Nodes;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Tests;

public class PendingChangesTests
{
    private static SettingItemViewModel Item(CategoryPageViewModel page, string mod, string key)
        => page.Rows.OfType<SectionRowViewModel>().Single(s => s.Mod.InternalName == mod).Items.Single(i => i.Ref.Key == key);

    /// <summary>Stages three edits through the real setting view models: two sets and one reset.</summary>
    private static void StageThreeEdits(AppTestHost host)
    {
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        Item(page, "Lights", "lightIntensity").NumberValue = 1.1;
        Item(page, "Lights", "UseBloom").BoolValue = true;
        Item(page, "LootBeams", "MinRarity").ResetCommand.Execute(null);
        Assert.Equal(3, host.Pending.Count);
    }

    private static string PendingFile(Sandbox sandbox) => Path.Combine(sandbox.DataRoot, "pending.json");

    [Fact]
    public async Task StagedEdits_AreWrittenToPendingJson_InTheDocumentedFormat()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);

        StageThreeEdits(host);
        Assert.True(await Eventually.WaitAsync(() => File.Exists(PendingFile(sandbox))));

        Assert.True(await Eventually.WaitAsync(() =>
        {
            try { return ((JsonArray)JsonNode.Parse(File.ReadAllText(PendingFile(sandbox)))!["changes"]!).Count == 3; }
            catch (IOException) { return false; }
        }));
        var root = JsonNode.Parse(File.ReadAllText(PendingFile(sandbox)))!;
        Assert.Equal(1, (int)root["version"]!);
        var changes = root["changes"]!.AsArray();
        var reset = changes.Single(c => (string)c!["key"]! == "MinRarity")!;
        Assert.Equal("LootBeams", (string)reset["mod"]!);
        Assert.Equal("LootBeamConfig", (string)reset["config"]!);
        Assert.Equal("remove", (string)reset["kind"]!);
        var set = changes.Single(c => (string)c!["key"]! == "lightIntensity")!;
        Assert.Equal("set", (string)set["kind"]!);
        Assert.Equal(1.1, (double)set["value"]!);
        Assert.Empty(Directory.GetFiles(sandbox.DataRoot, "*.zcm.tmp"));
    }

    [Fact]
    public async Task RestartingTheApp_RestoresThePendingChanges_AndTellsTheUser()
    {
        using var sandbox = new Sandbox();
        await using (var first = await AppTestHost.StartAsync(sandbox))
        {
            StageThreeEdits(first);
            await first.Persistence.FlushAsync();
        } // the app closes

        await using var second = await AppTestHost.StartAsync(sandbox);

        Assert.Equal(3, second.Pending.Count);
        Assert.Equal(3, second.State.PendingCount);
        Assert.True(second.Pending.TryGet(TestData.Lights("lightIntensity"), out var intensity));
        Assert.Equal(1.1, (double)intensity!.NewValue!);
        Assert.True(second.Pending.TryGet(TestData.LootBeams("MinRarity"), out var reset));
        Assert.Equal(ChangeKind.Remove, reset!.Kind);
        Assert.True(second.Toasts.Has(ToastKind.Info, "Restored 3 pending changes"), second.Toasts.Dump());
        Assert.Equal("3 pending changes", second.Get<PendingBarViewModel>().CountText);

        // The new view models show the restored edits as pending.
        var page = second.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        Assert.True(Item(page, "Lights", "lightIntensity").IsPending);
        Assert.Equal(1.1, Item(page, "Lights", "lightIntensity").NumberValue);
        Assert.True(Item(page, "LootBeams", "MinRarity").IsPending);
        // Nothing was written to the game configs by restoring.
        Assert.Equal(0.8, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
    }

    [Fact]
    public async Task Restore_DropsEntriesThatAreStale_AndOnlyReportsTheRestoredOnes()
    {
        using var sandbox = new Sandbox();
        File.WriteAllBytes(PendingFile(sandbox), PendingChangeSerializer.Serialize(
        [
            ConfigChange.Set(TestData.Lights("lightIntensity"), JsonValue.Create(1.1)!),     // valid
            ConfigChange.Set(TestData.Lights("UseBloom"), JsonValue.Create(false)!),          // equals the current value
            ConfigChange.Set(TestData.Lights("shadowIntensity"), JsonValue.Create(99.0)!),    // fails validation (max 1.5)
            ConfigChange.Set(new SettingRef("RemovedMod", "Cfg", "Key"), JsonValue.Create(1)!), // no longer in the registry
            ConfigChange.Remove(TestData.Lights("BloomCounts")),                              // file holds the default: nothing to remove
            ConfigChange.Remove(TestData.LootBeams("BeamScale")),                             // valid reset
        ]));
        await using var host = await AppTestHost.StartAsync(sandbox);

        Assert.Equal(2, host.Pending.Count);
        Assert.True(host.Pending.Contains(TestData.Lights("lightIntensity")));
        Assert.True(host.Pending.Contains(TestData.LootBeams("BeamScale")));
        Assert.True(host.Toasts.Has(ToastKind.Info, "Restored 2 pending changes"), host.Toasts.Dump());
        await host.Persistence.FlushAsync();
        Assert.Equal(2, ((JsonArray)JsonNode.Parse(File.ReadAllText(PendingFile(sandbox)))!["changes"]!).Count);
    }

    [Fact]
    public async Task Restore_WhenNothingIsLeft_ShowsNoToast_AndRemovesTheFile()
    {
        using var sandbox = new Sandbox();
        File.WriteAllBytes(PendingFile(sandbox), PendingChangeSerializer.Serialize(
            [ConfigChange.Set(TestData.Lights("UseBloom"), JsonValue.Create(false)!)]));

        await using var host = await AppTestHost.StartAsync(sandbox);

        Assert.Equal(0, host.Pending.Count);
        Assert.DoesNotContain(host.Toasts.Toasts, t => t.Message.Contains("Restored", StringComparison.Ordinal));
        Assert.False(File.Exists(PendingFile(sandbox)));
    }

    [Fact]
    public async Task Restore_WithACorruptFile_StartsCleanly()
    {
        using var sandbox = new Sandbox();
        File.WriteAllText(PendingFile(sandbox), "{ this is not json");

        await using var host = await AppTestHost.StartAsync(sandbox);

        Assert.Equal(0, host.Pending.Count);
        Assert.False(host.State.IsLoading);
        Assert.DoesNotContain(host.Toasts.Toasts, t => t.Kind == ToastKind.Error);
    }

    [Fact]
    public async Task DiscardingOrApplying_EmptiesTheFile()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var bar = host.Get<PendingBarViewModel>();
        StageThreeEdits(host);
        await host.Persistence.FlushAsync();
        Assert.True(File.Exists(PendingFile(sandbox)));

        bar.DiscardCommand.Execute(null);

        Assert.True(await Eventually.WaitAsync(() => !File.Exists(PendingFile(sandbox))));
        Assert.Equal(0, host.State.PendingCount);

        StageThreeEdits(host);
        Assert.True(bar.CanApply);
        await bar.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(0, host.Pending.Count);
        Assert.Equal(1.1, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        Assert.True(host.Toasts.Has(ToastKind.Success, "Applied 3 changes"), host.Toasts.Dump());
        Assert.True(await Eventually.WaitAsync(() => !File.Exists(PendingFile(sandbox))));
    }

    [Fact]
    public async Task GameRunning_DisablesApply_AndTheChangesAreAppliedWhenTheGameStops()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var bar = host.Get<PendingBarViewModel>();
        StageThreeEdits(host);
        var backups = (await host.Backups.ListAsync()).Count;
        Assert.True(bar.CanApply);

        host.Monitor.SetRunning(true);

        Assert.True(host.State.IsGameRunning);
        Assert.False(bar.CanApply);
        Assert.False(bar.ApplyCommand.CanExecute(null));
        var blocked = await host.Transaction.ApplyAsync(host.Pending.Snapshot(), "forced");
        Assert.Equal(TransactionStatus.BlockedGameRunning, blocked.Status);
        Assert.Equal(3, host.Pending.Count); // still staged
        Assert.Equal(0.8, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);

        host.Monitor.SetRunning(false);

        Assert.True(await Eventually.WaitAsync(() => host.Pending.Count == 0), "The pending changes were not applied after the game closed.");
        Assert.Equal(1.1, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        Assert.True((bool)sandbox.ReadConfig(TestData.LightsFile)["UseBloom"]!);
        Assert.False(sandbox.ReadConfig(TestData.LootBeamsFile).ContainsKey("MinRarity"));
        Assert.True(await Eventually.WaitAsync(() => host.Toasts.Has(ToastKind.Success, "after tModLoader closed")), host.Toasts.Dump());
        Assert.Equal(backups + 1, (await host.Backups.ListAsync()).Count);
        Assert.True(await Eventually.WaitAsync(() => !File.Exists(PendingFile(sandbox))));
        Assert.False(host.State.IsGameRunning);
    }

    [Fact]
    public async Task GameStopping_WithTheOptionOff_KeepsTheChangesPending_AndApplyBecomesAvailable()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        await host.Settings.SaveAsync(host.Settings.Current with { ApplyPendingWhenGameCloses = false });
        var bar = host.Get<PendingBarViewModel>();
        StageThreeEdits(host);

        host.Monitor.SetRunning(true);
        host.Monitor.SetRunning(false);
        await Task.Delay(150);

        Assert.Equal(3, host.Pending.Count);
        Assert.Equal(0.8, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        Assert.True(bar.CanApply);
    }

    [Fact]
    public async Task ChangesPendingAcrossAGameSession_SurviveARestartWhileTheGameIsStillRunning()
    {
        using var sandbox = new Sandbox();
        await using (var first = await AppTestHost.StartAsync(sandbox))
        {
            StageThreeEdits(first);
            first.Monitor.SetRunning(true);
            await first.Persistence.FlushAsync();
        }

        await using var second = await AppTestHost.StartAsync(sandbox);
        second.Monitor.SetRunning(true);

        Assert.Equal(3, second.Pending.Count);
        Assert.False(second.Get<PendingBarViewModel>().CanApply);
        second.Monitor.SetRunning(false);
        Assert.True(await Eventually.WaitAsync(() => second.Pending.Count == 0));
        Assert.Equal(1.1, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
    }
}
