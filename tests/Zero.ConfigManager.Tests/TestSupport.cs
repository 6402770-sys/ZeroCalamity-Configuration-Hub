using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

/// <summary>Disposable temp directory under the OS temp folder. Tests never touch real Documents/Steam paths.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "zcm-tests-" + Guid.NewGuid().ToString("N")[..12]);

    public TempDir() => Directory.CreateDirectory(Path);

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Dir(params string[] parts)
    {
        var p = Combine(parts);
        Directory.CreateDirectory(p);
        return p;
    }

    public string Write(string relativePath, string content)
    {
        var p = Combine(relativePath.Split('/'));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content, new UTF8Encoding(false));
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class Fixtures
{
    public const string FancyLightingFile = "FancyLighting_LightingConfig.json";
    public const string FancyOtherFile = "FancyLighting_OtherConfig.json";
    public const string ZoomFile = "BetterZoom_ZoomConfig.json";

    public const string RegistryJson = """
    { "schemaVersion": 1, "modpackId": "zero-calamity-coop", "modpackName": "ZERO: CALAMITY CO-OP",
      "generatedUtc": "2026-12-08T00:00:00Z",
      "mods": [
        { "internalName": "FancyLighting", "displayName": "Fancy Lighting", "testedVersion": "1.2.11",
          "configs": [
            { "className": "LightingConfig", "fileName": "FancyLighting_LightingConfig.json", "displayName": "Quality Settings", "scope": "ClientSide",
              "settings": [
                { "key": "QualityPreset", "label": "Quality Preset", "description": "", "header": null, "category": "Graphics", "alsoIn": [],
                  "type": "enum", "clrType": "X.Preset", "default": 50, "defaultKnown": true, "min": null, "max": null, "step": null, "slider": false,
                  "options": [ {"value":0,"label":"Min"}, {"value":10,"label":"Custom"}, {"value":50,"label":"Medium"}, {"value":60,"label":"Ultra"} ],
                  "enumAsString": false, "reloadRequired": false },
                { "key": "ThreadCount", "label": "Threads", "description": "", "category": "Advanced", "alsoIn": ["Graphics"],
                  "type": "int", "default": -1, "defaultKnown": true, "min": 1, "max": 16, "step": 1, "slider": true },
                { "key": "Brightness", "label": "Brightness", "description": "", "category": "Graphics",
                  "type": "float", "default": 0.5, "defaultKnown": true, "min": 0, "max": 2, "step": 0.05, "slider": true },
                { "key": "UseBloom", "label": "Bloom", "description": "", "category": "Graphics",
                  "type": "bool", "default": false, "defaultKnown": true },
                { "key": "Mode", "label": "Mode", "description": "", "category": "Graphics",
                  "type": "string", "default": "A", "defaultKnown": true, "options": [ {"value":"A","label":"Alpha"}, {"value":"B","label":"Beta"} ] },
                { "key": "Speed", "label": "Speed", "description": "", "category": "Graphics",
                  "type": "enum", "default": "Fast", "defaultKnown": true, "enumAsString": true,
                  "options": [ {"value":"Fast","label":"Fast"}, {"value":"Slow","label":"Slow"} ] },
                { "key": "distortConfigs.Available", "label": "Distortion", "description": "", "category": "Graphics",
                  "type": "bool", "default": true, "defaultKnown": true },
                { "key": "Mystery", "label": "Mystery", "description": "", "category": "Advanced",
                  "type": "int", "default": null, "defaultKnown": false }
              ] },
            { "className": "OtherConfig", "fileName": "FancyLighting_OtherConfig.json", "displayName": "Other", "scope": "ClientSide",
              "settings": [
                { "key": "Tint", "label": "Tint", "description": "", "category": "Graphics",
                  "type": "float", "default": 1, "defaultKnown": true, "min": 0, "max": 1 } ] }
          ] },
        { "internalName": "BetterZoom", "displayName": "Better Zoom", "testedVersion": "1.0.0",
          "configs": [
            { "className": "ZoomConfig", "fileName": "BetterZoom_ZoomConfig.json", "displayName": "Zoom", "scope": "ClientSide",
              "settings": [
                { "key": "Zoom", "label": "Zoom", "description": "", "category": "Interface",
                  "type": "float", "default": 1, "defaultKnown": true, "min": 0.5, "max": 4 } ] }
          ] }
      ] }
    """;

    public static CompatibilityRegistry Registry() => RegistryLoader.Parse(RegistryJson);

    public static SettingRef Ref(string key) => new("FancyLighting", "LightingConfig", key);
    public static readonly SettingRef ZoomRef = new("BetterZoom", "ZoomConfig", "Zoom");
}

public sealed class FakeGameMonitor : IGameProcessMonitor
{
    public bool IsGameRunning { get; set; }
    public event EventHandler<bool>? StateChanged;
    public void RefreshNow() { }
    public void Raise(bool running) { IsGameRunning = running; StateChanged?.Invoke(this, running); }
}

public sealed class FakeProbe : IProcessProbe
{
    public List<ProcessInfo> Processes { get; } = [];
    public IReadOnlyList<ProcessInfo> Snapshot() => Processes.ToList();
}

public sealed class FakeRegistryReader : IRegistryReader
{
    public Dictionary<(RegistryRoot, string, string), string> Values { get; } = [];
    public string? GetString(RegistryRoot root, string subKey, string valueName)
        => Values.TryGetValue((root, subKey, valueName), out var v) ? v : null;
}

public sealed class FakeUserFolders : IUserFolders
{
    public string? MyDocuments { get; set; }
    public string? UserProfile { get; set; }
    public string? OneDrive { get; set; }
}

/// <summary>Everything needed to run transactions against a temp ModConfigs folder.</summary>
public sealed class TxFixture : IDisposable
{
    public TempDir Temp { get; } = new();
    public CompatibilityRegistry Registry { get; } = Fixtures.Registry();
    public string ConfigsDir { get; }
    public AppPaths Paths { get; }
    public TmlEnvironment Environment { get; } = new();
    public FakeGameMonitor Monitor { get; } = new();
    public StaticAppSettingsProvider Settings { get; } = new();
    public BackupStore Store { get; }
    public ConfigTransactionService Tx { get; }
    public BackupService Backups { get; }

    public TxFixture()
    {
        ConfigsDir = Temp.Dir("save", "ModConfigs");
        Paths = new AppPaths(Temp.Combine("appdata"));
        Environment.Set(null, Temp.Combine("save"), ConfigsDir);
        Store = new BackupStore(Paths, Environment, Registry, NullLogger<BackupStore>.Instance);
        Tx = new ConfigTransactionService(Registry, Environment, Store, Monitor, Settings, NullLogger<ConfigTransactionService>.Instance);
        Backups = new BackupService(Store, Tx);
    }

    public string PathOf(string file) => Path.Combine(ConfigsDir, file);
    public void WriteConfig(string file, string content) => File.WriteAllText(PathOf(file), content, new UTF8Encoding(false));
    public byte[]? ReadBytes(string file) => File.Exists(PathOf(file)) ? File.ReadAllBytes(PathOf(file)) : null;
    public string? ReadText(string file) => File.Exists(PathOf(file)) ? File.ReadAllText(PathOf(file)) : null;
    public string[] TmpFiles() => Directory.GetFiles(ConfigsDir, "*.zcm.tmp");

    public void Dispose() => Temp.Dispose();
}

/// <summary>Writes minimal .tmod files (only the header matters to the app).</summary>
public static class TmodWriter
{
    public static string Write(string path, string name, string version, string tmlVersion = "2025.08.3.1")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs, Encoding.UTF8);
        w.Write(Encoding.ASCII.GetBytes("TMOD"));
        w.Write(tmlVersion);
        w.Write(new byte[20]);
        w.Write(new byte[256]);
        w.Write(0u);
        w.Write(name);
        w.Write(version);
        w.Write(new byte[16]); // some trailing payload
        return path;
    }
}
