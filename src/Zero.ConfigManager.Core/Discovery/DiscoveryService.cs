using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Discovery;

/// <summary>Runs the whole discovery: Steam, tML install, save folder, installed mods, registry mod/config status.</summary>
public sealed class DiscoveryService(
    SteamLocator steam,
    TmlInstallLocator installLocator,
    TmlSaveDirResolver saveResolver,
    InstalledModScanner scanner,
    CompatibilityRegistry registry,
    IAppSettingsProvider settings,
    TmlEnvironment environment,
    ILogger<DiscoveryService> logger,
    RuntimeOverrides? overrides = null)
{
    /// <summary>Discovers everything and publishes the folders to the shared <see cref="TmlEnvironment"/>.</summary>
    public async Task<DiscoveryResult> DiscoverAsync(CancellationToken ct = default)
    {
        var result = await Task.Run(() => Discover(settings.Current, ct), ct).ConfigureAwait(false);
        environment.Set(result.InstallDir, result.SaveDir, result.ModConfigsDir);
        return result;
    }

    private DiscoveryResult Discover(AppSettings s, CancellationToken ct)
    {
        var problems = new List<DiscoveryProblem>();

        // Steam + tModLoader install
        var libraries = steam.FindLibraries().ToList();
        var install = installLocator.Locate(s.ManualInstallDir, libraries);
        if (!string.IsNullOrWhiteSpace(s.ManualInstallDir) && install is not { IsManual: true })
            problems.Add(new(ProblemSeverity.Warning, "ManualInstallInvalid",
                $"The tModLoader folder set in Settings ('{s.ManualInstallDir}') does not contain tModLoader.dll, so it was ignored."));
        if (install?.LibraryPath is { } lib && !libraries.Contains(lib, StringComparer.OrdinalIgnoreCase))
            libraries.Add(lib);
        if (install is null)
            problems.Add(new(ProblemSeverity.Warning, "InstallNotFound", libraries.Count == 0
                ? "Steam was not found, so the tModLoader install folder is unknown. Running-game detection is limited; you can set the folder in Settings."
                : "The tModLoader install folder was not found in your Steam libraries. Running-game detection is limited; you can set the folder in Settings."));

        // Save folder
        var forcedSave = overrides?.SaveDir;
        var manualSave = !string.IsNullOrWhiteSpace(forcedSave) ? forcedSave : s.ManualSaveDir;
        var save = saveResolver.Resolve(manualSave);
        if (!string.IsNullOrWhiteSpace(manualSave) && save is not { IsManual: true })
            problems.Add(new(ProblemSeverity.Warning, "ManualSaveInvalid", !string.IsNullOrWhiteSpace(forcedSave)
                ? $"The save folder given with --save-dir ('{manualSave}') does not exist, so it was ignored."
                : $"The save folder set in Settings ('{manualSave}') does not exist, so it was ignored."));
        string? configsDir = null;
        if (save is null)
        {
            problems.Add(new(ProblemSeverity.Error, "SaveDirNotFound",
                "The tModLoader save folder (Documents\\My Games\\Terraria\\tModLoader) was not found. Start tModLoader once, or set the folder in Settings."));
        }
        else
        {
            configsDir = Path.Combine(save.SaveDir, "ModConfigs");
            if (!save.HasData)
                problems.Add(new(ProblemSeverity.Warning, "SaveDirEmpty",
                    $"The save folder '{save.SaveDir}' has no ModConfigs or enabled mods yet. If you use another install, set the folder in Settings."));
            else if (!Directory.Exists(configsDir))
                problems.Add(new(ProblemSeverity.Info, "ModConfigsMissing",
                    "No mod configs have been saved yet; the folder will be created when you apply settings."));
        }

        // Installed mods
        var workshopRoots = libraries.Select(l => Path.Combine(l, "steamapps", "workshop", "content", SteamLocator.TmlAppId)).ToList();
        var scan = scanner.Scan(save?.SaveDir, workshopRoots, ct);
        foreach (var w in scan.Warnings) problems.Add(new(ProblemSeverity.Warning, "ScanWarning", w));
        if (save is not null && !scan.EnabledListFound)
            problems.Add(new(ProblemSeverity.Warning, "EnabledListMissing",
                "Mods\\enabled.json was not found, so enabled mods cannot be detected."));

        // Registry mods
        var mods = new List<ModStatusInfo>();
        foreach (var mod in registry.Mods)
        {
            ct.ThrowIfCancellationRequested();
            var installed = scan.Find(mod.InternalName);
            var status = installed is null || (!installed.IsEnabled && !installed.HasTmodFile)
                ? ModStatus.Missing
                : installed.IsEnabled ? ModStatus.Enabled : ModStatus.InstalledDisabled;
            var version = status == ModStatus.Missing ? null : installed?.Version;
            var mismatch = version is not null && !string.IsNullOrWhiteSpace(mod.TestedVersion)
                           && !InstalledModScanner.VersionsEqual(version, mod.TestedVersion);

            switch (status)
            {
                case ModStatus.Missing:
                    problems.Add(new(ProblemSeverity.Info, "ModMissing", $"{mod.DisplayName} is not installed; its settings are unavailable.", mod.InternalName));
                    break;
                case ModStatus.InstalledDisabled:
                    problems.Add(new(ProblemSeverity.Info, "ModDisabled", $"{mod.DisplayName} is installed but not enabled in tModLoader.", mod.InternalName));
                    break;
            }
            if (mismatch)
                problems.Add(new(ProblemSeverity.Warning, "VersionMismatch",
                    $"{mod.DisplayName} {version} is installed; this app was tested with {mod.TestedVersion}. Settings may differ.", mod.InternalName));

            var files = new List<ConfigFileInfo>();
            foreach (var config in mod.Configs)
            {
                var path = configsDir is null ? null : Path.Combine(configsDir, config.FileName);
                var state = ConfigFileState.Absent;
                if (path is not null && File.Exists(path))
                {
                    state = ConfigFileState.Present;
                    try
                    {
                        if (ModConfigDocument.Load(path).IsCorrupt)
                        {
                            state = ConfigFileState.Corrupt;
                            problems.Add(new(ProblemSeverity.Error, "ConfigCorrupt",
                                $"{config.FileName} is not valid JSON. It will not be changed; fix it or restore a backup.", config.FileName));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        logger.LogWarning(ex, "Could not read {File}", path);
                    }
                }
                files.Add(new ConfigFileInfo(config, config.FileName, path, state));
            }
            mods.Add(new ModStatusInfo(mod, status, version, mod.TestedVersion, mismatch, files));
        }

        // Unmanaged files
        var unmanaged = new List<string>();
        if (configsDir is not null && Directory.Exists(configsDir))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(configsDir, "*.json"))
                {
                    var name = Path.GetFileName(file);
                    if (!registry.IsRegistryFileName(name)) unmanaged.Add(name);
                }
                unmanaged.Sort(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Could not list {Dir}", configsDir);
            }
        }

        logger.LogInformation("Discovery: install={Install} save={Save} mods={Mods} problems={Problems}",
            install?.InstallDir, save?.SaveDir, mods.Count, problems.Count);
        return new DiscoveryResult(install?.InstallDir, save?.SaveDir, configsDir, scan.Mods, mods, unmanaged, problems);
    }
}
