using Zero.ConfigManager.Core.AppData;

namespace Zero.ConfigManager.App.Infrastructure;

/// <summary>Parses the sandbox command-line options: <c>--data-root &lt;dir&gt;</c> and <c>--save-dir &lt;dir&gt;</c> (also <c>--name=value</c>).</summary>
public static class StartupOptions
{
    public const string Usage = "Options:\n  --data-root <folder>   keep settings, profiles, backups, logs and pending changes in this folder\n  --save-dir <folder>    use this tModLoader save folder (not remembered)";

    /// <summary>Returns the overrides, or null with <paramref name="error"/> set when the arguments are not understood.</summary>
    public static RuntimeOverrides? Parse(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        string? dataRoot = null, saveDir = null;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? inline = null;
            var eq = arg.IndexOf('=');
            if (arg.StartsWith("--", StringComparison.Ordinal) && eq > 0)
            {
                inline = arg[(eq + 1)..];
                arg = arg[..eq];
            }

            ref var target = ref dataRoot;
            switch (arg.ToLowerInvariant())
            {
                case "--data-root": break;
                case "--save-dir": target = ref saveDir; break;
                default:
                    error = $"Unknown option '{args[i]}'.";
                    return null;
            }

            var value = inline ?? (i + 1 < args.Count ? args[++i] : null);
            if (string.IsNullOrWhiteSpace(value) || value.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"{arg} needs a folder.";
                return null;
            }
            try { target = Path.GetFullPath(value.Trim().Trim('"')); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                error = $"{arg}: '{value}' is not a valid path.";
                return null;
            }
        }
        return new RuntimeOverrides(dataRoot, saveDir);
    }
}
