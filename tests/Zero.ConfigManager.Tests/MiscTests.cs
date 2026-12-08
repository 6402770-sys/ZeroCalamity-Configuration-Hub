using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Tests;

public class AppDataTests
{
    [Fact]
    public void Paths_AreUnderRoot()
    {
        using var t = new TempDir();
        var p = new AppPaths(t.Combine("root"));
        Assert.Equal(t.Combine("root", "Backups"), p.Backups);
        Assert.Equal(t.Combine("root", "Profiles"), p.Profiles);
        Assert.Equal(t.Combine("root", "Logs"), p.Logs);
        Assert.Equal(t.Combine("root", "settings.json"), p.SettingsFile);
        p.EnsureCreated();
        Assert.True(Directory.Exists(p.Backups));
        Assert.EndsWith("ZeroConfigManager", AppPaths.CreateDefault().Root);
    }

    [Fact]
    public async Task Settings_DefaultsRoundTripAndSurviveCorruption()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Combine("root"));
        var store = new AppSettingsStore(paths, NullLogger<AppSettingsStore>.Instance);

        var defaults = await store.LoadAsync();
        Assert.Equal(50, defaults.BackupRetention);
        Assert.True(defaults.ApplyPendingWhenGameCloses);

        await store.SaveAsync(new AppSettings { ManualSaveDir = @"D:\Save", BackupRetention = 7, LastActiveProfileId = "p1", ApplyPendingWhenGameCloses = false });
        Assert.Empty(Directory.GetFiles(paths.Root, "*.zcm.tmp"));
        var reloaded = await new AppSettingsStore(paths, NullLogger<AppSettingsStore>.Instance).LoadAsync();
        Assert.Equal(@"D:\Save", reloaded.ManualSaveDir);
        Assert.Equal(7, reloaded.BackupRetention);
        Assert.False(reloaded.ApplyPendingWhenGameCloses);
        Assert.Equal("p1", reloaded.LastActiveProfileId);

        File.WriteAllText(paths.SettingsFile, "{ corrupt");
        var recovered = await store.LoadAsync();
        Assert.Equal(50, recovered.BackupRetention);
        Assert.Equal(recovered, store.Current);
    }

    [Fact]
    public async Task Settings_UnknownFieldsAndBadRetention_AreTolerated()
    {
        using var t = new TempDir();
        var paths = new AppPaths(t.Combine("root"));
        Directory.CreateDirectory(paths.Root);
        File.WriteAllText(paths.SettingsFile, """{ "backupRetention": -5, "futureField": 1, "manualSaveDir": "  " }""");
        var s = await new AppSettingsStore(paths, NullLogger<AppSettingsStore>.Instance).LoadAsync();
        Assert.Equal(1, s.BackupRetention);
        Assert.Null(s.ManualSaveDir);
    }
}

public class ConfigWatcherTests
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(80);

    [Fact]
    public async Task ExternalWrite_RaisesOnce_AfterDebounce()
    {
        using var t = new TempDir();
        var dir = t.Dir("ModConfigs");
        using var watcher = new ConfigWatcher(NullLogger<ConfigWatcher>.Instance, Debounce);
        var events = new List<string>();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        watcher.ExternalChange += (_, f) => { lock (events) events.Add(f); tcs.TrySetResult(); };
        watcher.Start(dir);

        for (var i = 0; i < 3; i++) File.WriteAllText(Path.Combine(dir, "A_B.json"), $"{{ \"v\": {i} }}");
        File.WriteAllText(Path.Combine(dir, "ignored.txt"), "x");

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(400);
        lock (events) Assert.Equal(["A_B.json"], events);
    }

    [Fact]
    public async Task OwnWrites_AreSuppressedByContentHash()
    {
        using var t = new TempDir();
        var dir = t.Dir("ModConfigs");
        using var watcher = new ConfigWatcher(NullLogger<ConfigWatcher>.Instance, Debounce);
        var events = new List<string>();
        watcher.ExternalChange += (_, f) => { lock (events) events.Add(f); };
        watcher.Start(dir);

        var ours = "{ \"mine\": true }"u8.ToArray();
        watcher.NotifyWritten("Own.json", ours);
        File.WriteAllBytes(Path.Combine(dir, "Own.json"), ours);
        await Task.Delay(600);
        lock (events) Assert.Empty(events);

        // a different write to the same file afterwards is external
        File.WriteAllText(Path.Combine(dir, "Own.json"), "{ \"theirs\": true }");
        for (var i = 0; i < 50 && events.Count == 0; i++) await Task.Delay(100);
        lock (events) Assert.Equal(["Own.json"], events);
    }
}
