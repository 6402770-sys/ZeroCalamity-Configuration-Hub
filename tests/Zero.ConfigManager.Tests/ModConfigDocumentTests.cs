using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Tests;

public class ModConfigDocumentTests
{
    private static ModConfigDocument Doc(string json) => ModConfigDocument.Parse("x.json", json);

    [Fact]
    public void MissingFile_IsEmptyObject_NotCorrupt()
    {
        using var t = new TempDir();
        var doc = ModConfigDocument.Load(t.Combine("nope.json"));
        Assert.False(doc.Exists);
        Assert.False(doc.IsCorrupt);
        Assert.Empty(doc.Root);
    }

    [Fact]
    public void RoundTrip_PreservesUnknownPropertiesAndOrder()
    {
        var doc = Doc("""{ "zeta": 1, "UseBloom": true, "unknownMod": { "a": [1,2,3], "b": null }, "alpha": "x" }""");
        var again = Doc(doc.ToJson());
        Assert.Equal(["zeta", "UseBloom", "unknownMod", "alpha"], again.Root.Select(p => p.Key));
        Assert.Equal(3, again.Get("unknownMod.a")!.AsArray().Count);
        Assert.Contains("  \"zeta\": 1", doc.ToJson()); // 2-space indent
    }

    [Fact]
    public void Set_KeepsExistingOrder_AppendsNew()
    {
        var doc = Doc("""{ "a": 1, "b": 2, "c": 3 }""");
        doc.Set("b", JsonValue.Create(20));
        doc.Set("z", JsonValue.Create(true));
        Assert.Equal(["a", "b", "c", "z"], doc.Root.Select(p => p.Key));
        Assert.Equal(20, (int)doc.Get("b")!);
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void Set_NestedPath_CreatesIntermediateObjects()
    {
        var doc = Doc("{}");
        doc.Set("distortConfigs.Available", JsonValue.Create(false));
        Assert.False((bool)doc.Get("distortConfigs.Available")!);
        Assert.IsType<JsonObject>(doc.Get("distortConfigs"));
    }

    [Fact]
    public void Set_ThroughNonObject_Throws_AndShapeConflictIsReported()
    {
        var doc = Doc("""{ "a": 5 }""");
        Assert.Equal("a", doc.FindShapeConflict("a.b"));
        Assert.Throws<InvalidOperationException>(() => doc.Set("a.b", JsonValue.Create(1)));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Set_SameValue_IsNotDirty()
    {
        var doc = Doc("""{ "a": 1.5 }""");
        doc.Set("a", JsonValue.Create(1.5));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Remove_NestedProperty_KeepsSiblings()
    {
        var doc = Doc("""{ "n": { "x": 1, "y": 2 }, "k": 3 }""");
        Assert.True(doc.Remove("n.x"));
        Assert.False(doc.Remove("n.x"));
        Assert.False(doc.Contains("n.x"));
        Assert.Equal(2, (int)doc.Get("n.y")!);
        Assert.Equal(3, (int)doc.Get("k")!);
    }

    [Theory]
    [InlineData(0.35)]
    [InlineData(1.2)]
    [InlineData(0.1)]
    public void Float_IsWrittenWithoutNoise(double value)
    {
        var doc = Doc("{}");
        var setting = Fixtures.Registry().Resolve(Fixtures.Ref("Brightness"))!.Setting;
        doc.Set("Brightness", SettingValueConverter.ToJson(setting, (float)value)); // float-widening noise source
        Assert.Contains(value.ToString(System.Globalization.CultureInfo.InvariantCulture), doc.ToJson());
        Assert.DoesNotContain("99999", doc.ToJson());
        Assert.DoesNotContain("00000", doc.ToJson());
    }

    [Fact]
    public void Float_035_AsDouble_IsWrittenAs035()
    {
        var doc = Doc("{}");
        doc.Set("v", JsonValue.Create(0.35));
        Assert.Contains("\"v\": 0.35", doc.ToJson());
    }

    [Fact]
    public void UntouchedNumbers_KeepOriginalText()
    {
        var doc = Doc("""{ "f": 1.1999999, "i": 3 }""");
        Assert.Contains("1.1999999", doc.ToJson());
    }

    [Fact]
    public void TolerantParse_AcceptsCommentsAndTrailingCommas()
    {
        var doc = Doc("""
            {
              // note
              "a": 1, /* block */
              "b": [1, 2,],
            }
            """);
        Assert.False(doc.IsCorrupt);
        Assert.Equal(1, (int)doc.Get("a")!);
    }

    [Fact]
    public void RelaxedEscaping_DoesNotEscapeNonAscii()
    {
        var doc = Doc("{}");
        doc.Set("s", JsonValue.Create("Zoom \u00e9 <tag> & 'q'"));
        var json = doc.ToJson();
        Assert.Contains("\u00e9", json);
        Assert.Contains("<tag>", json);
    }

    [Theory]
    [InlineData("{ \"a\": ")]
    [InlineData("[1,2]")]
    [InlineData("not json")]
    public void Corrupt_IsFlagged_AndRefusesEdits(string content)
    {
        var doc = Doc(content);
        Assert.True(doc.IsCorrupt);
        Assert.NotNull(doc.ParseError);
        Assert.Throws<InvalidOperationException>(() => doc.Set("a", JsonValue.Create(1)));
        Assert.Throws<InvalidOperationException>(() => doc.Remove("a"));
    }

    [Fact]
    public void Bom_IsTolerated_AndOutputHasNoBom()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("""{ "a": 1 }""")).ToArray();
        var doc = ModConfigDocument.FromBytes("x.json", bytes);
        Assert.False(doc.IsCorrupt);
        Assert.NotEqual(0xEF, doc.ToBytes()[0]);
    }

    [Fact]
    public void EmptyFile_IsEmptyObject()
    {
        var doc = ModConfigDocument.FromBytes("x.json", []);
        Assert.True(doc.Exists);
        Assert.False(doc.IsCorrupt);
    }
}
