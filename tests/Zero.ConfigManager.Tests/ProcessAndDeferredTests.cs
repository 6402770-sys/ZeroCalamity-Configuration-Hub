using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

public class ProcessMonitorTests
{
    private const string Install = @"C:\Steam\steamapps\common\tModLoader";

    private static bool Detect(ProcessInfo p) => GameProcessDetector.IsGameProcess(p, Install);

    [Fact]
    public void MainModuleUnderInstallDir_IsGame()
    {
        Assert.True(Detect(new("dotnet", Install + @"\dotnet\dotnet.exe", "")));
        Assert.True(Detect(new("dotnet", Install.ToUpperInvariant() + @"\dotnet\dotnet.exe", null)));
    }

    [Fact]
    public void SiblingFolderWithSamePrefix_IsNotGame()
        => Assert.False(Detect(new("tool", Install + @"-other\x.exe", null)));

    [Fact]
    public void ProcessNamedTModLoader_IsGame()
    {
        Assert.True(Detect(new("tModLoader", null, null)));
        Assert.True(Detect(new("tModLoader.exe", null, null)));
        Assert.True(Detect(new("TMODLOADER", null, "")));
    }

    [Theory]
    [InlineData("dotnet", "tModLoader v2025.08", true)]
    [InlineData("dotnet.exe", "Terraria: Calamity", true)]
    [InlineData("dotnet", "Visual Studio", false)]
    [InlineData("dotnet", "", false)]
    [InlineData("chrome", "tModLoader wiki", false)]
    public void DotnetWithGameWindowTitle(string name, string title, bool expected)
        => Assert.Equal(expected, Detect(new(name, @"C:\Program Files\dotnet\dotnet.exe", title)));

    [Fact]
    public void UnknownInstallDir_StillDetectsByNameAndTitle()
    {
        Assert.True(GameProcessDetector.IsGameProcess(new("tModLoader", null, null), null));
        Assert.False(GameProcessDetector.IsGameProcess(new("dotnet", @"C:\x\dotnet.exe", null), null));
    }

    [Fact]
    public void Monitor_RaisesStateChangedOnTransitionsOnly()
    {
        var probe = new FakeProbe();
        var env = new TmlEnvironment();
        env.Set(Install, null, null);
        var monitor = new GameProcessMonitor(probe, env, NullLogger<GameProcessMonitor>.Instance);
        var events = new List<bool>();
        monitor.StateChanged += (_, running) => events.Add(running);

        monitor.RefreshNow();
        Assert.False(monitor.IsGameRunning);
        probe.Processes.Add(new("dotnet", Install + @"\dotnet\dotnet.exe", ""));
        monitor.RefreshNow();
        monitor.RefreshNow();
        Assert.True(monitor.IsGameRunning);
        probe.Processes.Clear();
        monitor.RefreshNow();

        Assert.Equal([true, false], events);
    }

    [Fact]
    public async Task Monitor_PollingLoop_StartsAndStops()
    {
        var probe = new FakeProbe();
        var monitor = new GameProcessMonitor(probe, new TmlEnvironment(), NullLogger<GameProcessMonitor>.Instance, TimeSpan.FromMilliseconds(20));
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.StateChanged += (_, r) => tcs.TrySetResult(r);
        monitor.Start();
        probe.Processes.Add(new("tModLoader", null, null));
        Assert.True(await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        monitor.Stop();
        monitor.Dispose();
    }

    [Fact]
    public void ProbeFailure_KeepsPreviousState()
    {
        var probe = new ThrowingProbe();
        var monitor = new GameProcessMonitor(probe, new TmlEnvironment(), NullLogger<GameProcessMonitor>.Instance);
        monitor.RefreshNow(); // must not throw
        Assert.False(monitor.IsGameRunning);
    }

    private sealed class ThrowingProbe : IProcessProbe
    {
        public IReadOnlyList<ProcessInfo> Snapshot() => throw new InvalidOperationException("nope");
    }
}

public class DeferredApplyTests
{
    private static ConfigChange Change(bool v) => ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(v));

    private static async Task<ConfigTransactionResult> NextResult(Action trigger, DeferredApplyCoordinator c)
    {
        var tcs = new TaskCompletionSource<ConfigTransactionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        c.DeferredApplyCompleted += (_, r) => tcs.TrySetResult(r);
        trigger();
        return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task GameStops_PendingChangesAreApplied_AndCleared()
    {
        using var fx = new TxFixture();
        var pending = new PendingChangeSet();
        pending.Stage(Change(true));
        using var coordinator = new DeferredApplyCoordinator(fx.Monitor, pending, fx.Tx, fx.Settings, NullLogger<DeferredApplyCoordinator>.Instance);

        fx.Monitor.Raise(true);                       // starting must not apply
        Assert.Equal(1, pending.Count);
        var result = await NextResult(() => fx.Monitor.Raise(false), coordinator);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, pending.Count);
        Assert.Contains("\"UseBloom\": true", fx.ReadText(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task SettingOff_DoesNothing()
    {
        using var fx = new TxFixture();
        fx.Settings.Current = new AppSettings { ApplyPendingWhenGameCloses = false };
        var pending = new PendingChangeSet();
        pending.Stage(Change(true));
        using var coordinator = new DeferredApplyCoordinator(fx.Monitor, pending, fx.Tx, fx.Settings, NullLogger<DeferredApplyCoordinator>.Instance);
        var called = false;
        coordinator.DeferredApplyCompleted += (_, _) => called = true;

        fx.Monitor.Raise(false);
        Assert.Null(await coordinator.TryApplyAsync());
        Assert.False(called);
        Assert.Equal(1, pending.Count);
        Assert.Null(fx.ReadBytes(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task FailedApply_KeepsChangesStaged()
    {
        using var fx = new TxFixture();
        var pending = new PendingChangeSet();
        pending.Stage(Change(true));
        using var coordinator = new DeferredApplyCoordinator(fx.Monitor, pending, fx.Tx, fx.Settings, NullLogger<DeferredApplyCoordinator>.Instance);

        fx.Monitor.IsGameRunning = true; // transaction sees the game running again
        var result = await coordinator.TryApplyAsync();

        Assert.Equal(TransactionStatus.BlockedGameRunning, result!.Status);
        Assert.Equal(1, pending.Count);
    }

    [Fact]
    public async Task NoPendingChanges_NoApply()
    {
        using var fx = new TxFixture();
        using var coordinator = new DeferredApplyCoordinator(fx.Monitor, new PendingChangeSet(), fx.Tx, fx.Settings, NullLogger<DeferredApplyCoordinator>.Instance);
        Assert.Null(await coordinator.TryApplyAsync());
    }
}

public class PendingChangeSetTests
{
    [Fact]
    public void Stage_ReplacesSameRef_UnstageAndClear_RaiseChanged()
    {
        var set = new PendingChangeSet();
        var raised = 0;
        set.Changed += (_, _) => raised++;
        var r = Fixtures.Ref("UseBloom");
        set.Stage(ConfigChange.Set(r, JsonValue.Create(true)));
        set.Stage(ConfigChange.Set(r, JsonValue.Create(false)));
        set.Stage(ConfigChange.Remove(Fixtures.Ref("Brightness")));

        Assert.Equal(2, set.Count);
        Assert.True(set.TryGet(r, out var c));
        Assert.False((bool)c!.NewValue!);
        Assert.Equal([r, Fixtures.Ref("Brightness")], set.Select(x => x.Ref));
        Assert.True(set.Unstage(r));
        Assert.False(set.Unstage(r));
        set.Clear();
        Assert.Equal(0, set.Count);
        Assert.Equal(5, raised);
    }
}
