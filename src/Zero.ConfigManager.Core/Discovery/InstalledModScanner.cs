using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.Discovery;

public enum VersionSource { None, LastLaunched, Tmod }

/// <summary>A mod known from enabled.json, LastLaunchedMods.txt and/or a .tmod file.</summary>
public sealed record InstalledMod(
    string InternalName,
    bool IsEnabled,
    bool HasTmodFile,
    string? Version,
    VersionSource VersionSource,
    string? LastLaunchedVersion,
    string? TmodVersion,
    string? TmodPath);

public sealed record InstalledModScanResult(
    IReadOnlyList<InstalledMod> Mods,
    bool EnabledListFound,
    bool LastLaunchedFound,
    IReadOnlyList<string> Warnings)
{
    public InstalledMod? Find(string internalName)
        => Mods.FirstOrDefault(m => string.Equals(m.InternalName, internalName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Combines <c>Mods\enabled.json</c>, <c>LastLaunchedMods.txt</c>, Steam workshop .tmod files
/// (<c>content\1281930\&lt;id&gt;\[&lt;tmlVer&gt;\]&lt;Mod&gt;.tmod</c>, highest version folder) and local <c>Mods\*.tmod</c>.
/// Version priority: LastLaunchedMods.txt over .tmod header.
/// </summary>
public sealed class InstalledModScanner(ILogger<InstalledModScanner> logger)
{
    public Task<InstalledModScanResult> ScanAsync(string? saveDir, IEnumerable<string> workshopRoots, CancellationToken ct = default)
    {
        var roots = workshopRoots.ToList();
        return Task.Run(() => Scan(saveDir, roots, ct), ct);
    }

    public InstalledModScanResult Scan(string? saveDir, IEnumerable<string> workshopRoots, CancellationToken ct = default)
    {
        var warnings = new List<string>();
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var enabledFound = false;
        var lastLaunched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lastLaunchedFound = false;
        var tmods = new Dictionary<string, TmodHeader>(StringComparer.OrdinalIgnoreCase);
        var tmodPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (saveDir is not null)
        {
            var enabledPath = Path.Combine(saveDir, "Mods", "enabled.json");
            if (File.Exists(enabledPath))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(enabledPath),
                        new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        enabledFound = true;
                        foreach (var e in doc.RootElement.EnumerateArray())
                            if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } n) enabled.Add(n);
                    }
                    else warnings.Add("Mods\\enabled.json is not a list of mod names.");
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Could not read {File}", enabledPath);
                    warnings.Add("Mods\\enabled.json could not be read.");
                }
            }

            var lastPath = Path.Combine(saveDir, "LastLaunchedMods.txt");
            if (File.Exists(lastPath))
            {
                try
                {
                    lastLaunchedFound = true;
                    foreach (var line in File.ReadAllLines(lastPath))
                    {
                        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2) lastLaunched[parts[0]] = parts[1];
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Could not read {File}", lastPath);
                }
            }

            var localMods = Path.Combine(saveDir, "Mods");
            if (Directory.Exists(localMods))
                foreach (var file in SafeEnumerateFiles(localMods, "*.tmod"))
                    AddTmod(file, tmods, tmodPaths);
        }

        foreach (var root in workshopRoots)
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(root)) continue;
            foreach (var itemDir in SafeEnumerateDirectories(root))
                foreach (var file in PickWorkshopTmods(itemDir))
                    AddTmod(file, tmods, tmodPaths);
        }

        var names = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
        names.UnionWith(lastLaunched.Keys);
        names.UnionWith(tmods.Keys);

        var mods = names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).Select(name =>
        {
            lastLaunched.TryGetValue(name, out var last);
            tmods.TryGetValue(name, out var header);
            tmodPaths.TryGetValue(name, out var path);
            var version = last ?? header?.Version;
            var source = last is not null ? VersionSource.LastLaunched : header is not null ? VersionSource.Tmod : VersionSource.None;
            return new InstalledMod(name, enabled.Contains(name), header is not null, version, source, last, header?.Version, path);
        }).ToList();

        return new InstalledModScanResult(mods, enabledFound, lastLaunchedFound, warnings);
    }

    /// <summary>Highest tML-version folder of a workshop item that holds .tmod files (or direct .tmod files).</summary>
    private static IEnumerable<string> PickWorkshopTmods(string itemDir)
    {
        var direct = SafeEnumerateFiles(itemDir, "*.tmod").ToList();
        var versioned = SafeEnumerateDirectories(itemDir)
            .Select(d => (Dir: d, Version: ParseVersion(Path.GetFileName(d))))
            .OrderByDescending(x => x.Version ?? new Version(0, 0))
            .ThenByDescending(x => x.Dir, StringComparer.OrdinalIgnoreCase);
        foreach (var (dir, _) in versioned)
        {
            var files = SafeEnumerateFiles(dir, "*.tmod").ToList();
            if (files.Count > 0) return files;
        }
        return direct;
    }

    private void AddTmod(string file, Dictionary<string, TmodHeader> tmods, Dictionary<string, string> paths)
    {
        var header = TmodHeaderReader.TryRead(file);
        if (header is null)
        {
            logger.LogDebug("Skipping unreadable .tmod {File}", file);
            return;
        }
        if (tmods.TryGetValue(header.Name, out var existing))
        {
            // Keep the higher mod version; ties keep the first found (workshop/local order of scanning).
            var a = ParseVersion(existing.Version);
            var b = ParseVersion(header.Version);
            if (!(a is not null && b is not null && b > a)) return;
        }
        tmods[header.Name] = header;
        paths[header.Name] = file;
    }

    /// <summary>Parses "1.2.11", "2025.08" etc. into a comparable Version (missing parts become 0).</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().TrimStart('v', 'V');
        var plus = t.IndexOfAny(['-', '+']);
        if (plus >= 0) t = t[..plus];
        var parts = t.Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var nums = new int[4];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0) return null;
        return new Version(nums[0], nums[1], nums[2], nums[3]);
    }

    /// <summary>True when both versions parse and are equal, or the raw strings are equal.</summary>
    public static bool VersionsEqual(string? a, string? b)
    {
        var pa = ParseVersion(a);
        var pb = ParseVersion(b);
        return pa is not null && pb is not null ? pa == pb : string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> SafeEnumerateFiles(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string dir)
    {
        try { return Directory.EnumerateDirectories(dir).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
