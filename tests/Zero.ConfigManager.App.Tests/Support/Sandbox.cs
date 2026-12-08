using System.Text;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.ServerConfig;

namespace Zero.ConfigManager.App.Tests.Support;

/// <summary>The embedded registry and presets, loaded once (they are immutable).</summary>
public static class TestData
{
    public static CompatibilityRegistry Registry { get; } = RegistryLoader.LoadEmbedded();

    public static IReadOnlyList<PerformancePreset> Presets { get; } = PresetLoader.LoadEmbedded(Registry);

    public const string LightsFile = "Lights_LightsConfig.json";
    public const string LootBeamsFile = "LootBeams_LootBeamConfig.json";
    public const string TorchesFile = "ImprovedTorches_ImprovedTorchesConfigClient.json";
    public const string ImproveServerFile = "ImproveGame_ImproveConfigs.json";
    public const string OriginalImproveConfigs = """
        { "SuperVault": true, "SuperVoidVault": true, "SmartVoidVault": true, "GrabDistance": 5, "ExtraToolSpeed": 0.5,
          "ModifyPlayerPlaceSpeed": true, "NoConsume_SummonItem": true, "BedTimeRate": 80, "TownNPCGetTFIntoHouse": true,
          "TownNPCSpawnSpeed": 12, "NPCCoinDropRate": 8, "ModifyNPCHappiness": true, "SlimeExDrop": true, "LavalessLavaSlime": true,
          "TravellingMerchantStay": true, "AlchemyGrassGrowsFaster": true, "AlchemyGrassAlwaysBlooms": true, "PumpkinGrowsFaster": true,
          "LifeFruitGrowsFaster": true, "LifeFruitLimit": 30, "StaffOfRegenerationAutomaticPlanting": true, "BombsNotDamage": 1,
          "DisableNonPlayerBombsExplosions": 1, "ShakeTreeFruit": true, "GemTreeAlwaysDropGem": true, "MostTreeMin": 22, "MostTreeMax": 36,
          "PalmTreeMin": 22, "PalmTreeMax": 36, "GemTreeMin": 20, "GemTreeMax": 30, "BedOnlyOne": true }
        """;
    public const string BlendingFile = "BetterBlending_BetterBlendingConfig.json";

    public static SettingRef Lights(string key) => new("Lights", "LightsConfig", key);

    public static SettingRef LootBeams(string key) => new("LootBeams", "LootBeamConfig", key);

    public static SettingRef Torches(string key) => new("ImprovedTorches", "ImprovedTorchesConfigClient", key);
}

/// <summary>
/// A throw-away folder tree: <c>data</c> (app data root), <c>save</c> (a fake tModLoader save folder with the fixture ModConfigs and
/// Mods\enabled.json), <c>docs</c> (empty, stands in for Documents) and <c>out</c> (exports). Nothing here touches the real game or app data.
/// </summary>
public sealed class Sandbox : IDisposable
{
    public Sandbox(IEnumerable<string>? missingMods = null, IEnumerable<string>? skipFixtures = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "zcm-apptests-" + Guid.NewGuid().ToString("N")[..12]);
        DataRoot = Path.Combine(Root, "data");
        SaveDir = Path.Combine(Root, "save");
        Documents = Path.Combine(Root, "docs");
        Out = Path.Combine(Root, "out");
        foreach (var d in new[] { DataRoot, ModConfigs, Documents, Out, Path.Combine(SaveDir, "Mods") }) Directory.CreateDirectory(d);

        var skip = new HashSet<string>(skipFixtures ?? [], StringComparer.OrdinalIgnoreCase);
        var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ModConfigs");
        foreach (var file in Directory.GetFiles(fixtures, "*.json"))
            if (!skip.Contains(Path.GetFileName(file)))
                File.Copy(file, Path.Combine(ModConfigs, Path.GetFileName(file)));

        WriteEnabledMods(missingMods ?? ["BetterBlending"]);
    }

    public string Root { get; }
    public string DataRoot { get; }
    public string SaveDir { get; }
    public string Documents { get; }
    public string Out { get; }
    public string ModConfigs => Path.Combine(SaveDir, "ModConfigs");
    public string Profiles => Path.Combine(DataRoot, "Profiles");
    public string Backups => Path.Combine(DataRoot, "Backups");

    /// <summary>Every registry mod is enabled except <paramref name="missingMods"/> (those have no .tmod either, so they count as not installed).</summary>
    public void WriteEnabledMods(IEnumerable<string> missingMods)
    {
        var missing = new HashSet<string>(missingMods, StringComparer.Ordinal);
        var array = new JsonArray();
        foreach (var mod in TestData.Registry.Mods)
            if (!missing.Contains(mod.InternalName)) array.Add(mod.InternalName);
        File.WriteAllText(Path.Combine(SaveDir, "Mods", "enabled.json"), array.ToJsonString(), new UTF8Encoding(false));
    }

    /// <summary>
    /// Also enables every mod that owns a managed server config (so the Server page does not skip them as not installed).
    /// Call before the host starts, and again only with a different <paramref name="missingMods"/> set.
    /// </summary>
    public void EnableServerMods(IEnumerable<string>? missingMods = null)
    {
        var missing = new HashSet<string>(missingMods ?? [], StringComparer.Ordinal);
        var path = Path.Combine(SaveDir, "Mods", "enabled.json");
        var array = (JsonArray)JsonNode.Parse(File.ReadAllText(path))!;
        for (var i = array.Count - 1; i >= 0; i--)
            if (missing.Contains(array[i]!.GetValue<string>())) array.RemoveAt(i);
        var present = array.Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        foreach (var mod in ServerConfigDefinition.LoadEmbedded().ManagedMods)
            if (!missing.Contains(mod) && present.Add(mod)) array.Add(mod);
        File.WriteAllText(path, array.ToJsonString(), new UTF8Encoding(false));
    }

    /// <summary>The ImproveGame server config as the real folder had it before the ZERO server config was applied.</summary>
    public void WriteOriginalImproveConfigs() => WriteConfig(TestData.ImproveServerFile, TestData.OriginalImproveConfigs);

    public string ConfigPath(string file) => Path.Combine(ModConfigs, file);

    public JsonObject ReadConfig(string file) => (JsonObject)JsonNode.Parse(File.ReadAllText(ConfigPath(file)))!;

    public void WriteConfig(string file, string json) => File.WriteAllText(ConfigPath(file), json, new UTF8Encoding(false));

    public string[] ProfileFiles() => Directory.Exists(Profiles) ? Directory.GetFiles(Profiles, "*.zcprofile.json") : [];

    public void Dispose()
    {
        try { Directory.Delete(Root, true); }
        catch (IOException) { /* a watcher may still hold the folder briefly */ }
        catch (UnauthorizedAccessException) { }
    }
}

public static class Eventually
{
    /// <summary>Polls until <paramref name="condition"/> holds (async view model work finishes on pool threads).</summary>
    public static async Task<bool> WaitAsync(Func<bool> condition, int timeoutMs = 8000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }
}
