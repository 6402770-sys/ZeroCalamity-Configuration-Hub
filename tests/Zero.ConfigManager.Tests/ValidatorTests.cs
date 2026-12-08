using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Tests;

public class ValidatorTests
{
    private static readonly CompatibilityRegistry Registry = Fixtures.Registry();
    private static readonly SettingValidator Validator = new(Registry);

    private static bool Ok(string key, JsonNode? value, ModConfigDocument? doc = null)
        => Validator.ValidateChange(ConfigChange.Set(Fixtures.Ref(key), value!), doc).IsValid;

    [Fact]
    public void Type_Mismatch_IsRejected()
    {
        Assert.False(Ok("UseBloom", JsonValue.Create(1)));
        Assert.False(Ok("ThreadCount", JsonValue.Create("4")));
        Assert.False(Ok("ThreadCount", JsonValue.Create(2.5)));
        Assert.False(Ok("Brightness", JsonValue.Create("1")));
        Assert.False(Ok("Mode", JsonValue.Create(1)));
        Assert.True(Ok("UseBloom", JsonValue.Create(true)));
        Assert.True(Ok("ThreadCount", JsonValue.Create(4)));
    }

    [Fact]
    public void Range_IsEnforced_ButDefaultAlwaysAllowed()
    {
        Assert.False(Ok("ThreadCount", JsonValue.Create(0)));
        Assert.False(Ok("ThreadCount", JsonValue.Create(17)));
        Assert.True(Ok("ThreadCount", JsonValue.Create(16)));
        Assert.True(Ok("ThreadCount", JsonValue.Create(-1))); // default -1 is below min 1
        Assert.False(Ok("Brightness", JsonValue.Create(2.01)));
        Assert.True(Ok("Brightness", JsonValue.Create(0)));
    }

    [Fact]
    public void NonFiniteNumbers_AreRejected()
    {
        Assert.False(Ok("Brightness", JsonValue.Create(double.NaN)));
        Assert.False(Ok("Brightness", JsonValue.Create(double.PositiveInfinity)));
    }

    [Fact]
    public void IntEnum_AcceptsOnlyListedIntegers()
    {
        Assert.True(Ok("QualityPreset", JsonValue.Create(60)));
        Assert.False(Ok("QualityPreset", JsonValue.Create(61)));
        Assert.False(Ok("QualityPreset", JsonValue.Create("Ultra")));
    }

    [Fact]
    public void StringEnum_AcceptsOnlyListedStrings()
    {
        Assert.True(Ok("Speed", JsonValue.Create("Slow")));
        Assert.False(Ok("Speed", JsonValue.Create("Medium")));
        Assert.False(Ok("Speed", JsonValue.Create(1)));
    }

    [Fact]
    public void OptionStrings_AreEnforced()
    {
        Assert.True(Ok("Mode", JsonValue.Create("B")));
        Assert.False(Ok("Mode", JsonValue.Create("C")));
    }

    [Fact]
    public void NullValue_IsRejectedForSet() => Assert.False(Ok("UseBloom", null));

    [Fact]
    public void UnknownSetting_IsRejected()
    {
        var r = Validator.ValidateChange(ConfigChange.Set(new SettingRef("FancyLighting", "LightingConfig", "Nope"), JsonValue.Create(1)));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void Remove_IsAlwaysValidForKnownSettings()
        => Assert.True(Validator.ValidateChange(ConfigChange.Remove(Fixtures.Ref("ThreadCount"))).IsValid);

    [Fact]
    public void PathShapeConflict_IsRejected()
    {
        var doc = ModConfigDocument.Parse(Fixtures.FancyLightingFile, """{ "distortConfigs": 5 }""");
        Assert.False(Ok("distortConfigs.Available", JsonValue.Create(false), doc));
        var ok = ModConfigDocument.Parse(Fixtures.FancyLightingFile, """{ "distortConfigs": { "x": 1 } }""");
        Assert.True(Ok("distortConfigs.Available", JsonValue.Create(false), ok));
    }

    [Fact]
    public void CorruptDocument_IsRejected()
    {
        var doc = ModConfigDocument.Parse(Fixtures.FancyLightingFile, "{ broken");
        Assert.False(Ok("UseBloom", JsonValue.Create(true), doc));
        Assert.False(Validator.ValidateChange(ConfigChange.Remove(Fixtures.Ref("UseBloom")), doc).IsValid);
    }

    [Fact]
    public void FloatEquality_ToleratesFloatNoise()
    {
        var s = Registry.Resolve(Fixtures.Ref("Brightness"))!.Setting;
        Assert.True(SettingValueConverter.ValuesEqual(s, JsonValue.Create(0.5), JsonValue.Create(0.50000001)));
        Assert.False(SettingValueConverter.ValuesEqual(s, JsonValue.Create(0.5), JsonValue.Create(0.6)));
    }

    [Fact]
    public void Converter_RoundTripsTypes()
    {
        var bloom = Registry.Resolve(Fixtures.Ref("UseBloom"))!.Setting;
        var speed = Registry.Resolve(Fixtures.Ref("Speed"))!.Setting;
        var preset = Registry.Resolve(Fixtures.Ref("QualityPreset"))!.Setting;
        Assert.True(SettingValueConverter.TryFromJson(bloom, SettingValueConverter.ToJson(bloom, true), out var b) && (bool)b!);
        Assert.True(SettingValueConverter.TryFromJson(speed, SettingValueConverter.ToJson(speed, "Slow"), out var sp) && (string)sp! == "Slow");
        Assert.True(SettingValueConverter.TryFromJson(preset, SettingValueConverter.ToJson(preset, 60), out var p) && (long)p! == 60);
        Assert.Throws<ArgumentException>(() => SettingValueConverter.ToJson(preset, "Ultra"));
    }
}
