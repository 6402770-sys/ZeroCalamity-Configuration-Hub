namespace Zero.ConfigManager.Core.Discovery;

/// <summary>
/// Returns the on-disk spelling of an existing path. Steam's registry values are lowercase
/// (<c>c:\program files (x86)\steam</c>); showing them as the file system spells them looks right and matches what Explorer shows.
/// </summary>
public static class PathCasing
{
    /// <summary>
    /// Walks the path segment by segment and takes each name from the directory listing; the drive letter is upper-case.
    /// Any problem (path does not exist, no access, odd syntax) returns <paramref name="path"/> unchanged.
    /// </summary>
    public static string GetOnDiskPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root) || !Path.Exists(full)) return path;

            var current = root.Length >= 2 && root[1] == ':' ? char.ToUpperInvariant(root[0]) + root[1..] : root;
            var segments = full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            foreach (var segment in segments)
            {
                string? name = null;
                foreach (var entry in Directory.EnumerateFileSystemEntries(current, segment))
                {
                    var candidate = Path.GetFileName(entry);
                    if (candidate.Equals(segment, StringComparison.OrdinalIgnoreCase)) { name = candidate; break; }
                    name ??= candidate; // 8.3 short names resolve to the long name
                }
                if (name is null) return path;
                current = Path.Combine(current, name);
            }
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return path;
        }
    }

    /// <summary>Same as <see cref="GetOnDiskPath(string)"/> for nullable input.</summary>
    public static string? GetOnDiskPathOrNull(string? path) => path is null ? null : GetOnDiskPath(path);
}
