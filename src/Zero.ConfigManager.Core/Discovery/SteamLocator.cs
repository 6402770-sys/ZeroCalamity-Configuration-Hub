using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.Discovery;

/// <summary>Finds the Steam root and all Steam library folders (steamapps\libraryfolders.vdf).</summary>
public sealed class SteamLocator(IRegistryReader registry, ILogger<SteamLocator> logger)
{
    public const string TmlAppId = "1281930";

    /// <summary>Steam root from HKCU SteamPath, else HKLM (WOW6432Node) InstallPath; only existing folders count.</summary>
    public string? FindSteamRoot()
    {
        var candidates = new[]
        {
            registry.GetString(RegistryRoot.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            registry.GetString(RegistryRoot.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
        };
        foreach (var c in candidates)
        {
            var path = NormalizePath(c);
            if (path is not null && Directory.Exists(path)) return PathCasing.GetOnDiskPath(path);
        }
        logger.LogInformation("Steam installation not found in the registry");
        return null;
    }

    /// <summary>Steam root plus every library listed in libraryfolders.vdf, normalized and de-duplicated.</summary>
    public IReadOnlyList<string> FindLibraries()
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p)
        {
            var path = NormalizePath(p);
            if (path is null || !Directory.Exists(path)) return;
            path = PathCasing.GetOnDiskPath(path);
            if (seen.Add(path)) result.Add(path);
        }

        var root = FindSteamRoot();
        Add(root);
        if (root is not null)
        {
            var vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    foreach (var p in ParseLibraryFolders(File.ReadAllText(vdf))) Add(p);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger.LogWarning(ex, "Could not read {File}", vdf);
                }
            }
        }
        return result;
    }

    /// <summary>Extracts library paths from VDF text (new format with "path", old format "1" "D:\\Lib").</summary>
    public static IReadOnlyList<string> ParseLibraryFolders(string vdfText)
    {
        var root = VdfParser.Parse(vdfText);
        var folders = root["libraryfolders"];
        var paths = new List<string>();
        if (folders is null) return paths;
        foreach (var (key, node) in folders.Children)
        {
            if (!node.IsObject)
            {
                if (key.All(char.IsDigit) && !string.IsNullOrWhiteSpace(node.Value)) paths.Add(node.Value!);
            }
            else if (node["path"]?.Value is { Length: > 0 } p) paths.Add(p);
        }
        return paths;
    }

    internal static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Trim('"'))); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}
