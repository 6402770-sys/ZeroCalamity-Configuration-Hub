using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Configs;

public enum ValueSource { File, Default, Unknown }

/// <summary>The value a setting currently has: the file's value, else the registry default, else unknown.</summary>
public sealed record EffectiveSetting(ResolvedSetting Resolved, JsonNode? Value, ValueSource Source, bool IsModified)
{
    public SettingRef Ref => Resolved.Ref;
    public bool IsUnknown => Source == ValueSource.Unknown;
}

/// <summary>Holds the parsed config documents of every registry config and computes effective values.</summary>
public sealed class ConfigStore(CompatibilityRegistry registry, TmlEnvironment environment, ILogger<ConfigStore> logger)
{
    private readonly ConcurrentDictionary<string, ModConfigDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised after a reload; the argument is the file name, or null when everything was reloaded.</summary>
    public event EventHandler<string?>? Reloaded;

    public CompatibilityRegistry Registry => registry;

    public async Task LoadAllAsync(CancellationToken ct = default)
    {
        foreach (var file in registry.ConfigFileNames.ToList())
            await LoadFileCoreAsync(file, ct).ConfigureAwait(false);
        Reloaded?.Invoke(this, null);
    }

    public async Task ReloadFileAsync(string fileName, CancellationToken ct = default)
    {
        if (!registry.IsRegistryFileName(fileName))
            throw new ArgumentException($"'{fileName}' is not a managed config file.", nameof(fileName));
        await LoadFileCoreAsync(fileName, ct).ConfigureAwait(false);
        Reloaded?.Invoke(this, fileName);
    }

    public ModConfigDocument GetDocument(string fileName)
        => _documents.TryGetValue(fileName, out var doc) ? doc : ModConfigDocument.Missing(fileName);

    public EffectiveSetting GetEffective(SettingRef reference)
    {
        var resolved = registry.Resolve(reference)
            ?? throw new KeyNotFoundException($"'{reference}' is not in the registry.");
        return GetEffective(resolved);
    }

    public EffectiveSetting GetEffective(ResolvedSetting resolved)
    {
        var setting = resolved.Setting;
        var doc = GetDocument(resolved.FileName);
        var defaultNode = SettingValueConverter.DefaultNode(setting);

        if (!doc.IsCorrupt && doc.TryGet(setting.Key, out var fileValue) && fileValue is not null)
        {
            var modified = setting.DefaultKnown && !SettingValueConverter.ValuesEqual(setting, fileValue, setting.Default);
            return new EffectiveSetting(resolved, fileValue.DeepClone(), ValueSource.File, modified);
        }
        return setting.DefaultKnown
            ? new EffectiveSetting(resolved, defaultNode, ValueSource.Default, false)
            : new EffectiveSetting(resolved, null, ValueSource.Unknown, false);
    }

    public bool IsModified(SettingRef reference) => GetEffective(reference).IsModified;

    public IEnumerable<EffectiveSetting> GetAllEffective() => registry.AllSettings.Select(GetEffective);

    private async Task LoadFileCoreAsync(string fileName, CancellationToken ct)
    {
        var dir = environment.ModConfigsDir;
        if (dir is null)
        {
            _documents[fileName] = ModConfigDocument.Missing(fileName);
            return;
        }
        try
        {
            var doc = await ModConfigDocument.LoadAsync(Path.Combine(dir, fileName), ct).ConfigureAwait(false);
            if (doc.IsCorrupt) logger.LogWarning("Config file {File} is corrupt: {Error}", fileName, doc.ParseError);
            _documents[fileName] = doc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the previous snapshot if the file is momentarily locked.
            logger.LogWarning(ex, "Could not read config file {File}", fileName);
            _documents.TryAdd(fileName, ModConfigDocument.Missing(fileName));
        }
    }
}
