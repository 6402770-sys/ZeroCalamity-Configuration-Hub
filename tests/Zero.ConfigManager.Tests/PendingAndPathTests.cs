using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Tests;

public class PendingChangeSerializerTests
{
    private static async Task<(ConfigStore Store, TxFixture Fx)> CreateAsync(string? lightingJson = null)
    {
        var fx = new TxFixture();
        if (lightingJson is not null) fx.WriteConfig(Fixtures.FancyLightingFile, lightingJson);
        var store = new ConfigStore(fx.Registry, fx.Environment, NullLogger<ConfigStore>.Instance);
        await store.LoadAllAsync();
        return (store, fx);
    }

    [Fact]
    public void Serialize_WritesTheDocumentedShape()
    {
        var bytes = PendingChangeSerializer.Serialize(
        [
            ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.5)!),
            ConfigChange.Remove(Fixtures.Ref("UseBloom")),
        ]);
        var root = JsonNode.Parse(bytes)!.AsObject();
        Assert.Equal(1, (int)root["version"]!);
        var changes = root["changes"]!.AsArray();
        Assert.Equal(2, changes.Count);
        Assert.Equal("FancyLighting", (string)changes[0]!["mod"]!);
        Assert.Equal("LightingConfig", (string)changes[0]!["config"]!);
        Assert.Equal("Brightness", (string)changes[0]!["key"]!);
        Assert.Equal("set", (string)changes[0]!["kind"]!);
        Assert.Equal(1.5, (double)changes[0]!["value"]!);
        Assert.Equal("remove", (string)changes[1]!["kind"]!);
        Assert.Null(changes[1]!["value"]);
    }

    [Fact]
    public void RoundTrip_KeepsEveryValueKind()
    {
        var input = new[]
        {
            ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.25)!),
            ConfigChange.Set(Fixtures.Ref("ThreadCount"), JsonValue.Create(4)!),
            ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(true)!),
            ConfigChange.Set(Fixtures.Ref("Mode"), JsonValue.Create("B")!),
            ConfigChange.Remove(Fixtures.Ref("Speed")),
        };
        var content = PendingChangeSerializer.Deserialize(PendingChangeSerializer.Serialize(input));
        Assert.True(content.IsUsable);
        Assert.Equal(0, content.Malformed);
        Assert.Equal(input.Length, content.Changes.Count);
        for (var i = 0; i < input.Length; i++)
        {
            Assert.Equal(input[i].Ref, content.Changes[i].Ref);
            Assert.Equal(input[i].Kind, content.Changes[i].Kind);
            Assert.True(SettingValueConverter.JsonEquals(input[i].NewValue, content.Changes[i].NewValue));
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "version": 2, "changes": [] }""")]
    [InlineData("""{ "changes": [] }""")]
    [InlineData("""{ "version": 1 }""")]
    public void Deserialize_UnusableFile_IsReportedNotThrown(string text)
    {
        var content = PendingChangeSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(text));
        Assert.False(content.IsUsable);
        Assert.Empty(content.Changes);
    }

    [Fact]
    public void Deserialize_SkipsMalformedEntriesAndCountsThem()
    {
        const string json = """
        { "version": 1, "changes": [
            { "mod": "FancyLighting", "config": "LightingConfig", "key": "Brightness", "kind": "set", "value": 1.5 },
            { "mod": "FancyLighting", "config": "LightingConfig", "key": "UseBloom", "kind": "set" },
            { "mod": "FancyLighting", "config": "LightingConfig", "key": "Mode", "kind": "explode", "value": "B" },
            { "mod": "FancyLighting", "key": "Mode", "kind": "remove" },
            { "mod": "FancyLighting", "config": "LightingConfig", "key": "Mode", "kind": "set", "value": { "a": 1 } },
            "junk",
            { "mod": "FancyLighting", "config": "LightingConfig", "key": "Speed", "kind": "remove" }
        ] }
        """;
        var content = PendingChangeSerializer.Deserialize(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.True(content.IsUsable);
        Assert.Equal(5, content.Malformed);
        Assert.Equal(["Brightness", "Speed"], content.Changes.Select(c => c.Ref.Key));
    }

    [Fact]
    public async Task Filter_DropsUnknownInvalidAndNoOpEntries()
    {
        var (store, fx) = await CreateAsync("""{ "Brightness": 1.2, "ThreadCount": 4, "Mode": "B" }""");
        using var _ = fx;
        ConfigChange[] input =
        [
            ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.8)!),                 // kept: differs from the file
            ConfigChange.Set(Fixtures.Ref("ThreadCount"), JsonValue.Create(4)!),                  // dropped: equals the file value
            ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(false)!),                 // dropped: equals the default
            ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(true)!),                  // kept (replaces the line above)
            ConfigChange.Set(Fixtures.Ref("Speed"), JsonValue.Create("Medium")!),                 // dropped: not an allowed option
            ConfigChange.Set(Fixtures.Ref("Mystery"), JsonValue.Create(3)!),                      // kept: unknown default, still a real change
            ConfigChange.Set(new SettingRef("Gone", "Cfg", "X"), JsonValue.Create(1)!),           // dropped: not in the registry
            ConfigChange.Set(Fixtures.Ref("Brightness2"), JsonValue.Create(1)!),                  // dropped: not in the registry
            ConfigChange.Remove(Fixtures.Ref("Mode")),                                            // kept: the file holds a non-default value
            ConfigChange.Remove(Fixtures.Ref("distortConfigs.Available")),                      // dropped: the file does not hold it
            ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(99)!),                            // dropped: above the maximum
        ];

        var result = PendingChangeSerializer.Filter(input, fx.Registry, store);

        Assert.Equal(["Brightness", "UseBloom", "Mystery", "Mode"], result.Restored.Select(c => c.Ref.Key));
        Assert.Equal(1.8, (double)result.Restored[0].NewValue!);
        Assert.Equal(ChangeKind.Set, result.Restored[1].Kind);
        Assert.Equal(ChangeKind.Remove, result.Restored[3].Kind);
        Assert.Equal(7, result.Dropped); // 11 inputs, 4 restored (the replaced duplicate counts as dropped)
    }

    [Fact]
    public async Task Filter_RemoveOfExplicitDefault_IsADropBecauseNothingWouldChange()
    {
        var (store, fx) = await CreateAsync("""{ "UseBloom": false }""");
        using var _ = fx;
        var result = PendingChangeSerializer.Filter([ConfigChange.Remove(Fixtures.Ref("UseBloom"))], fx.Registry, store);
        Assert.Empty(result.Restored);
        Assert.Equal(1, result.Dropped);
    }

    [Fact]
    public async Task Filter_RemoveInCorruptFile_IsDropped()
    {
        var (store, fx) = await CreateAsync("{ nope");
        using var _ = fx;
        var result = PendingChangeSerializer.Filter([ConfigChange.Remove(Fixtures.Ref("Brightness"))], fx.Registry, store);
        Assert.Empty(result.Restored);
    }
}

public class PendingChangePersistenceTests
{
    private sealed class Rig : IDisposable
    {
        public TxFixture Fx { get; } = new();
        public PendingChangeSet Pending { get; } = new();
        public ConfigStore Store { get; }
        public PendingChangePersistence Persistence { get; }

        public Rig(string? lightingJson = null, TimeSpan? debounce = null)
        {
            if (lightingJson is not null) Fx.WriteConfig(Fixtures.FancyLightingFile, lightingJson);
            Store = new ConfigStore(Fx.Registry, Fx.Environment, NullLogger<ConfigStore>.Instance);
            Store.LoadAllAsync().GetAwaiter().GetResult();
            Persistence = new PendingChangePersistence(Fx.Paths, Pending, Fx.Registry, Store, NullLogger<PendingChangePersistence>.Instance,
                debounce: debounce ?? TimeSpan.FromMilliseconds(30));
        }

        public string File => Fx.Paths.PendingFile;

        public void Dispose()
        {
            Persistence.Dispose();
            Fx.Dispose();
        }
    }

    private static async Task<bool> WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200; i++)
        {
            if (condition()) return true;
            await Task.Delay(25);
        }
        return condition();
    }

    [Fact]
    public async Task Changes_AreWrittenAfterThePause_AndBurstsCollapse()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        await rig.Persistence.RestoreAsync();
        Assert.False(System.IO.File.Exists(rig.File));

        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.4)!));
        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(true)!));
        Assert.True(await WaitAsync(() => System.IO.File.Exists(rig.File)));

        var content = PendingChangeSerializer.Deserialize(await System.IO.File.ReadAllBytesAsync(rig.File));
        Assert.Equal(["Brightness", "UseBloom"], content.Changes.Select(c => c.Ref.Key));
        Assert.Empty(Directory.GetFiles(rig.Fx.Paths.Root, "*.zcm.tmp"));
    }

    [Fact]
    public async Task EmptySet_DeletesTheFile()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        await rig.Persistence.RestoreAsync();
        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.4)!));
        Assert.True(await WaitAsync(() => System.IO.File.Exists(rig.File)));

        rig.Pending.Clear();
        Assert.True(await WaitAsync(() => !System.IO.File.Exists(rig.File)));
    }

    [Fact]
    public async Task NothingIsWrittenBeforeRestore()
    {
        using var rig = new Rig(debounce: TimeSpan.FromMilliseconds(10));
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        System.IO.File.WriteAllBytes(rig.File, PendingChangeSerializer.Serialize([ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.4)!)]));
        var before = await System.IO.File.ReadAllBytesAsync(rig.File);

        rig.Pending.Clear();
        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(true)!));
        await Task.Delay(150);

        Assert.Equal(before, await System.IO.File.ReadAllBytesAsync(rig.File));
    }

    [Fact]
    public async Task Restore_StagesValidEntries_AndRewritesTheFileWithoutTheStaleOnes()
    {
        using var rig = new Rig("""{ "Brightness": 1.2 }""");
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        System.IO.File.WriteAllBytes(rig.File, PendingChangeSerializer.Serialize(
        [
            ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.8)!),
            ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(false)!),   // equals default: stale
            ConfigChange.Set(new SettingRef("Gone", "Cfg", "X"), JsonValue.Create(1)!),
        ]));

        var restored = await rig.Persistence.RestoreAsync();

        Assert.Equal(1, restored);
        Assert.Equal(1, rig.Pending.Count);
        Assert.True(rig.Pending.TryGet(Fixtures.Ref("Brightness"), out var change));
        Assert.Equal(1.8, (double)change!.NewValue!);
        var rewritten = PendingChangeSerializer.Deserialize(await System.IO.File.ReadAllBytesAsync(rig.File));
        Assert.Equal(["Brightness"], rewritten.Changes.Select(c => c.Ref.Key));
    }

    [Fact]
    public async Task Restore_WhenEverythingIsStale_RemovesTheFile()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        System.IO.File.WriteAllBytes(rig.File, PendingChangeSerializer.Serialize([ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(false)!)]));

        Assert.Equal(0, await rig.Persistence.RestoreAsync());
        Assert.False(System.IO.File.Exists(rig.File));
    }

    [Fact]
    public async Task Restore_CorruptFile_IsIgnoredAndPersistenceStillWorks()
    {
        using var rig = new Rig();
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        System.IO.File.WriteAllText(rig.File, "{ broken");

        Assert.Equal(0, await rig.Persistence.RestoreAsync());
        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.4)!));
        Assert.True(await WaitAsync(() => System.IO.File.Exists(rig.File) && PendingChangeSerializer.Deserialize(System.IO.File.ReadAllBytes(rig.File)).Changes.Count == 1));
    }

    [Fact]
    public async Task Dispose_FlushesAnUnsavedChange()
    {
        var rig = new Rig(debounce: TimeSpan.FromSeconds(30));
        Directory.CreateDirectory(rig.Fx.Paths.Root);
        await rig.Persistence.RestoreAsync();
        rig.Pending.Stage(ConfigChange.Set(Fixtures.Ref("Brightness"), JsonValue.Create(1.4)!));
        var file = rig.File;
        rig.Persistence.Dispose();
        try { Assert.True(System.IO.File.Exists(file)); }
        finally { rig.Dispose(); }
    }
}

public class PathCasingTests
{
    [Fact]
    public void ExistingPath_GetsItsOnDiskCasing_AndAnUpperCaseDriveLetter()
    {
        using var t = new TempDir();
        var real = t.Dir("Program Files (x86)", "Steam", "SteamApps");
        var lower = char.ToLowerInvariant(real[0]) + real[1..].ToLowerInvariant();

        var result = PathCasing.GetOnDiskPath(lower);

        // The temp root itself may contain any casing; the part we created must come back exactly as created.
        Assert.EndsWith(Path.Combine("Program Files (x86)", "Steam", "SteamApps"), result, StringComparison.Ordinal);
        Assert.True(char.IsUpper(result[0]));
        Assert.Equal(real, result, ignoreCase: true);
    }

    [Fact]
    public void MissingPath_IsReturnedUnchanged()
    {
        using var t = new TempDir();
        var missing = t.Combine("nope", "Nothing").ToLowerInvariant();
        Assert.Equal(missing, PathCasing.GetOnDiskPath(missing));
        Assert.Equal("", PathCasing.GetOnDiskPath(""));
        Assert.Equal("bad|path", PathCasing.GetOnDiskPath("bad|path"));
        Assert.Null(PathCasing.GetOnDiskPathOrNull(null));
    }

    [Fact]
    public void FilesAreFixedToo()
    {
        using var t = new TempDir();
        var file = t.Write("Docs/ReadMe.TXT", "x");
        var result = PathCasing.GetOnDiskPath(file.ToLowerInvariant());
        Assert.EndsWith(Path.Combine("Docs", "ReadMe.TXT"), result, StringComparison.Ordinal);
    }

    [Fact]
    public void SteamLocator_ReturnsOnDiskCasing_ForLowercaseRegistryValues()
    {
        using var t = new TempDir();
        var steam = t.Dir("Program Files (x86)", "Steam");
        var registry = new FakeRegistryReader();
        registry.Values[(RegistryRoot.CurrentUser, @"Software\Valve\Steam", "SteamPath")] = steam.ToLowerInvariant().Replace('\\', '/');

        var root = new SteamLocator(registry, NullLogger<SteamLocator>.Instance).FindSteamRoot();

        Assert.NotNull(root);
        Assert.EndsWith(Path.Combine("Program Files (x86)", "Steam"), root, StringComparison.Ordinal);
        Assert.Contains(root!, new SteamLocator(registry, NullLogger<SteamLocator>.Instance).FindLibraries());
    }

    [Fact]
    public void SaveDirResolver_ReturnsOnDiskCasing_ForManualOverride()
    {
        using var t = new TempDir();
        var save = t.Dir("My Games", "Terraria", "tModLoader");
        var resolver = new TmlSaveDirResolver(new FakeUserFolders(), NullLogger<TmlSaveDirResolver>.Instance);

        var found = resolver.Resolve(save.ToLowerInvariant());

        Assert.NotNull(found);
        Assert.True(found!.IsManual);
        Assert.EndsWith(Path.Combine("My Games", "Terraria", "tModLoader"), found.SaveDir, StringComparison.Ordinal);
    }
}

public class RuntimeOverridesTests
{
    [Fact]
    public async Task SaveDirOverride_WinsOverTheSavedSetting_AndIsNotPersisted()
    {
        using var t = new TempDir();
        var forced = t.Dir("forced");
        var saved = t.Dir("saved");
        var settings = new StaticAppSettingsProvider(new AppSettings { ManualSaveDir = saved });
        var env = new TmlEnvironment();
        var registry = Fixtures.Registry();
        var service = new DiscoveryService(
            new SteamLocator(new FakeRegistryReader(), NullLogger<SteamLocator>.Instance),
            new TmlInstallLocator(NullLogger<TmlInstallLocator>.Instance),
            new TmlSaveDirResolver(new FakeUserFolders(), NullLogger<TmlSaveDirResolver>.Instance),
            new InstalledModScanner(NullLogger<InstalledModScanner>.Instance),
            registry, settings, env, NullLogger<DiscoveryService>.Instance,
            new RuntimeOverrides(SaveDir: forced));

        var result = await service.DiscoverAsync();

        Assert.Equal(forced, result.SaveDir, ignoreCase: true);
        Assert.Equal(saved, settings.Current.ManualSaveDir);
        Assert.True(new RuntimeOverrides(DataRoot: "x").IsSandbox);
        Assert.False(RuntimeOverrides.None.IsSandbox);
    }
}
