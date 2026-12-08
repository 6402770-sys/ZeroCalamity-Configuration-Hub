namespace Zero.ConfigManager.Core.Process;

public sealed record ProcessInfo(string ProcessName, string? MainModulePath, string? MainWindowTitle);

/// <summary>Snapshot of running processes; abstracted so detection rules can be tested with fakes.</summary>
public interface IProcessProbe
{
    IReadOnlyList<ProcessInfo> Snapshot();
}
