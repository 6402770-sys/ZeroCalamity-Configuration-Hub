using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.App.Services;

/// <summary>Opens things in Explorer (kept behind an interface so view models stay testable).</summary>
public interface IShellService
{
    /// <summary>Opens a folder in Explorer; returns false when it does not exist or could not be opened.</summary>
    bool OpenFolder(string? path);
}

public sealed class ShellService(ILogger<ShellService> logger) : IShellService
{
    public bool OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return false;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            logger.LogWarning(ex, "Could not open folder {Path}", path);
            return false;
        }
    }
}
