using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Zero.ConfigManager.Extractor;

public static class Locator
{
    public static List<string> SteamLibraries()
    {
        var libs = new List<string>();
        string? steam = null;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                steam = (k?.GetValue("SteamPath") as string)?.Replace('/', '\\');
            }
            catch { }
        }
        steam ??= @"C:\Program Files (x86)\Steam";
        libs.Add(steam);
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
            {
                var p = m.Groups[1].Value.Replace("\\\\", "\\");
                if (!libs.Contains(p, StringComparer.OrdinalIgnoreCase)) libs.Add(p);
            }
        }
        return libs;
    }

    public static string? FindInstall(List<string> libs) =>
        libs.Select(l => Path.Combine(l, "steamapps", "common", "tModLoader"))
            .FirstOrDefault(d => File.Exists(Path.Combine(d, "tModLoader.dll")));

    public static List<string> FindWorkshopDirs(List<string> libs) =>
        libs.Select(l => Path.Combine(l, "steamapps", "workshop", "content", "1281930")).Where(Directory.Exists).ToList();

    public static Version? ParseVersion(string s) => Version.TryParse(s, out var v) ? v : null;

    /// <summary>Collect every .tmod, then keep the best per mod name (highest mod version, then highest tML folder).</summary>
    public static Dictionary<string, TmodFile> ScanTmods(IEnumerable<string> workshopDirs, string saveModsDir, List<string> warnings)
    {
        var cands = new List<TmodFile>();
        void Try(string path, string? folder, string source)
        {
            try
            {
                var t = TmodFile.Read(path);
                t.SourceFolder = folder;
                t.Source = source;
                cands.Add(t);
            }
            catch (Exception ex) { warnings.Add($"Cannot read header of {path}: {ex.Message}"); }
        }
        foreach (var w in workshopDirs)
            foreach (var idDir in Directory.GetDirectories(w))
            {
                foreach (var f in Directory.GetFiles(idDir, "*.tmod")) Try(f, null, "workshop");
                foreach (var verDir in Directory.GetDirectories(idDir))
                    foreach (var f in Directory.GetFiles(verDir, "*.tmod")) Try(f, Path.GetFileName(verDir), "workshop");
            }
        if (Directory.Exists(saveModsDir))
            foreach (var f in Directory.GetFiles(saveModsDir, "*.tmod")) Try(f, null, "local");

        var best = new Dictionary<string, TmodFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in cands)
        {
            if (!best.TryGetValue(c.ModName, out var cur) || Better(c, cur)) best[c.ModName] = c;
        }
        return best;
    }

    static bool Better(TmodFile a, TmodFile b)
    {
        int c = Cmp(ParseVersion(a.ModVersion), ParseVersion(b.ModVersion));
        if (c != 0) return c > 0;
        c = Cmp(ParseVersion(a.SourceFolder ?? ""), ParseVersion(b.SourceFolder ?? ""));
        return c > 0;
    }

    static int Cmp(Version? a, Version? b) => (a, b) switch
    {
        (null, null) => 0, (null, _) => -1, (_, null) => 1, _ => a!.CompareTo(b),
    };
}
