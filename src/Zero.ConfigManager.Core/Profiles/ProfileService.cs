using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Presets;
using Zero.ConfigManager.Core.Registry;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.Profiles;

/// <summary>Personal profiles stored as <c>&lt;slug&gt;-&lt;8 hex&gt;.zcprofile.json</c>; official profiles are the presets.</summary>
public sealed partial class ProfileService(
    AppPaths paths,
    CompatibilityRegistry registry,
    ConfigStore store,
    ModAvailability availability,
    IConfigTransaction transaction,
    AppSettingsStore settingsStore,
    IReadOnlyList<PerformancePreset> presets)
{
    public const string FileSuffix = ".zcprofile.json";
    public const long MaxImportBytes = 1024 * 1024;
    public const string ActiveIdPrefix = "profile:";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly ChangePlanner _planner = new(store, availability);
    private readonly SemaphoreSlim _gate = new(1, 1);

    [GeneratedRegex("^[a-z0-9-]+-[0-9a-f]{8}$")]
    private static partial Regex IdPattern();

    public IReadOnlyList<OfficialProfile> OfficialProfiles
        => presets.Select(p => new OfficialProfile("preset:" + p.Id, p.Id, p.Name, p.Description)).ToList();

    // ---- listing / CRUD -------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<ProfileInfo>> ListAsync(CancellationToken ct = default)
    {
        var list = new List<ProfileInfo>();
        if (!Directory.Exists(paths.Profiles)) return list;
        foreach (var file in Directory.EnumerateFiles(paths.Profiles, "*" + FileSuffix))
        {
            var id = IdFromPath(file);
            try
            {
                var doc = await ReadFileAsync(file, ct).ConfigureAwait(false);
                if (doc.Type == ProfileDocument.TypeOfficial) continue; // personal only
                list.Add(new ProfileInfo(id, file, doc, null));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                list.Add(new ProfileInfo(id, file, null, ex.Message));
            }
        }
        return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    public async Task<ProfileInfo?> GetAsync(string id, CancellationToken ct = default)
    {
        var path = PathFor(id);
        if (!File.Exists(path)) return null;
        try { return new ProfileInfo(id, path, await ReadFileAsync(path, ct).ConfigureAwait(false), null); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        { return new ProfileInfo(id, path, null, ex.Message); }
    }

    public ProfileDocument CaptureCurrent(string name, string description)
    {
        var coverage = new List<string>();
        var settings = new Dictionary<string, Dictionary<string, JsonNode?>>();
        var versions = new Dictionary<string, string>();
        foreach (var mod in registry.Mods)
        {
            if (availability.IsMissing(mod.InternalName)) continue;
            var anyConfig = false;
            foreach (var config in mod.Configs)
            {
                if (store.GetDocument(config.FileName).IsCorrupt) continue;
                anyConfig = true;
                var key = $"{mod.InternalName}/{config.ClassName}";
                coverage.Add(key);
                var values = new Dictionary<string, JsonNode?>();
                foreach (var s in config.Settings)
                {
                    var e = store.GetEffective(new ResolvedSetting(mod, config, s));
                    if (e.Source == ValueSource.File && e.Value is not null && (e.IsModified || !s.DefaultKnown))
                        values[s.Key] = e.Value.DeepClone();
                }
                if (values.Count > 0) settings[key] = values;
            }
            if (anyConfig && availability.InstalledVersion(mod.InternalName) is { } v) versions[mod.InternalName] = v;
        }
        return new ProfileDocument
        {
            ConfigSchemaVersion = registry.SchemaVersion,
            ModpackId = registry.ModpackId,
            Name = name.Trim(),
            Description = description?.Trim() ?? "",
            Type = ProfileDocument.TypePersonal,
            CreatedUtc = DateTimeOffset.UtcNow,
            AppVersion = AppVersion(),
            ModVersions = versions,
            Coverage = coverage,
            Settings = settings,
        };
    }

    public async Task<ProfileInfo> CreateFromCurrentAsync(string name, string description, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return await SaveNewAsync(CaptureCurrent(name, description), ct).ConfigureAwait(false);
    }

    public async Task<ProfileInfo> RenameAsync(string id, string newName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);
        var info = await RequireValidAsync(id, ct).ConfigureAwait(false);
        var updated = info.Document! with { Name = newName.Trim() };
        await WriteAsync(info.Path, updated, ct).ConfigureAwait(false);
        return info with { Document = updated };
    }

    public async Task<ProfileInfo> DuplicateAsync(string id, CancellationToken ct = default)
    {
        var info = await RequireValidAsync(id, ct).ConfigureAwait(false);
        var copy = info.Document! with
        {
            Name = await UniqueNameAsync(info.Document.Name + " (copy)", ct).ConfigureAwait(false),
            CreatedUtc = DateTimeOffset.UtcNow,
        };
        return await SaveNewAsync(copy, ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        var path = PathFor(id);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { if (File.Exists(path)) File.Delete(path); }
        finally { _gate.Release(); }
        if (settingsStore.Current.LastActiveProfileId == ActiveIdPrefix + id)
            await settingsStore.SaveAsync(settingsStore.Current with { LastActiveProfileId = null }, ct).ConfigureAwait(false);
    }

    public async Task ExportAsync(string id, string destinationPath, CancellationToken ct = default)
    {
        var info = await RequireValidAsync(id, ct).ConfigureAwait(false);
        var dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await AtomicFile.WriteAsync(destinationPath, Serialize(info.Document!), ct).ConfigureAwait(false);
    }

    // ---- apply ----------------------------------------------------------------------------------------------------

    public async Task<ChangePlan> PreviewApplyAsync(string id, CancellationToken ct = default)
    {
        var info = await RequireValidAsync(id, ct).ConfigureAwait(false);
        return BuildPlan(info.Document!);
    }

    public async Task<ProfileApplyResult> ApplyAsync(string id, CancellationToken ct = default)
    {
        var info = await RequireValidAsync(id, ct).ConfigureAwait(false);
        var plan = BuildPlan(info.Document!);
        var result = await ChangePlanExecutor.ApplyAsync(plan, $"Profile {info.Document!.Name}", transaction, store, ct).ConfigureAwait(false);
        if (result.IsSuccess)
            await settingsStore.SaveAsync(settingsStore.Current with { LastActiveProfileId = ActiveIdPrefix + id }, ct).ConfigureAwait(false);
        return new ProfileApplyResult(result, plan);
    }

    // ---- import ---------------------------------------------------------------------------------------------------

    public async Task<ProfileImportPreview> ImportPreviewAsync(string path, CancellationToken ct = default)
    {
        ProfileDocument doc;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) return Fail("The file does not exist.");
            if (fi.Length > MaxImportBytes) return Fail("The file is larger than 1 MiB and was rejected.");
            doc = await ReadFileAsync(path, ct).ConfigureAwait(false);
        }
        catch (JsonException ex) { return Fail("The file is not a valid profile: " + ex.Message); }
        catch (InvalidDataException ex) { return Fail(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Fail("The file could not be read: " + ex.Message); }

        var errors = new List<string>();
        if (doc.Format != ProfileDocument.FormatName) errors.Add("This is not a ZERO Configuration Manager profile.");
        else if (doc.FormatVersion > ProfileDocument.CurrentFormatVersion)
            errors.Add($"The profile uses format version {doc.FormatVersion}; this app understands up to {ProfileDocument.CurrentFormatVersion}. Update the app.");
        else if (doc.FormatVersion < 1) errors.Add($"Unsupported profile format version {doc.FormatVersion}.");
        if (errors.Count == 0 && !string.Equals(doc.ModpackId, registry.ModpackId, StringComparison.Ordinal))
            errors.Add($"The profile is for modpack '{doc.ModpackId}', not '{registry.ModpackId}'.");
        if (errors.Count > 0) return new ProfileImportPreview(null, errors, [], ChangePlan.Empty);

        var warnings = new List<string>();
        var sanitized = Sanitize(doc, warnings);
        var plan = BuildPlan(sanitized);
        warnings.AddRange(plan.Warnings.Where(w => !warnings.Contains(w)));
        return new ProfileImportPreview(sanitized, errors, warnings, new ChangePlan(plan.Items, warnings));

        ProfileImportPreview Fail(string message) => new(null, [message], [], ChangePlan.Empty);
    }

    public async Task<ProfileImportResult> ImportAsync(ProfileImportPreview preview, bool apply, CancellationToken ct = default)
    {
        if (!preview.CanImport) throw new InvalidOperationException("The profile has import errors and cannot be imported.");
        var doc = preview.Profile! with
        {
            Type = ProfileDocument.TypePersonal,
            Name = await UniqueNameAsync(string.IsNullOrWhiteSpace(preview.Profile.Name) ? "Imported profile" : preview.Profile.Name.Trim(), ct)
                .ConfigureAwait(false),
        };
        var saved = await SaveNewAsync(doc, ct).ConfigureAwait(false);
        var applied = apply ? await ApplyAsync(saved.Id, ct).ConfigureAwait(false) : null;
        return new ProfileImportResult(saved, applied);
    }

    // ---- planning -------------------------------------------------------------------------------------------------

    private ChangePlan BuildPlan(ProfileDocument doc)
    {
        var warnings = new List<string>();
        var desired = new List<(SettingRef, DesiredValue)>();
        var ignored = new HashSet<SettingRef>();
        var warnedMods = new HashSet<string>();
        var configs = new Dictionary<(string Mod, string Config), bool>(); // value: covered (reset unlisted)

        foreach (var c in doc.Coverage)
            if (TrySplit(c, out var m, out var cl)) configs[(m, cl)] = true;
        foreach (var c in doc.Settings.Keys)
            if (TrySplit(c, out var m, out var cl)) configs.TryAdd((m, cl), false);

        foreach (var ((mod, config), covered) in configs)
        {
            var rc = registry.FindConfig(mod, config);
            if (rc is null) { warnings.Add($"Config '{mod}/{config}' is not managed by this app and was ignored."); continue; }
            if (availability.IsMissing(mod))
            {
                if (warnedMods.Add(mod)) warnings.Add($"{rc.Mod.DisplayName} is not installed; its settings were skipped.");
                continue;
            }
            doc.Settings.TryGetValue($"{mod}/{config}", out var listed);
            listed ??= [];

            foreach (var (key, value) in listed)
            {
                var r = new SettingRef(mod, config, key);
                if (!registry.TryResolve(r, out var resolved))
                {
                    warnings.Add($"Setting '{r}' is not managed by this app and was ignored.");
                    continue;
                }
                var v = SettingValidator.ValidateValue(resolved.Setting, value);
                if (!v.IsValid)
                {
                    warnings.Add($"Setting '{r}' has an invalid value and was ignored: {v.Error}");
                    ignored.Add(r);
                    continue;
                }
                desired.Add((r, DesiredValue.Set(value!)));
            }
            if (covered)
                foreach (var s in rc.Config.Settings)
                {
                    var r = new SettingRef(mod, config, s.Key);
                    if (!listed.ContainsKey(s.Key) && !ignored.Contains(r))
                        desired.Add((r, DesiredValue.ResetToDefault));
                }
        }

        foreach (var (mod, version) in doc.ModVersions)
        {
            if (availability.IsMissing(mod) || registry.FindMod(mod) is null) continue;
            var installed = availability.InstalledVersion(mod);
            if (installed is not null && !string.Equals(installed, version, StringComparison.Ordinal))
                warnings.Add($"{registry.FindMod(mod)!.DisplayName}: the profile was made with version {version}, installed is {installed}.");
        }
        return _planner.Plan(desired, warnings);
    }

    /// <summary>Drops unknown configs/keys (they are reported by the plan too, so they are reported here only once).</summary>
    private ProfileDocument Sanitize(ProfileDocument doc, List<string> warnings)
    {
        var settings = new Dictionary<string, Dictionary<string, JsonNode?>>();
        foreach (var (cfg, values) in doc.Settings)
        {
            if (!TrySplit(cfg, out var mod, out var config) || registry.FindConfig(mod, config) is null)
            {
                warnings.Add($"Config '{cfg}' is not managed by this app and was ignored.");
                continue;
            }
            var kept = new Dictionary<string, JsonNode?>();
            foreach (var (key, value) in values)
            {
                if (registry.TryResolve(new SettingRef(mod, config, key), out _)) kept[key] = value;
                else warnings.Add($"Setting '{mod}/{config}/{key}' is not managed by this app and was ignored.");
            }
            if (kept.Count > 0) settings[cfg] = kept;
        }
        var coverage = doc.Coverage.Where(c => TrySplit(c, out var m, out var cl) && registry.FindConfig(m, cl) is not null).Distinct().ToList();
        return doc with { Settings = settings, Coverage = coverage };
    }

    // ---- files ----------------------------------------------------------------------------------------------------

    private async Task<ProfileInfo> SaveNewAsync(ProfileDocument doc, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(paths.Profiles);
            string id, path;
            do
            {
                id = $"{Slug(doc.Name)}-{Convert.ToHexString(Guid.NewGuid().ToByteArray(), 0, 4).ToLowerInvariant()}";
                path = PathFor(id);
            } while (File.Exists(path));
            var saved = doc with { Type = ProfileDocument.TypePersonal };
            await AtomicFile.WriteAsync(path, Serialize(saved), ct).ConfigureAwait(false);
            return new ProfileInfo(id, path, saved, null);
        }
        finally { _gate.Release(); }
    }

    private async Task WriteAsync(string path, ProfileDocument doc, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { await AtomicFile.WriteAsync(path, Serialize(doc), ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private static byte[] Serialize(ProfileDocument doc) => JsonSerializer.SerializeToUtf8Bytes(doc, Json);

    private static async Task<ProfileDocument> ReadFileAsync(string path, CancellationToken ct)
    {
        var bytes = await AtomicFile.ReadAllBytesSharedAsync(path, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ProfileDocument>(bytes, Json) ?? throw new InvalidDataException("The profile file is empty.");
    }

    private async Task<ProfileInfo> RequireValidAsync(string id, CancellationToken ct)
    {
        var info = await GetAsync(id, ct).ConfigureAwait(false) ?? throw new FileNotFoundException($"Profile '{id}' was not found.");
        if (!info.IsValid) throw new InvalidDataException($"Profile '{id}' is unreadable: {info.Error}");
        return info;
    }

    private async Task<string> UniqueNameAsync(string baseName, CancellationToken ct)
    {
        var names = (await ListAsync(ct).ConfigureAwait(false)).Select(p => p.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!names.Contains(baseName)) return baseName;
        for (var i = 2; ; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!names.Contains(candidate)) return candidate;
        }
    }

    private string PathFor(string id)
    {
        if (!IdPattern().IsMatch(id)) throw new ArgumentException($"'{id}' is not a valid profile id.", nameof(id));
        return Path.Combine(paths.Profiles, id + FileSuffix);
    }

    private static string IdFromPath(string path)
    {
        var name = Path.GetFileName(path);
        return name[..^FileSuffix.Length];
    }

    private static string Slug(string name)
    {
        var chars = name.ToLowerInvariant().Select(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-').ToArray();
        var slug = Regex.Replace(new string(chars), "-+", "-").Trim('-');
        if (slug.Length > 40) slug = slug[..40].Trim('-');
        return slug.Length == 0 ? "profile" : slug;
    }

    private static bool TrySplit(string key, out string mod, out string config)
    {
        var i = key.IndexOf('/');
        if (i <= 0 || i == key.Length - 1) { mod = config = ""; return false; }
        mod = key[..i];
        config = key[(i + 1)..];
        return true;
    }

    private static string AppVersion()
        => typeof(ProfileService).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
           ?? typeof(ProfileService).Assembly.GetName().Version?.ToString() ?? "";
}
