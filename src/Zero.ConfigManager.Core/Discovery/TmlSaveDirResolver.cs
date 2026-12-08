using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.Discovery;

/// <summary>Where the user's folders are; abstracted so tests never look at the real Documents.</summary>
public interface IUserFolders
{
    string? MyDocuments { get; }
    string? UserProfile { get; }
    string? OneDrive { get; }
}

public sealed class EnvironmentUserFolders : IUserFolders
{
    public string? MyDocuments => Nullable(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    public string? UserProfile => Nullable(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    public string? OneDrive => Nullable(Environment.GetEnvironmentVariable("OneDrive"))
                               ?? Nullable(Environment.GetEnvironmentVariable("OneDriveConsumer"))
                               ?? Nullable(Environment.GetEnvironmentVariable("OneDriveCommercial"));
    private static string? Nullable(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

public sealed record TmlSaveDirLocation(string SaveDir, bool IsManual, bool HasData);

/// <summary>Finds the tModLoader save folder (Documents\My Games\Terraria\tModLoader[-preview|-dev]).</summary>
public sealed class TmlSaveDirResolver(IUserFolders folders, ILogger<TmlSaveDirResolver> logger)
{
    public static readonly string[] Variants = ["tModLoader", "tModLoader-preview", "tModLoader-dev"];

    /// <summary>Candidate save folders in priority order (manual override first), de-duplicated.</summary>
    public IReadOnlyList<string> GetCandidates(string? manualSaveDir = null)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            var n = SteamLocator.NormalizePath(p);
            if (n is not null && seen.Add(n)) result.Add(n);
        }

        Add(manualSaveDir);
        var docsRoots = new List<string>();
        if (folders.MyDocuments is { } md) docsRoots.Add(md);
        if (folders.UserProfile is { } up) docsRoots.Add(Path.Combine(up, "Documents"));
        if (folders.OneDrive is { } od) docsRoots.Add(Path.Combine(od, "Documents"));
        foreach (var docs in docsRoots)
            foreach (var variant in Variants)
                Add(Path.Combine(docs, "My Games", "Terraria", variant));
        return result;
    }

    /// <summary>
    /// Manual override (if it exists) wins. Otherwise the first candidate holding ModConfigs or Mods\enabled.json,
    /// else the first candidate that exists. Null when nothing exists.
    /// </summary>
    public TmlSaveDirLocation? Resolve(string? manualSaveDir = null)
    {
        var manual = SteamLocator.NormalizePath(manualSaveDir);
        if (manual is not null)
        {
            if (Directory.Exists(manual))
            {
                manual = PathCasing.GetOnDiskPath(manual);
                return new TmlSaveDirLocation(manual, true, HasData(manual));
            }
            logger.LogWarning("Manual save folder {Dir} does not exist; falling back to detection", manual);
        }

        string? firstExisting = null;
        foreach (var c in GetCandidates())
        {
            if (!Directory.Exists(c)) continue;
            if (HasData(c)) return new TmlSaveDirLocation(PathCasing.GetOnDiskPath(c), false, true);
            firstExisting ??= c;
        }
        return firstExisting is null ? null : new TmlSaveDirLocation(PathCasing.GetOnDiskPath(firstExisting), false, false);
    }

    private static bool HasData(string dir)
        => Directory.Exists(Path.Combine(dir, "ModConfigs")) || File.Exists(Path.Combine(dir, "Mods", "enabled.json"));
}
