using Xunit;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Profiles;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Tests;

internal sealed class PlanEnv : IDisposable
{
    public const string PresetsJson = """
    [
      { "id": "low", "name": "LOW", "description": "", "hardware": "", "visualSummary": "", "tradeoffs": "",
        "overrides": [
          { "mod": "FancyLighting", "config": "LightingConfig", "key": "QualityPreset", "value": 0 },
          { "mod": "FancyLighting", "config": "LightingConfig", "key": "UseBloom", "value": false },
          { "mod": "BetterZoom", "config": "ZoomConfig", "key": "Zoom", "value": 2.0 } ] },
      { "id": "high", "name": "HIGH", "description": "", "hardware": "", "visualSummary": "", "tradeoffs": "",
        "overrides": [
          { "mod": "FancyLighting", "config": "LightingConfig", "key": "QualityPreset", "value": 60 },
          { "mod": "FancyLighting", "config": "LightingConfig", "key": "UseBloom", "value": true },
          { "mod": "BetterZoom", "config": "ZoomConfig", "key": "Zoom", "value": 1.0 } ] }
    ]
    """;

    public TxFixture Fx { get; } = new();
    public ConfigStore Store { get; }
    public ModAvailability Availability { get; } = new();
    public AppSettingsStore Settings { get; }
    public PresetEngine Presets { get; }
    public ProfileService Profiles { get; }
    public DefaultsService Defaults { get; }
    public ChangePlanner Planner { get; }

    public PlanEnv()
    {
        Store = new ConfigStore(Fx.Registry, Fx.Environment, NullLogger<ConfigStore>.Instance);
        Settings = new AppSettingsStore(Fx.Paths, NullLogger<AppSettingsStore>.Instance);
        var presets = PresetLoader.Parse(PresetsJson, Fx.Registry);
        Presets = new PresetEngine(presets, Store, Availability, Fx.Tx, Settings);
        Profiles = new ProfileService(Fx.Paths, Fx.Registry, Store, Availability, Fx.Tx, Settings, presets);
        Defaults = new DefaultsService(Store, Availability, Fx.Tx);
        Planner = new ChangePlanner(Store, Availability);
    }

    public Task LoadAsync() => Store.LoadAllAsync();

    public void SetMissing(string mod, string? installedVersion = null)
    {
        var mods = Fx.Registry.Mods.Select(m => new ModStatusInfo(m,
            m.InternalName == mod ? ModStatus.Missing : ModStatus.Enabled,
            m.InternalName == mod ? null : installedVersion ?? m.TestedVersion, m.TestedVersion, false, [])).ToList();
        Availability.Update(new DiscoveryResult(null, null, null, [], mods, [], []));
    }

    public void SetVersions(string fancy, string zoom)
    {
        var mods = Fx.Registry.Mods.Select(m => new ModStatusInfo(m, ModStatus.Enabled,
            m.InternalName == "FancyLighting" ? fancy : zoom, m.TestedVersion, false, [])).ToList();
        Availability.Update(new DiscoveryResult(null, null, null, [], mods, [], []));
    }

    public JsonObject ReadJson(string file) => JsonNode.Parse(Fx.ReadText(file)!)!.AsObject();

    public void Dispose() => Fx.Dispose();
}

public class ChangePlannerTests
{
    private static JsonNode N(object v) => JsonValue.Create(v is int i ? (long)i : v)!;

    [Fact]
    public async Task Statuses_unchanged_change_reset()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "QualityPreset": 60, "UseBloom": true }""");
        await env.LoadAsync();

        var plan = env.Planner.Plan([
            (Fixtures.Ref("QualityPreset"), DesiredValue.Set(N(60))),            // same -> unchanged
            (Fixtures.Ref("Brightness"), DesiredValue.Set(N(0.5))),               // default, absent -> unchanged
            (Fixtures.Ref("Mode"), DesiredValue.Set(N("B"))),                     // change
            (Fixtures.Ref("UseBloom"), DesiredValue.ResetToDefault),              // modified -> change (remove)
            (Fixtures.Ref("ThreadCount"), DesiredValue.ResetToDefault),           // absent -> unchanged
        ]);
        var s = plan.Items.ToDictionary(i => i.Ref.Key, i => i.Status);
        Assert.Equal(PlannedChangeStatus.Unchanged, s["QualityPreset"]);
        Assert.Equal(PlannedChangeStatus.Unchanged, s["Brightness"]);
        Assert.Equal(PlannedChangeStatus.Change, s["Mode"]);
        Assert.Equal(PlannedChangeStatus.Change, s["UseBloom"]);
        Assert.Equal(PlannedChangeStatus.Unchanged, s["ThreadCount"]);
        var changes = plan.ToConfigChanges();
        Assert.Equal(2, changes.Count);
        Assert.Contains(changes, c => c.Ref.Key == "UseBloom" && c.Kind == ChangeKind.Remove);
    }

    [Fact]
    public async Task Skips_missing_mod_corrupt_file_and_invalid_value()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, "{ not json");
        await env.LoadAsync();
        env.SetMissing("BetterZoom");

        var plan = env.Planner.Plan([
            (Fixtures.ZoomRef, DesiredValue.Set(N(2.0))),
            (Fixtures.Ref("Mode"), DesiredValue.Set(N("B"))),
            (new SettingRef("FancyLighting", "OtherConfig", "Tint"), DesiredValue.Set(N(5.0))),
        ]);
        Assert.Equal(PlannedChangeStatus.SkippedModMissing, plan.Items[0].Status);
        Assert.Equal(PlannedChangeStatus.SkippedFileCorrupt, plan.Items[1].Status);
        Assert.Equal(PlannedChangeStatus.SkippedInvalidValue, plan.Items[2].Status);
        Assert.NotNull(plan.Items[2].Note);
        Assert.Empty(plan.ToConfigChanges());
    }
}

public class PresetTests
{
    [Fact]
    public void Embedded_presets_load_against_embedded_registry()
    {
        var registry = RegistryLoader.LoadEmbedded();
        var presets = PresetLoader.LoadEmbedded(registry);
        Assert.Equal(5, presets.Count);
        Assert.All(presets, p => Assert.Equal(39, p.Overrides.Count));
    }

    [Fact]
    public void Loader_rejects_unknown_ref_and_invalid_value()
    {
        var reg = Fixtures.Registry();
        Assert.Throws<PresetLoadException>(() => PresetLoader.Parse(
            """[ { "id": "x", "name": "X", "overrides": [ { "mod": "Nope", "config": "C", "key": "K", "value": 1 } ] } ]""", reg));
        Assert.Throws<PresetLoadException>(() => PresetLoader.Parse(
            """[ { "id": "x", "name": "X", "overrides": [ { "mod": "BetterZoom", "config": "ZoomConfig", "key": "Zoom", "value": 99 } ] } ]""", reg));
    }

    [Fact]
    public async Task Preview_lists_only_differing_settings()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "QualityPreset": 0 }""");
        await env.LoadAsync();
        var plan = env.Presets.Preview("low");
        var change = Assert.Single(plan.Changes);
        Assert.Equal("Zoom", change.Ref.Key); // QualityPreset equal, UseBloom default equal
        Assert.Equal(3, plan.Items.Count);
    }

    [Fact]
    public async Task Apply_writes_only_override_keys_preserves_unknown_and_records_active()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "Brightness": 1.5, "Custom": { "x": 1 }, "QualityPreset": 50 }""");
        await env.LoadAsync();

        var r = await env.Presets.ApplyAsync("high");
        Assert.True(r.IsSuccess, r.Result.ToString());

        var json = env.ReadJson(Fixtures.FancyLightingFile);
        Assert.Equal(60, (int)json["QualityPreset"]!);
        Assert.True((bool)json["UseBloom"]!);
        Assert.Equal(1.5, (double)json["Brightness"]!);
        Assert.Equal(1, (int)json["Custom"]!["x"]!);
        Assert.Equal("preset:high", env.Settings.Current.LastActiveProfileId);
        Assert.False(File.Exists(env.Fx.PathOf(Fixtures.FancyOtherFile)));
        Assert.Empty(env.Presets.Preview("high").Changes); // store reloaded
    }

    [Fact]
    public async Task DetectActive_after_apply_custom_after_manual_change_and_ignores_missing_mods()
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        Assert.Null(env.Presets.DetectActive()); // defaults: QualityPreset 50, zoom 1 -> neither

        await env.Presets.ApplyAsync("high");
        Assert.Equal("high", env.Presets.DetectActive());

        var r = await env.Fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.Ref("QualityPreset"), JsonValue.Create(50L))], "manual");
        Assert.True(r.IsSuccess);
        await env.Store.LoadAllAsync();
        Assert.Null(env.Presets.DetectActive());

        // BetterZoom missing: only FancyLighting overrides are compared; QualityPreset=50 matches neither.
        await env.Fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.Ref("QualityPreset"), JsonValue.Create(60L))], "manual");
        await env.Fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(3.0))], "manual");
        await env.Store.LoadAllAsync();
        Assert.Null(env.Presets.DetectActive());
        env.SetMissing("BetterZoom");
        Assert.Equal("high", env.Presets.DetectActive());
    }

    [Fact]
    public async Task DetectActive_prefers_last_active_when_several_match()
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        var same = PresetLoader.Parse("""
        [ { "id": "a", "name": "A", "overrides": [ { "mod": "FancyLighting", "config": "LightingConfig", "key": "UseBloom", "value": false } ] },
          { "id": "b", "name": "B", "overrides": [ { "mod": "FancyLighting", "config": "LightingConfig", "key": "UseBloom", "value": false } ] } ]
        """, env.Fx.Registry);
        var engine = new PresetEngine(same, env.Store, env.Availability, env.Fx.Tx, env.Settings);
        Assert.Equal("a", engine.DetectActive());
        await env.Settings.SaveAsync(env.Settings.Current with { LastActiveProfileId = "preset:b" });
        Assert.Equal("b", engine.DetectActive());
    }
}

public class ProfileTests
{

    [Fact]
    public async Task Create_export_import_round_trip_equals()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "QualityPreset": 60, "Mode": "B", "UseBloom": false, "distortConfigs": { "Available": false } }""");
        await env.LoadAsync();
        env.SetVersions("1.2.11", "1.0.0");

        var created = await env.Profiles.CreateFromCurrentAsync("My Setup", "desc");
        var doc = created.Document!;
        Assert.Equal("zero-config-profile", doc.Format);
        Assert.Equal(1, doc.FormatVersion);
        Assert.Equal(env.Fx.Registry.ModpackId, doc.ModpackId);
        Assert.Equal(3, doc.Coverage.Count);
        var listed = doc.Settings["FancyLighting/LightingConfig"];
        Assert.Equal(3, listed.Count); // UseBloom equals default -> not listed; distortConfigs.Available, QualityPreset, Mode
        Assert.False(listed.ContainsKey("UseBloom"));
        Assert.Equal("1.2.11", doc.ModVersions["FancyLighting"]);
        Assert.Matches(@"^my-setup-[0-9a-f]{8}$", created.Id);

        var dest = env.Fx.Temp.Combine("out", "x.zcprofile.json");
        await env.Profiles.ExportAsync(created.Id, dest);

        var preview = await env.Profiles.ImportPreviewAsync(dest);
        Assert.True(preview.CanImport, string.Join("|", preview.Errors));
        Assert.Empty(preview.Warnings);
        Assert.Empty(preview.Plan.Changes); // already identical to current state
        var imported = await env.Profiles.ImportAsync(preview, apply: false);
        Assert.Equal("My Setup (2)", imported.Saved.Name);

        var a = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(doc with { Name = "" }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }));
        var b = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(imported.Saved.Document! with { Name = "" }, new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase }));
        Assert.True(JsonNode.DeepEquals(a, b));
        Assert.Equal(2, (await env.Profiles.ListAsync()).Count);
    }

    [Theory]
    [InlineData("""{ "format": "other", "formatVersion": 1, "modpackId": "zero-calamity-coop" }""")]
    [InlineData("""{ "format": "zero-config-profile", "formatVersion": 2, "modpackId": "zero-calamity-coop" }""")]
    [InlineData("""{ "format": "zero-config-profile", "formatVersion": 1, "modpackId": "other-pack" }""")]
    [InlineData("this is not json")]
    [InlineData("null")]
    public async Task Import_rejects_bad_files(string content)
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        var path = env.Fx.Temp.Write("in/p.json", content);
        var preview = await env.Profiles.ImportPreviewAsync(path);
        Assert.False(preview.CanImport);
        Assert.NotEmpty(preview.Errors);
        Assert.Empty(preview.Plan.Items);
        Assert.Throws<InvalidOperationException>(() => env.Profiles.ImportAsync(preview, false).GetAwaiter().GetResult());
    }

    [Fact]
    public async Task Import_rejects_oversize_and_missing_file()
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        var big = env.Fx.Temp.Write("in/big.json", new string(' ', 1024 * 1024 + 10));
        Assert.False((await env.Profiles.ImportPreviewAsync(big)).CanImport);
        Assert.False((await env.Profiles.ImportPreviewAsync(env.Fx.Temp.Combine("in", "nope.json"))).CanImport);
    }

    private static string Profile(string settings, string modVersions = "{}", string coverage = "[]") => $$"""
    { "format": "zero-config-profile", "formatVersion": 1, "configSchemaVersion": 1, "modpackId": "zero-calamity-coop",
      "name": "P", "description": "", "type": "official", "createdUtc": "2026-01-01T00:00:00Z", "appVersion": "1.0.0",
      "modVersions": {{modVersions}}, "coverage": {{coverage}}, "settings": {{settings}} }
    """;

    [Fact]
    public async Task Import_warns_on_version_missing_mod_unknown_setting_and_invalid_value()
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        env.SetMissing("BetterZoom", installedVersion: "9.9.9");
        var path = env.Fx.Temp.Write("in/p.json", Profile("""
            { "FancyLighting/LightingConfig": { "Mode": "B", "Bogus": 1, "Brightness": 99 },
              "Ghost/Config": { "A": 1 },
              "BetterZoom/ZoomConfig": { "Zoom": 2 } }
            """, modVersions: """{ "FancyLighting": "0.0.1", "BetterZoom": "1.0.0" }""",
            coverage: """["FancyLighting/LightingConfig","BetterZoom/ZoomConfig"]"""));
        var preview = await env.Profiles.ImportPreviewAsync(path);
        Assert.True(preview.CanImport);
        var w = string.Join("\n", preview.Warnings);
        Assert.Contains("not installed", w);
        Assert.Contains("Bogus", w);
        Assert.Contains("Ghost/Config", w);
        Assert.Contains("Brightness", w);
        Assert.Contains("0.0.1", w);
        // Only the valid Mode change; invalid Brightness is ignored (not reset), Zoom skipped (missing mod).
        Assert.Equal(["Mode"], preview.Plan.Changes.Select(c => c.Ref.Key).ToArray());
        Assert.DoesNotContain(preview.Plan.Items, i => i.Ref.Key == "Brightness");
        // Imported profile is forced to personal and unknown settings are dropped.
        var saved = (await env.Profiles.ImportAsync(preview, apply: false)).Saved;
        Assert.Equal("personal", saved.Document!.Type);
        Assert.False(saved.Document.Settings["FancyLighting/LightingConfig"].ContainsKey("Bogus"));
        Assert.False(saved.Document.Settings.ContainsKey("Ghost/Config"));
    }

    [Fact]
    public async Task Apply_resets_covered_unlisted_keys_and_leaves_uncovered_configs_alone()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "QualityPreset": 60, "Brightness": 1.5, "Unknown": 7 }""");
        env.Fx.WriteConfig(Fixtures.FancyOtherFile, """{ "Tint": 0.25 }""");
        env.Fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 3 }""");
        await env.LoadAsync();

        var path = env.Fx.Temp.Write("in/p.json", Profile("""{ "FancyLighting/LightingConfig": { "Mode": "B" } }""",
            coverage: """["FancyLighting/LightingConfig"]"""));
        var imported = await env.Profiles.ImportAsync(await env.Profiles.ImportPreviewAsync(path), apply: true);
        Assert.True(imported.Applied!.IsSuccess, imported.Applied.Result.ToString());

        var light = env.ReadJson(Fixtures.FancyLightingFile);
        Assert.Equal("B", (string)light["Mode"]!);
        Assert.False(light.ContainsKey("QualityPreset"));
        Assert.False(light.ContainsKey("Brightness"));
        Assert.Equal(7, (int)light["Unknown"]!);
        Assert.Equal(0.25, (double)env.ReadJson(Fixtures.FancyOtherFile)["Tint"]!);  // other config of same mod: uncovered
        Assert.Equal(3, (int)env.ReadJson(Fixtures.ZoomFile)["Zoom"]!);               // other mod: uncovered
        Assert.Equal("profile:" + imported.Saved.Id, env.Settings.Current.LastActiveProfileId);
    }

    [Fact]
    public async Task List_handles_corrupt_files_and_crud_works()
    {
        using var env = new PlanEnv();
        await env.LoadAsync();
        var b = await env.Profiles.CreateFromCurrentAsync("Beta", "");
        await env.Profiles.CreateFromCurrentAsync("alpha", "");
        Directory.CreateDirectory(env.Fx.Paths.Profiles);
        File.WriteAllText(Path.Combine(env.Fx.Paths.Profiles, "broken-deadbeef.zcprofile.json"), "{{{");

        var list = await env.Profiles.ListAsync();
        Assert.Equal(3, list.Count);
        Assert.Contains(list, p => !p.IsValid && p.Error is not null);
        Assert.Equal("alpha", list.First(p => p.IsValid).Name);

        var renamed = await env.Profiles.RenameAsync(b.Id, "Zeta");
        Assert.Equal("Zeta", renamed.Name);
        var dup = await env.Profiles.DuplicateAsync(b.Id);
        Assert.Equal("Zeta (copy)", dup.Name);
        await env.Profiles.DeleteAsync(b.Id);
        Assert.DoesNotContain(await env.Profiles.ListAsync(), p => p.Id == b.Id);
        await Assert.ThrowsAsync<ArgumentException>(() => env.Profiles.DeleteAsync("../evil"));
        Assert.Equal(2, env.Profiles.OfficialProfiles.Count);
    }
}

public class DefaultsServiceTests
{
    [Fact]
    public async Task Reset_setting_config_and_all()
    {
        using var env = new PlanEnv();
        env.Fx.WriteConfig(Fixtures.FancyLightingFile, """{ "QualityPreset": 60, "Brightness": 1.5, "Custom": 1 }""");
        env.Fx.WriteConfig(Fixtures.FancyOtherFile, """{ "Tint": 0.25 }""");
        env.Fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 3 }""");
        await env.LoadAsync();

        Assert.Single(env.Defaults.PlanResetSetting(Fixtures.Ref("Brightness")).Changes);
        Assert.Empty(env.Defaults.PlanResetSetting(Fixtures.Ref("Mode")).Changes);
        Assert.Equal(2, env.Defaults.PlanResetConfig("FancyLighting", "LightingConfig").Changes.Count());

        env.SetMissing("BetterZoom");
        var all = env.Defaults.PlanResetAll();
        Assert.Equal(3, all.Changes.Count()); // QualityPreset, Brightness, Tint; zoom skipped (mod missing)
        var r = await env.Defaults.ApplyAsync(all, "Reset all");
        Assert.True(r.IsSuccess, r.ToString());

        var light = env.ReadJson(Fixtures.FancyLightingFile);
        Assert.False(light.ContainsKey("QualityPreset"));
        Assert.Equal(1, (int)light["Custom"]!);
        Assert.False(env.ReadJson(Fixtures.FancyOtherFile).ContainsKey("Tint"));
        Assert.Equal(3, (int)env.ReadJson(Fixtures.ZoomFile)["Zoom"]!);
        Assert.Empty(env.Defaults.PlanResetAll().Changes);
    }
}
