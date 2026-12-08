using System.Text;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.App.Tests.Support;

/// <summary>The embedded registry and presets, loaded once (they are immutable).</summary>
public static class TestData
{
    public static CompatibilityRegistry Registry { get; } = RegistryLoader.LoadEmbedded();

    public static IReadOnlyList<PerformancePreset> Presets { get; } = PresetLoader.LoadEmbedded(Registry);

    public const string LightsFile = "Lights_LightsConfig.json";
    public const string LootBeamsFile = "LootBeams_LootBeamConfig.json";
    public const string TorchesFile = "ImprovedTorches_ImprovedTorchesConfigClient.json";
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
