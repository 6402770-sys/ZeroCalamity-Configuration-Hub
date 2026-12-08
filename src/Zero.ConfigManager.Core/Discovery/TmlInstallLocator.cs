using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.Discovery;

public sealed record TmlInstallLocation(string InstallDir, string? LibraryPath, bool IsManual);

/// <summary>Locates <c>steamapps\common\tModLoader</c> (the folder containing tModLoader.dll).</summary>
public sealed class TmlInstallLocator(ILogger<TmlInstallLocator> logger)
{
    public const string DllName = "tModLoader.dll";

    public static bool IsValidInstallDir(string? dir)
        => !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, DllName));

    /// <summary>A valid manual override wins; otherwise the first library that contains the tModLoader install.</summary>
    public TmlInstallLocation? Locate(string? manualInstallDir, IEnumerable<string> libraries)
    {
        var manual = SteamLocator.NormalizePath(manualInstallDir);
        if (manual is not null)
        {
            if (IsValidInstallDir(manual))
            {
                var cased = PathCasing.GetOnDiskPath(manual);
                return new TmlInstallLocation(cased, LibraryOf(cased), true);
            }
            logger.LogWarning("Manual tModLoader folder {Dir} does not contain {Dll}; falling back to detection", manual, DllName);
        }
        foreach (var lib in libraries)
        {
            var dir = Path.Combine(lib, "steamapps", "common", "tModLoader");
            if (IsValidInstallDir(dir)) return new TmlInstallLocation(PathCasing.GetOnDiskPath(dir), lib, false);
        }
        return null;
    }

    /// <summary>Library root implied by a <c>...\steamapps\common\tModLoader</c> path, if it has that shape.</summary>
    public static string? LibraryOf(string installDir)
    {
        var common = Directory.GetParent(installDir);
        var steamapps = common?.Parent;
        return common is not null && steamapps is not null
               && common.Name.Equals("common", StringComparison.OrdinalIgnoreCase)
               && steamapps.Name.Equals("steamapps", StringComparison.OrdinalIgnoreCase)
            ? steamapps.Parent?.FullName
            : null;
    }
}
