using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Discovery;

public enum ModStatus { Enabled, InstalledDisabled, Missing }

public enum ConfigFileState { Absent, Present, Corrupt }

public enum ProblemSeverity { Info, Warning, Error }

/// <summary>A user-readable finding. <c>Code</c> is stable for the UI/tests; <c>Message</c> is shown to the user.</summary>
public sealed record DiscoveryProblem(ProblemSeverity Severity, string Code, string Message, string? Subject = null);

public sealed record ConfigFileInfo(RegistryConfig Config, string FileName, string? FullPath, ConfigFileState State);

public sealed record ModStatusInfo(
    RegistryMod Mod,
    ModStatus Status,
    string? InstalledVersion,
    string TestedVersion,
    bool VersionMismatch,
    IReadOnlyList<ConfigFileInfo> ConfigFiles);

public sealed record DiscoveryResult(
    string? InstallDir,
    string? SaveDir,
    string? ModConfigsDir,
    IReadOnlyList<InstalledMod> InstalledMods,
    IReadOnlyList<ModStatusInfo> Mods,
    IReadOnlyList<string> UnmanagedFiles,
    IReadOnlyList<DiscoveryProblem> Problems)
{
    public bool HasErrors => Problems.Any(p => p.Severity == ProblemSeverity.Error);
}
