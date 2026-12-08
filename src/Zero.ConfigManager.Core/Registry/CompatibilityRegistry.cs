using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Zero.ConfigManager.Core.Registry;

/// <summary>The curated set of mods/configs/settings this app manages for one modpack.</summary>
public sealed class CompatibilityRegistry
{
    private readonly Dictionary<string, RegistryMod> _mods = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Mod, string Config), ResolvedConfig> _configs = new();
    private readonly Dictionary<string, ResolvedConfig> _byFile = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<SettingRef, ResolvedSetting> _settings = new();
    private readonly List<ResolvedSetting> _allSettings = [];

    [JsonConstructor]
    public CompatibilityRegistry(int schemaVersion, string? modpackId, string? modpackName,
        DateTimeOffset? generatedUtc, IReadOnlyList<RegistryMod>? mods)
    {
        SchemaVersion = schemaVersion;
        ModpackId = modpackId ?? "";
        ModpackName = modpackName ?? "";
        GeneratedUtc = generatedUtc;
        Mods = mods ?? [];

        // Indexes tolerate duplicates (first wins); RegistryLoader.Validate reports them.
        foreach (var mod in Mods)
        {
            _mods.TryAdd(mod.InternalName, mod);
            foreach (var config in mod.Configs)
            {
                var rc = new ResolvedConfig(mod, config);
                _configs.TryAdd((mod.InternalName, config.ClassName), rc);
                _byFile.TryAdd(config.FileName, rc);
                foreach (var setting in config.Settings)
                {
                    var rs = new ResolvedSetting(mod, config, setting);
                    if (_settings.TryAdd(rs.Ref, rs))
                        _allSettings.Add(rs);
                }
            }
        }
    }

    public int SchemaVersion { get; }
    public string ModpackId { get; }
    public string ModpackName { get; }
    public DateTimeOffset? GeneratedUtc { get; }
    public IReadOnlyList<RegistryMod> Mods { get; }

    public IReadOnlyList<ResolvedSetting> AllSettings => _allSettings;
    public IEnumerable<ResolvedConfig> AllConfigs => _byFile.Values;
    public IEnumerable<string> ConfigFileNames => _byFile.Keys;

    public RegistryMod? FindMod(string internalName) => _mods.GetValueOrDefault(internalName);

    public ResolvedConfig? FindConfig(string mod, string className) => _configs.GetValueOrDefault((mod, className));

    public ResolvedConfig? FindConfigByFileName(string fileName) => _byFile.GetValueOrDefault(fileName);

    public bool IsRegistryFileName(string fileName) => _byFile.ContainsKey(fileName);

    public bool TryResolve(SettingRef reference, [NotNullWhen(true)] out ResolvedSetting? setting)
        => _settings.TryGetValue(reference, out setting);

    public ResolvedSetting? Resolve(SettingRef reference) => _settings.GetValueOrDefault(reference);

    public IEnumerable<ResolvedSetting> SettingsOfConfig(string fileName)
        => _allSettings.Where(s => string.Equals(s.FileName, fileName, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<ResolvedSetting> SettingsOfCategory(SettingCategory category)
        => _allSettings.Where(s => s.Setting.Category == category || s.Setting.AlsoIn.Contains(category));
}
