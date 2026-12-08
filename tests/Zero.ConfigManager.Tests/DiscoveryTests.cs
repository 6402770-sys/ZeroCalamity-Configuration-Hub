using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Discovery;

namespace Zero.ConfigManager.Tests;

public class VdfAndSteamTests
{
    private const string TwoLibraries = """
        "libraryfolders"
        {
            // comment
            "0"
            {
                "path"      "C:\\Program Files (x86)\\Steam"
                "label"     ""
                "apps"      { "1281930" "123" "228980" "4" }
            }
            "1"
            {
                "path"      "D:\\SteamLibrary"
                "apps"      { "1281930" "99" }
            }
        }
        """;

    [Fact]
    public void Vdf_ParsesNestedObjectsAndEscapes()
    {
        var root = VdfParser.Parse(TwoLibraries);
        var libs = root["libraryfolders"]!;
        Assert.Equal(2, libs.Children.Count);
        Assert.Equal(@"C:\Program Files (x86)\Steam", libs["0"]!["path"]!.Value);
        Assert.Equal("123", libs["0"]!["apps"]!["1281930"]!.Value);
    }

    [Fact]
    public void Vdf_IsTolerantOfGarbageAndTruncation()
    {
        Assert.Empty(VdfParser.Parse("").Children);
        var truncated = VdfParser.Parse("\"a\" { \"b\" \"c\" ");
        Assert.Equal("c", truncated["a"]!["b"]!.Value);
        VdfParser.Parse("}}}{{{ \"x\" ");
    }

    [Fact]
    public void ParseLibraryFolders_ReadsNewAndOldFormats()
    {
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary"], SteamLocator.ParseLibraryFolders(TwoLibraries));
        var old = "\"LibraryFolders\" { \"TimeNextStatsReport\" \"123\" \"1\" \"E:\\\\Games\\\\Steam\" }";
        Assert.Equal([@"E:\Games\Steam"], SteamLocator.ParseLibraryFolders(old));
    }

    [Fact]
    public void FindLibraries_UsesRegistryRootAndVdf_Deduplicated()
    {
        using var t = new TempDir();
        var steam = t.Dir("Steam");
        var lib2 = t.Dir("Lib2");
        var vdf = $$"""
            "libraryfolders" {
              "0" { "path" "{{steam.Replace("\\", "\\\\")}}" }
              "1" { "path" "{{lib2.Replace("\\", "\\\\")}}" }
              "2" { "path" "{{lib2.ToUpperInvariant().Replace("\\", "\\\\")}}\\" }
              "3" { "path" "{{t.Combine("DoesNotExist").Replace("\\", "\\\\")}}" }
            }
            """;
        t.Write("Steam/steamapps/libraryfolders.vdf", vdf);
        var reg = new FakeRegistryReader();
        reg.Values[(RegistryRoot.CurrentUser, @"Software\Valve\Steam", "SteamPath")] = steam.Replace('\\', '/');

        var libs = new SteamLocator(reg, NullLogger<SteamLocator>.Instance).FindLibraries();

        Assert.Equal(2, libs.Count);
        Assert.Equal(steam, libs[0], ignoreCase: true);
        Assert.Equal(lib2, libs[1], ignoreCase: true);
    }

    [Fact]
    public void SteamRoot_FallsBackToHklm()
    {
        using var t = new TempDir();
        var steam = t.Dir("Steam");
        var reg = new FakeRegistryReader();
        reg.Values[(RegistryRoot.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")] = steam;
        Assert.Equal(steam, new SteamLocator(reg, NullLogger<SteamLocator>.Instance).FindSteamRoot());
        Assert.Null(new SteamLocator(new FakeRegistryReader(), NullLogger<SteamLocator>.Instance).FindSteamRoot());
    }

    [Fact]
    public void InstallLocator_PicksLibraryWithDll_AndHonoursManualOverride()
    {
        using var t = new TempDir();
        var lib1 = t.Dir("L1");
        var lib2 = t.Dir("L2");
        t.Write("L2/steamapps/common/tModLoader/tModLoader.dll", "x");
        var locator = new TmlInstallLocator(NullLogger<TmlInstallLocator>.Instance);

        var auto = locator.Locate(null, [lib1, lib2]);
        Assert.NotNull(auto);
        Assert.False(auto.IsManual);
        Assert.Equal(lib2, auto.LibraryPath, ignoreCase: true);

        t.Write("Manual/tModLoader.dll", "x");
        var manual = locator.Locate(t.Combine("Manual"), [lib1, lib2]);
        Assert.True(manual!.IsManual);
        Assert.Equal(t.Combine("Manual"), manual.InstallDir);

        // invalid manual path falls back to detection
        Assert.False(locator.Locate(t.Combine("Nope"), [lib1, lib2])!.IsManual);
        Assert.Null(locator.Locate(null, [lib1]));
    }
}

public class SaveDirAndTmodTests
{
    private static TmlSaveDirResolver Resolver(FakeUserFolders f) => new(f, NullLogger<TmlSaveDirResolver>.Instance);

    [Fact]
    public void OneDriveStyleDocuments_IsFound_WhenMyDocumentsHasNoData()
    {
        using var t = new TempDir();
        var local = t.Dir("Users", "me", "Documents");           // empty local Documents
        var oneDriveDocs = t.Dir("Users", "me", "OneDrive", "Documents", "My Games", "Terraria", "tModLoader");
        t.Dir("Users", "me", "OneDrive", "Documents", "My Games", "Terraria", "tModLoader", "ModConfigs");
        var folders = new FakeUserFolders { MyDocuments = local, UserProfile = t.Combine("Users", "me"), OneDrive = t.Combine("Users", "me", "OneDrive") };

        var found = Resolver(folders).Resolve();

        Assert.Equal(oneDriveDocs, found!.SaveDir);
        Assert.True(found.HasData);
        Assert.False(found.IsManual);
    }

    [Fact]
    public void PrefersCandidateWithData_OverEarlierEmptyOne()
    {
        using var t = new TempDir();
        var docs = t.Dir("Docs");
        t.Dir("Docs", "My Games", "Terraria", "tModLoader");                 // exists but empty
        var preview = t.Dir("Docs", "My Games", "Terraria", "tModLoader-preview");
        t.Write("Docs/My Games/Terraria/tModLoader-preview/Mods/enabled.json", "[]");

        Assert.Equal(preview, Resolver(new FakeUserFolders { MyDocuments = docs }).Resolve()!.SaveDir);
    }

    [Fact]
    public void FallsBackToEmptyExistingDir_AndNullWhenNothing()
    {
        using var t = new TempDir();
        var docs = t.Dir("Docs");
        Assert.Null(Resolver(new FakeUserFolders { MyDocuments = docs }).Resolve());
        var empty = t.Dir("Docs", "My Games", "Terraria", "tModLoader");
        var found = Resolver(new FakeUserFolders { MyDocuments = docs }).Resolve()!;
        Assert.Equal(empty, found.SaveDir);
        Assert.False(found.HasData);
    }

    [Fact]
    public void ManualOverride_WinsOverDetection()
    {
        using var t = new TempDir();
        var docs = t.Dir("Docs");
        t.Dir("Docs", "My Games", "Terraria", "tModLoader", "ModConfigs");
        var manual = t.Dir("Custom", "Save");
        var found = Resolver(new FakeUserFolders { MyDocuments = docs }).Resolve(manual)!;
        Assert.Equal(manual, found.SaveDir);
        Assert.True(found.IsManual);
        Assert.Equal(manual, Resolver(new FakeUserFolders { MyDocuments = docs }).GetCandidates(manual)[0]);
        Assert.False(Resolver(new FakeUserFolders { MyDocuments = docs }).Resolve(t.Combine("missing"))!.IsManual);
    }

    [Fact]
    public void TmodHeader_ReadsNameAndVersion_AndRejectsGarbage()
    {
        using var t = new TempDir();
        var path = TmodWriter.Write(t.Combine("FancyLighting.tmod"), "FancyLighting", "1.2.11");
        var h = TmodHeaderReader.TryRead(path);
        Assert.Equal("FancyLighting", h!.Name);
        Assert.Equal("1.2.11", h.Version);
        Assert.Equal("2025.08.3.1", h.TmlVersion);

        t.Write("bad.tmod", "NOPE");
        Assert.Null(TmodHeaderReader.TryRead(t.Combine("bad.tmod")));
        File.WriteAllBytes(t.Combine("trunc.tmod"), File.ReadAllBytes(path)[..100]);
        Assert.Null(TmodHeaderReader.TryRead(t.Combine("trunc.tmod")));
        Assert.Null(TmodHeaderReader.TryRead(t.Combine("missing.tmod")));
    }
}

public class ScannerAndDiscoveryTests
{
    private static InstalledModScanner Scanner() => new(NullLogger<InstalledModScanner>.Instance);

    [Fact]
    public void Scanner_ReadsEnabledLastLaunchedWorkshopAndLocal_WithVersionPriority()
    {
        using var t = new TempDir();
        var save = t.Dir("save");
        t.Write("save/Mods/enabled.json", """["FancyLighting","BetterZoom","LocalOnly"]""");
        t.Write("save/LastLaunchedMods.txt", "FancyLighting 1.2.10\nBetterZoom 1.0.0\n");
        var ws = t.Dir("ws");
        // two tML-version folders: highest one wins
        TmodWriter.Write(t.Combine("ws", "111", "2024.10", "FancyLighting.tmod"), "FancyLighting", "1.2.0");
        TmodWriter.Write(t.Combine("ws", "111", "2025.08", "FancyLighting.tmod"), "FancyLighting", "1.2.11");
        TmodWriter.Write(t.Combine("ws", "222", "BetterZoom.tmod"), "BetterZoom", "1.0.0");
        TmodWriter.Write(t.Combine("save", "Mods", "LocalOnly.tmod"), "LocalOnly", "0.1");
        TmodWriter.Write(t.Combine("ws", "333", "2025.08", "Disabled.tmod"), "Disabled", "3.0");

        var scan = Scanner().Scan(save, [ws]);

        Assert.True(scan.EnabledListFound);
        var fancy = scan.Find("FancyLighting")!;
        Assert.Equal("1.2.10", fancy.Version);                 // LastLaunched beats .tmod
        Assert.Equal(VersionSource.LastLaunched, fancy.VersionSource);
        Assert.Equal("1.2.11", fancy.TmodVersion);             // highest version folder
        Assert.True(fancy.IsEnabled);
        Assert.Equal("0.1", scan.Find("LocalOnly")!.Version);
        Assert.Equal(VersionSource.Tmod, scan.Find("LocalOnly")!.VersionSource);
        var disabled = scan.Find("Disabled")!;
        Assert.False(disabled.IsEnabled);
        Assert.True(disabled.HasTmodFile);
    }

    private sealed class Env : IDisposable
    {
        public TempDir T = new();
        public string Save = "";
        public string Lib = "";
        public StaticAppSettingsProvider Settings = new();
        public TmlEnvironment Environment = new();

        public Env()
        {
            Save = T.Dir("Docs", "My Games", "Terraria", "tModLoader");
            Lib = T.Dir("Steam");
            T.Write("Steam/steamapps/common/tModLoader/tModLoader.dll", "x");
            T.Write("Docs/My Games/Terraria/tModLoader/Mods/enabled.json", """["FancyLighting","BetterZoom"]""");
            T.Dir("Docs", "My Games", "Terraria", "tModLoader", "ModConfigs");
        }

        public DiscoveryService Service()
        {
            var reg = new FakeRegistryReader();
            reg.Values[(RegistryRoot.CurrentUser, @"Software\Valve\Steam", "SteamPath")] = Lib;
            return new DiscoveryService(
                new SteamLocator(reg, NullLogger<SteamLocator>.Instance),
                new TmlInstallLocator(NullLogger<TmlInstallLocator>.Instance),
                new TmlSaveDirResolver(new FakeUserFolders { MyDocuments = T.Combine("Docs") }, NullLogger<TmlSaveDirResolver>.Instance),
                Scanner(), Fixtures.Registry(), Settings, Environment, NullLogger<DiscoveryService>.Instance);
        }

        public void Dispose() => T.Dispose();
    }

    [Fact]
    public async Task Discovery_ReportsStatusVersionsFilesAndUnmanaged()
    {
        using var e = new Env();
        e.T.Write("Docs/My Games/Terraria/tModLoader/LastLaunchedMods.txt", "FancyLighting 1.2.12\n");
        var workshop = Path.Combine(e.Lib, "steamapps", "workshop", "content", "1281930");
        TmodWriter.Write(Path.Combine(workshop, "111", "2025.08", "FancyLighting.tmod"), "FancyLighting", "1.2.11");
        e.T.Write("Docs/My Games/Terraria/tModLoader/ModConfigs/FancyLighting_LightingConfig.json", "{ \"UseBloom\": true }");
        e.T.Write("Docs/My Games/Terraria/tModLoader/ModConfigs/BetterZoom_ZoomConfig.json", "{ broken");
        e.T.Write("Docs/My Games/Terraria/tModLoader/ModConfigs/SomeOtherMod_Config.json", "{}");

        var result = await e.Service().DiscoverAsync();

        Assert.Equal(Path.Combine(e.Lib, "steamapps", "common", "tModLoader"), result.InstallDir);
        Assert.Equal(e.Save, result.SaveDir);
        Assert.Equal(Path.Combine(e.Save, "ModConfigs"), result.ModConfigsDir);
        Assert.Equal(result.ModConfigsDir, e.Environment.ModConfigsDir);

        var fancy = result.Mods.Single(m => m.Mod.InternalName == "FancyLighting");
        Assert.Equal(ModStatus.Enabled, fancy.Status);
        Assert.Equal("1.2.12", fancy.InstalledVersion);       // LastLaunched precedence
        Assert.True(fancy.VersionMismatch);                    // tested 1.2.11
        Assert.Equal(ConfigFileState.Present, fancy.ConfigFiles.Single(c => c.Config.ClassName == "LightingConfig").State);
        Assert.Equal(ConfigFileState.Absent, fancy.ConfigFiles.Single(c => c.Config.ClassName == "OtherConfig").State);

        var zoom = result.Mods.Single(m => m.Mod.InternalName == "BetterZoom");
        Assert.Equal(ModStatus.Enabled, zoom.Status);          // enabled, no tmod found
        Assert.Equal(ConfigFileState.Corrupt, zoom.ConfigFiles.Single().State);

        Assert.Equal(["SomeOtherMod_Config.json"], result.UnmanagedFiles);
        Assert.Contains(result.Problems, p => p.Code == "VersionMismatch" && p.Message.Contains("Fancy Lighting"));
        Assert.Contains(result.Problems, p => p.Code == "ConfigCorrupt" && p.Severity == ProblemSeverity.Error);
        Assert.True(result.HasErrors);
    }

    [Fact]
    public async Task Discovery_MissingAndDisabledMods()
    {
        using var e = new Env();
        e.T.Write("Docs/My Games/Terraria/tModLoader/Mods/enabled.json", "[]");
        var workshop = Path.Combine(e.Lib, "steamapps", "workshop", "content", "1281930");
        TmodWriter.Write(Path.Combine(workshop, "222", "2025.08", "BetterZoom.tmod"), "BetterZoom", "1.0.0");

        var result = await e.Service().DiscoverAsync();

        Assert.Equal(ModStatus.Missing, result.Mods.Single(m => m.Mod.InternalName == "FancyLighting").Status);
        var zoom = result.Mods.Single(m => m.Mod.InternalName == "BetterZoom");
        Assert.Equal(ModStatus.InstalledDisabled, zoom.Status);
        Assert.False(zoom.VersionMismatch);
        Assert.Equal("1.0.0", zoom.InstalledVersion);
        Assert.Contains(result.Problems, p => p.Code == "ModMissing");
        Assert.Contains(result.Problems, p => p.Code == "ModDisabled");
    }

    [Fact]
    public async Task Discovery_NothingFound_GivesReadableProblems()
    {
        using var t = new TempDir();
        var service = new DiscoveryService(
            new SteamLocator(new FakeRegistryReader(), NullLogger<SteamLocator>.Instance),
            new TmlInstallLocator(NullLogger<TmlInstallLocator>.Instance),
            new TmlSaveDirResolver(new FakeUserFolders { MyDocuments = t.Combine("Docs") }, NullLogger<TmlSaveDirResolver>.Instance),
            Scanner(), Fixtures.Registry(), new StaticAppSettingsProvider(), new TmlEnvironment(), NullLogger<DiscoveryService>.Instance);

        var result = await service.DiscoverAsync();

        Assert.Null(result.InstallDir);
        Assert.Null(result.SaveDir);
        Assert.Contains(result.Problems, p => p.Code == "InstallNotFound" && p.Message.Contains("Steam"));
        Assert.Contains(result.Problems, p => p.Code == "SaveDirNotFound" && p.Severity == ProblemSeverity.Error);
        Assert.All(result.Mods, m => Assert.Equal(ModStatus.Missing, m.Status));
    }

    [Fact]
    public async Task Discovery_UsesManualDirs()
    {
        using var e = new Env();
        var manualSave = e.T.Dir("Elsewhere", "Save");
        e.T.Write("Elsewhere/Save/Mods/enabled.json", """["BetterZoom"]""");
        e.T.Write("Manual/tModLoader.dll", "x");
        e.Settings.Current = new AppSettings { ManualSaveDir = manualSave, ManualInstallDir = e.T.Combine("Manual") };

        var result = await e.Service().DiscoverAsync();

        Assert.Equal(manualSave, result.SaveDir);
        Assert.Equal(e.T.Combine("Manual"), result.InstallDir);
        Assert.Equal(ModStatus.Enabled, result.Mods.Single(m => m.Mod.InternalName == "BetterZoom").Status);
    }
}
