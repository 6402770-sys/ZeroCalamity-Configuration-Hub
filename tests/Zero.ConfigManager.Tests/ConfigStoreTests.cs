using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Tests;

public class ConfigStoreTests
{
    private static (ConfigStore Store, TxFixture Fx) Create()
    {
        var fx = new TxFixture();
        return (new ConfigStore(fx.Registry, fx.Environment, NullLogger<ConfigStore>.Instance), fx);
    }

    [Fact]
    public async Task MissingFile_MeansAllDefaults()
    {
        var (store, fx) = Create();
        using var _ = fx;
        await store.LoadAllAsync();
        var e = store.GetEffective(Fixtures.Ref("Brightness"));
        Assert.Equal(ValueSource.Default, e.Source);
        Assert.Equal(0.5, (double)e.Value!);
        Assert.False(e.IsModified);
        Assert.False(store.GetDocument(Fixtures.FancyLightingFile).Exists);
    }

    [Fact]
    public async Task FileValue_WinsAndModifiedIsComputedAgainstDefault()
    {
        var (store, fx) = Create();
        using var _ = fx;
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "Brightness": 1.1999999, "UseBloom": false, "ThreadCount": 4, "extra": 1 }""");
        await store.LoadAllAsync();
        Assert.True(store.IsModified(Fixtures.Ref("Brightness")));
        Assert.False(store.IsModified(Fixtures.Ref("UseBloom"))); // written but equal to default
        Assert.Equal(ValueSource.File, store.GetEffective(Fixtures.Ref("UseBloom")).Source);
        Assert.Equal(4, (long)store.GetEffective(Fixtures.Ref("ThreadCount")).Value!.GetValue<int>());
        Assert.Equal(ValueSource.Default, store.GetEffective(Fixtures.Ref("Mode")).Source);
    }

    [Fact]
    public async Task FloatNoise_DoesNotCountAsModified()
    {
        var (store, fx) = Create();
        using var _ = fx;
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 1.0000001 }""");
        await store.LoadAllAsync();
        Assert.False(store.IsModified(Fixtures.ZoomRef));
    }

    [Fact]
    public async Task UnknownDefault_IsReportedUnknown()
    {
        var (store, fx) = Create();
        using var _ = fx;
        await store.LoadAllAsync();
        var e = store.GetEffective(Fixtures.Ref("Mystery"));
        Assert.True(e.IsUnknown);
        Assert.Null(e.Value);
        Assert.False(e.IsModified);
    }

    [Fact]
    public async Task NestedPaths_AreResolved()
    {
        var (store, fx) = Create();
        using var _ = fx;
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "distortConfigs": { "Available": false } }""");
        await store.LoadAllAsync();
        var e = store.GetEffective(Fixtures.Ref("distortConfigs.Available"));
        Assert.False((bool)e.Value!);
        Assert.True(e.IsModified);
    }

    [Fact]
    public async Task CorruptFile_FallsBackToDefaultsAndIsFlagged()
    {
        var (store, fx) = Create();
        using var _ = fx;
        fx.WriteConfig(Fixtures.FancyLightingFile, "{ broken");
        await store.LoadAllAsync();
        Assert.True(store.GetDocument(Fixtures.FancyLightingFile).IsCorrupt);
        Assert.Equal(ValueSource.Default, store.GetEffective(Fixtures.Ref("Brightness")).Source);
    }

    [Fact]
    public async Task ReloadSingleFile_PicksUpChanges_AndRaisesEvent()
    {
        var (store, fx) = Create();
        using var _ = fx;
        await store.LoadAllAsync();
        string? reloaded = null;
        store.Reloaded += (_, f) => reloaded = f;
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        await store.ReloadFileAsync(Fixtures.ZoomFile);
        Assert.Equal(Fixtures.ZoomFile, reloaded);
        Assert.Equal(2, (double)store.GetEffective(Fixtures.ZoomRef).Value!);
        await Assert.ThrowsAsync<ArgumentException>(() => store.ReloadFileAsync("other.json"));
    }
}
