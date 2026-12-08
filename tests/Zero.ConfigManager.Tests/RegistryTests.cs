using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Tests;

public class RegistryTests
{
    [Fact]
    public void EmbeddedRegistry_Loads()
    {
        var registry = RegistryLoader.LoadEmbedded();
        Assert.Equal("zero-calamity-coop", registry.ModpackId);
    }

    [Fact]
    public void Fixture_ParsesAndIndexes()
    {
        var r = Fixtures.Registry();
        Assert.Equal(2, r.Mods.Count);
        Assert.NotNull(r.FindMod("FancyLighting"));
        Assert.NotNull(r.FindConfig("FancyLighting", "LightingConfig"));
        Assert.True(r.IsRegistryFileName(Fixtures.ZoomFile));
        Assert.True(r.IsRegistryFileName(Fixtures.ZoomFile.ToLowerInvariant()));
        Assert.True(r.TryResolve(Fixtures.Ref("ThreadCount"), out var rs));
        Assert.Equal(Fixtures.FancyLightingFile, rs.FileName);
        Assert.Equal(SettingType.Int, rs.Setting.Type);
        Assert.Equal(SettingCategory.Advanced, rs.Setting.Category);
        Assert.Contains(SettingCategory.Graphics, rs.Setting.AlsoIn);
        Assert.False(r.TryResolve(new SettingRef("Nope", "X", "Y"), out _));
        Assert.Contains(r.SettingsOfCategory(SettingCategory.Graphics), s => s.Setting.Key == "ThreadCount");
        Assert.Equal(60, (int)r.Resolve(Fixtures.Ref("QualityPreset"))!.Setting.Options[3].Value!);
    }

    private static string Mutate(Func<JsonNode, JsonNode> edit)
    {
        var root = JsonNode.Parse(Fixtures.RegistryJson)!;
        return edit(root).ToJsonString();
    }

    private static RegistryLoadException Fails(string json) => Assert.Throws<RegistryLoadException>(() => RegistryLoader.Parse(json));

    [Fact]
    public void DuplicateMod_IsRejected()
    {
        var json = Mutate(r => { var mods = r["mods"]!.AsArray(); mods.Add(mods[1]!.DeepClone()); return r; });
        Assert.Contains(Fails(json).Errors, e => e.Contains("Duplicate mod"));
    }

    [Fact]
    public void DuplicateKey_IsRejected()
    {
        var json = Mutate(r =>
        {
            var settings = r["mods"]![0]!["configs"]![0]!["settings"]!.AsArray();
            settings.Add(settings[3]!.DeepClone());
            return r;
        });
        Assert.Contains(Fails(json).Errors, e => e.Contains("Duplicate setting"));
    }

    [Fact]
    public void DuplicateConfigFile_IsRejected()
    {
        var json = Mutate(r => { r["mods"]![1]!["configs"]![0]!["fileName"] = Fixtures.FancyOtherFile; return r; });
        Assert.Contains(Fails(json).Errors, e => e.Contains("Duplicate config file"));
    }

    [Fact]
    public void TypeInvalidDefault_IsRejected()
    {
        var json = Mutate(r => { r["mods"]![0]!["configs"]![0]!["settings"]![3]!["default"] = "yes"; return r; });
        Assert.Contains(Fails(json).Errors, e => e.Contains("default") && e.Contains("UseBloom"));
    }

    [Fact]
    public void TypeInvalidOption_IsRejected()
    {
        var json = Mutate(r => { r["mods"]![0]!["configs"]![0]!["settings"]![0]!["options"]![0]!["value"] = "zero"; return r; });
        Assert.Contains(Fails(json).Errors, e => e.Contains("option"));
    }

    [Fact]
    public void NonClientSideScope_IsRejected()
    {
        var json = Mutate(r => { r["mods"]![0]!["configs"]![1]!["scope"] = "ServerSide"; return r; });
        Assert.Contains(Fails(json).Errors, e => e.Contains("ClientSide"));
    }

    [Fact]
    public void PrefixConflictingKeys_AreRejected()
    {
        var json = Mutate(r =>
        {
            var settings = r["mods"]![0]!["configs"]![0]!["settings"]!.AsArray();
            var clone = settings[3]!.DeepClone(); clone["key"] = "distortConfigs";
            settings.Add(clone);
            return r;
        });
        Assert.Contains(Fails(json).Errors, e => e.Contains("conflicts"));
    }

    [Fact]
    public void DefaultOutsideRange_IsAllowedInRegistry()
    {
        // ThreadCount default -1 with min 1 is part of the fixture (as in the real FancyLighting registry).
        Assert.NotNull(Fixtures.Registry());
    }

    [Fact]
    public void InvalidJson_ThrowsLoadException() => Fails("{ not json");
}
