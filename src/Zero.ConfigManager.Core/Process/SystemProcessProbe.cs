using System.ComponentModel;
using Diag = System.Diagnostics;

namespace Zero.ConfigManager.Core.Process;

/// <summary>
/// Real probe over System.Diagnostics. Access-denied / exited processes are swallowed. To keep the 2 s polling cheap,
/// the (expensive) main-module and window-title lookups are only done for processes that can be tModLoader:
/// names starting with dotnet, tModLoader or Terraria.
/// </summary>
public sealed class SystemProcessProbe : IProcessProbe
{
    public IReadOnlyList<ProcessInfo> Snapshot()
    {
        var result = new List<ProcessInfo>();
        Diag.Process[] processes;
        try { processes = Diag.Process.GetProcesses(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or PlatformNotSupportedException) { return result; }

        foreach (var p in processes)
        {
            using (p)
            {
                try
                {
                    var name = p.ProcessName;
                    string? path = null, title = null;
                    if (IsCandidate(name))
                    {
                        try { path = p.MainModule?.FileName; } catch (Exception e) when (IsBenign(e)) { }
                        try { title = p.MainWindowTitle; } catch (Exception e) when (IsBenign(e)) { }
                    }
                    result.Add(new ProcessInfo(name, path, title));
                }
                catch (Exception e) when (IsBenign(e)) { }
            }
        }
        return result;
    }

    private static bool IsCandidate(string name)
        => name.StartsWith("dotnet", StringComparison.OrdinalIgnoreCase)
           || name.StartsWith("tModLoader", StringComparison.OrdinalIgnoreCase)
           || name.StartsWith("Terraria", StringComparison.OrdinalIgnoreCase);

    private static bool IsBenign(Exception e)
        => e is Win32Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException;
}
