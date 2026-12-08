using Xunit;
using System.Text;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Extractor.ServerConfig;

namespace Zero.ConfigManager.Extractor.Tests;

public class ServerConfigValidationTests
{
    [Fact]
    public void Metadata_ComputesDefaultsRangesAndScopes()
    {
        using var fx = new ServerConfigFixture();
        var md = fx.Metadata();
        var cfg = md.Find("ModA/ServerCfg")!;
        Assert.True(cfg.IsServerSide);
        Assert.Equal(5L, cfg.Members["Count"].Default!.GetValue<long>());
        Assert.Equal(1L, cfg.Members["Mode"].Default!.GetValue<long>());
        Assert.Equal("A", cfg.Members["Choice"].Default!.GetValue<string>());
        Assert.True(cfg.Members["Nested"].IsContainer);
        Assert.True(cfg.Members.ContainsKey("Nested.Inner"));
        Assert.Equal(ServerValueKind.Unsupported, cfg.Members["Items"].Kind);
        // Los mods excluidos no se gestionan nunca.
        Assert.DoesNotContain(md.ManagedServerConfigs, c => c.Mod == "NoxusBoss");
        Assert.DoesNotContain(md.ManagedServerConfigs, c => !c.IsServerSide);
    }

    [Fact]
    public void Validate_AcceptsValidValues_AndCanonicalizesEnums()
    {
        using var fx = new ServerConfigFixture();
        var v = fx.Validate("""
            "ModA/ServerCfg": { "Flag": false, "Count": 10, "Speed": 2.5, "Mode": "Max", "Choice": "C", "Nested.Inner": true },
            "ModB/OtherCfg": { "Enabled": false }
            """);
        Assert.True(v.IsValid, string.Join("\n", v.Errors));
        var mode = v.Resolved["ModA/ServerCfg"].Single(r => r.Path == "Mode").Value;
        Assert.Equal(2L, mode.GetValue<long>()); // enum escrito como entero
    }

    [Theory]
    [InlineData("\"ModA/ClientCfg\": { \"Visual\": true }", "ClientSide")]
    [InlineData("\"ModA/Missing\": { \"Flag\": false }", "no existe esa config")]
    [InlineData("\"NoxusBoss/Cfg\": { \"X\": true }", "excluido")]
    [InlineData("\"ModA/ServerCfg\": { \"Nope\": 1 }", "la clave no existe")]
    [InlineData("\"ModA/ServerCfg\": { \"Flag\": 1 }", "true/false")]
    [InlineData("\"ModA/ServerCfg\": { \"Count\": 11 }", "máximo")]
    [InlineData("\"ModA/ServerCfg\": { \"Count\": 2.5 }", "entero")]
    [InlineData("\"ModA/ServerCfg\": { \"Speed\": 0.1 }", "mínimo")]
    [InlineData("\"ModA/ServerCfg\": { \"Choice\": \"Z\" }", "opción válida")]
    [InlineData("\"ModA/ServerCfg\": { \"Mode\": 7 }", "enum")]
    [InlineData("\"ModA/ServerCfg\": { \"Mode\": \"Turbo\" }", "enum")]
    [InlineData("\"ModA/ServerCfg\": { \"Count\": 5 }", "valor por defecto")]
    [InlineData("\"ModA/ServerCfg\": { \"Mode\": \"On\" }", "valor por defecto")]
    [InlineData("\"ModA/ServerCfg\": { \"Items\": [\"a\"] }", "no soportado")]
    [InlineData("\"ModA/ServerCfg\": { \"Nested\": { \"Inner\": true } }", "objeto")]
    [InlineData("\"ModA/ServerCfg\": 3", "objeto")]
    public void Validate_RejectsInvalidEntries(string groups, string expectedFragment)
    {
        using var fx = new ServerConfigFixture();
        var v = fx.Validate(groups);
        Assert.False(v.IsValid);
        Assert.Contains(v.Errors, e => e.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_RequiresMeta()
    {
        using var fx = new ServerConfigFixture();
        var v = DesiredServerConfig.FromJson((JsonObject)JsonNode.Parse("""{ "ModB/OtherCfg": { "Enabled": false } }""")!).Validate(fx.Metadata());
        Assert.Contains(v.Errors, e => e.Contains("_meta"));
    }

    [Fact]
    public void Validate_WarnsOnVersionMismatch()
    {
        using var fx = new ServerConfigFixture();
        var json = "{ \"_meta\": " + ServerConfigFixture.Meta("""{"ModA":"0.9","ModB":"2.0"}""") + ", \"ModA/ServerCfg\": { \"Flag\": false } }";
        var v = DesiredServerConfig.FromJson((JsonObject)JsonNode.Parse(json)!).Validate(fx.Metadata());
        Assert.True(v.IsValid);
        Assert.Contains(v.Warnings, w => w.Contains("ModA") && w.Contains("0.9"));
    }
}

public class ServerConfigPlannerTests
{
    [Fact]
    public void Plan_SetsResetsAndPreservesUnknownPropertiesAndOrder()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, """
            { "Unknown": 1, "Count": 7, "Flag": true, "Nested": { "Inner": true, "Other": 2 } }
            """);
        var v = fx.Validate("""
            "ModA/ServerCfg": { "Flag": false, "Mode": "Max" }
            """);
        var plan = ServerConfigPlanner.Build(fx.Metadata(), v, fx.ModConfigs).Single(p => p.FileName == ServerConfigFixture.ServerFile);

        Assert.True(plan.HasChanges);
        Assert.Contains(plan.Changes, c => c.Path == "Flag" && c.Kind == PropertyChangeKind.Set);
        Assert.Contains(plan.Changes, c => c.Path == "Mode" && c.Kind == PropertyChangeKind.Set);
        Assert.Contains(plan.Changes, c => c.Path == "Count" && c.Kind == PropertyChangeKind.Reset);
        Assert.Contains(plan.Changes, c => c.Path == "Nested.Inner" && c.Kind == PropertyChangeKind.Reset);

        var result = (JsonObject)JsonNode.Parse(plan.NewContent!)!;
        // Unmanaged properties keep their relative order and come first; the desired ones follow in the desired file's order.
        Assert.Equal(["Unknown", "Nested", "Flag", "Mode"], result.Select(kv => kv.Key).ToArray());
        Assert.Equal(2L, result["Mode"]!.GetValue<long>());
        Assert.Equal(2, result["Nested"]!["Other"]!.GetValue<int>());
        Assert.Null(result["Nested"]!["Inner"]);
        // Solo lectura: el archivo no cambia al planificar.
        Assert.Contains("\"Count\": 7", File.ReadAllText(Path.Combine(fx.ModConfigs, ServerConfigFixture.ServerFile)));
    }

    [Fact]
    public void Plan_CreatesMissingFileOnlyWhenNeeded()
    {
        using var fx = new ServerConfigFixture();
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate("""
            "ModB/OtherCfg": { "Enabled": false }
            """), fx.ModConfigs);
        Assert.True(plans.Single(p => p.FileName == ServerConfigFixture.OtherServerFile) is { Exists: false, HasChanges: true });
        Assert.False(plans.Single(p => p.FileName == ServerConfigFixture.ServerFile).HasChanges);
    }

    [Fact]
    public void Plan_RemovesEmptiedNestedObject_AndNeverTouchesCorruptFiles()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, """{ "Nested": { "Inner": true } }""");
        fx.WriteConfig(ServerConfigFixture.OtherServerFile, "{ not json");
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(""), fx.ModConfigs);
        var a = plans.Single(p => p.FileName == ServerConfigFixture.ServerFile);
        Assert.Equal("{}", Encoding.UTF8.GetString(a.NewContent!));
        var b = plans.Single(p => p.FileName == ServerConfigFixture.OtherServerFile);
        Assert.True(b.IsCorrupt);
        Assert.False(b.HasChanges);
    }
}

public class ServerConfigApplyRestoreTests
{
    private const string Groups = """
        "ModA/ServerCfg": { "Flag": false, "Mode": "Off" },
        "ModB/OtherCfg": { "Enabled": false }
        """;

    private const string OriginalA = "{\r\n  \"Count\": 9,\r\n  \"Custom\": \"keep\"\r\n}";

    [Fact]
    public void Apply_BacksUpWritesAndVerifies_ThenIsIdempotent()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var md = fx.Metadata();
        var plans = ServerConfigPlanner.Build(md, fx.Validate(Groups), fx.ModConfigs);

        var backup = fx.Applier().Apply(plans, fx.SaveDir, fx.ModConfigs, null);

        Assert.NotNull(backup);
        var manifest = ServerConfigApplier.ReadManifest(backup!);
        Assert.Equal("apply", manifest.Kind);
        Assert.Contains(manifest.Files, f => f.FileName == ServerConfigFixture.ServerFile && f.Existed);
        Assert.Contains(manifest.Files, f => f.FileName == ServerConfigFixture.OtherServerFile && !f.Existed);
        Assert.Equal(OriginalA, File.ReadAllText(Path.Combine(backup!, ServerConfigFixture.ServerFile)));

        var a = (JsonObject)JsonNode.Parse(fx.ReadConfig(ServerConfigFixture.ServerFile)!)!;
        Assert.Equal("keep", a["Custom"]!.GetValue<string>()); // propiedad desconocida conservada
        Assert.Null(a["Count"]);                                // restablecida al defecto
        Assert.False(a["Flag"]!.GetValue<bool>());
        Assert.Equal(0L, a["Mode"]!.GetValue<long>());          // enum como entero
        Assert.NotNull(fx.ReadConfig(ServerConfigFixture.OtherServerFile));

        // Segunda ejecución: nada que hacer.
        var again = ServerConfigPlanner.Build(md, fx.Validate(Groups), fx.ModConfigs);
        Assert.DoesNotContain(again, p => p.HasChanges);
        Assert.Null(fx.Applier().Apply(again, fx.SaveDir, fx.ModConfigs, null));
    }

    [Theory]
    [InlineData("tModLoader", null, null)]
    [InlineData("dotnet", null, "tModLoader v2025.1")]
    [InlineData("anything", "tml/tModLoader.dll", null)]
    public void Apply_RefusesWhileTModLoaderRuns(string name, string? modulePathUnderInstall, string? title)
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var module = modulePathUnderInstall is null ? null : Path.Combine(fx.Root, modulePathUnderInstall);
        var probe = new FakeProbe(new ProcessInfo(name, module, title));
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(Groups), fx.ModConfigs);

        var ex = Assert.Throws<ServerConfigException>(() => fx.Applier(probe).Apply(plans, fx.SaveDir, fx.ModConfigs, null));
        Assert.Equal(3, ex.ExitCode);
        Assert.Equal(OriginalA, Encoding.UTF8.GetString(fx.ReadConfig(ServerConfigFixture.ServerFile)!));
        Assert.Null(fx.ReadConfig(ServerConfigFixture.OtherServerFile));
        Assert.False(Directory.Exists(fx.BackupRoot));
    }

    [Fact]
    public void Apply_RollsBackEverythingOnFailure()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(Groups), fx.ModConfigs);
        var applier = fx.Applier();
        var writes = 0;
        applier.AfterFileWritten = _ => { if (++writes == 2) throw new IOException("fallo simulado"); };

        Assert.Throws<ServerConfigException>(() => applier.Apply(plans, fx.SaveDir, fx.ModConfigs, null));

        Assert.Equal(OriginalA, Encoding.UTF8.GetString(fx.ReadConfig(ServerConfigFixture.ServerFile)!));
        Assert.Null(fx.ReadConfig(ServerConfigFixture.OtherServerFile)); // el archivo creado se elimina
        Assert.Empty(Directory.GetFiles(fx.ModConfigs, "*.tmp"));
    }

    [Fact]
    public void Apply_DetectsConcurrentChange()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(Groups), fx.ModConfigs);
        fx.WriteConfig(ServerConfigFixture.ServerFile, "{ \"Count\": 3 }");

        Assert.Throws<ServerConfigException>(() => fx.Applier().Apply(plans, fx.SaveDir, fx.ModConfigs, null));
        Assert.Equal("{ \"Count\": 3 }", Encoding.UTF8.GetString(fx.ReadConfig(ServerConfigFixture.ServerFile)!));
    }

    [Fact]
    public void Restore_IsByteIdentical_DeletesCreatedFiles_AndBacksUpFirst()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var before = fx.ReadConfig(ServerConfigFixture.ServerFile)!;
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(Groups), fx.ModConfigs);
        var backup = fx.Applier().Apply(plans, fx.SaveDir, fx.ModConfigs, null)!;
        var applied = fx.ReadConfig(ServerConfigFixture.ServerFile)!;

        var pre = fx.Applier().Restore(backup, fx.SaveDir);

        Assert.Equal(before, fx.ReadConfig(ServerConfigFixture.ServerFile));
        Assert.Null(fx.ReadConfig(ServerConfigFixture.OtherServerFile));
        var preManifest = ServerConfigApplier.ReadManifest(pre);
        Assert.Equal("pre-restore", preManifest.Kind);
        Assert.Equal(applied, File.ReadAllBytes(Path.Combine(pre, ServerConfigFixture.ServerFile)));
        Assert.Contains(preManifest.Files, f => f.FileName == ServerConfigFixture.OtherServerFile && f.Existed);
    }

    [Fact]
    public void Restore_RefusesOtherSaveDirAndTamperedBackup()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, OriginalA);
        var plans = ServerConfigPlanner.Build(fx.Metadata(), fx.Validate(Groups), fx.ModConfigs);
        var backup = fx.Applier().Apply(plans, fx.SaveDir, fx.ModConfigs, null)!;

        Assert.Throws<ServerConfigException>(() => fx.Applier().Restore(backup, Path.Combine(fx.Root, "other")));
        File.WriteAllText(Path.Combine(backup, ServerConfigFixture.ServerFile), "{}");
        Assert.Throws<ServerConfigException>(() => fx.Applier().Restore(backup, null));
    }
}

public class ServerConfigCliTests
{
    [Fact]
    public void Cli_ValidatePlanApplyRestore_RoundTrip()
    {
        using var fx = new ServerConfigFixture();
        fx.WriteConfig(ServerConfigFixture.ServerFile, """{ "Count": 9 }""");
        var original = fx.ReadConfig(ServerConfigFixture.ServerFile)!;
        var desired = fx.WriteDesired("""
            "ModA/ServerCfg": { "Flag": false },
            "ModB/OtherCfg": { "Enabled": false }
            """);
        string[] common = ["--file", desired, "--extracted", fx.Extracted, "--save-dir", fx.SaveDir, "--backup-root", fx.BackupRoot];
        var probe = new FakeProbe();

        Assert.Equal(0, ServerConfigCli.Run(["validate", .. common], TextWriter.Null, probe));
        var planOut = new StringWriter();
        Assert.Equal(0, ServerConfigCli.Run(["plan", .. common], planOut, probe));
        Assert.Contains("[CREAR] " + ServerConfigFixture.OtherServerFile, planOut.ToString());
        Assert.Equal(original, fx.ReadConfig(ServerConfigFixture.ServerFile)); // plan es solo lectura

        Assert.Equal(0, ServerConfigCli.Run(["apply", .. common], TextWriter.Null, probe));
        var backup = Directory.GetDirectories(fx.BackupRoot).Single();
        Assert.Equal(0, ServerConfigCli.Run(["restore", backup, "--save-dir", fx.SaveDir, "--backup-root", fx.BackupRoot], TextWriter.Null, probe));
        Assert.Equal(original, fx.ReadConfig(ServerConfigFixture.ServerFile));
        Assert.Null(fx.ReadConfig(ServerConfigFixture.OtherServerFile));
    }

    [Fact]
    public void Cli_ReturnsErrorCodes()
    {
        using var fx = new ServerConfigFixture();
        var desired = fx.WriteDesired("""
            "ModA/ClientCfg": { "Visual": true }
            """);
        Assert.Equal(1, ServerConfigCli.Run(["validate", "--file", desired, "--extracted", fx.Extracted], TextWriter.Null, new FakeProbe()));
        Assert.Equal(2, ServerConfigCli.Run(["nope"], TextWriter.Null, new FakeProbe()));
        Assert.Equal(2, ServerConfigCli.Run([], TextWriter.Null, new FakeProbe()));
        var ok = fx.WriteDesired("""
            "ModB/OtherCfg": { "Enabled": false }
            """);
        var running = new FakeProbe(new ProcessInfo("tModLoader", null, null));
        Assert.Equal(3, ServerConfigCli.Run(["apply", "--file", ok, "--extracted", fx.Extracted, "--save-dir", fx.SaveDir,
            "--backup-root", fx.BackupRoot], TextWriter.Null, running));
    }

    [Fact]
    public void Cli_PresetOption_RejectsBadIds_AndFileWinsOverPreset()
    {
        using var fx = new ServerConfigFixture();
        var ok = fx.WriteDesired("""
            "ModB/OtherCfg": { "Enabled": false }
            """);
        var probe = new FakeProbe();
        var output = new StringWriter();

        Assert.Equal(2, ServerConfigCli.Run(["plan", "--preset", "..\\evil", "--extracted", fx.Extracted, "--save-dir", fx.SaveDir], output, probe));
        Assert.Equal(2, ServerConfigCli.Run(["validate", "--preset", "no-such-preset", "--extracted", fx.Extracted], output, probe));
        Assert.Contains("no-such-preset", output.ToString());
        // --file (a custom JSON) takes precedence over --preset.
        Assert.Equal(0, ServerConfigCli.Run(["validate", "--preset", "no-such-preset", "--file", ok, "--extracted", fx.Extracted], TextWriter.Null, probe));
    }

    [Fact]
    public void RepoPresets_ValidateAgainstTheExtractedMetadata_AndTheirIdsMatchTheFileNames()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "server-config", "presets"))) root = Path.GetDirectoryName(root);
        Assert.NotNull(root);
        var metadata = ServerMetadataLoader.Load(Path.Combine(root, "tools", "extracted"));
        var files = Directory.GetFiles(Path.Combine(root, "server-config", "presets"), "*.json");

        Assert.Equal(["challenge", "relaxed", "standard"], files.Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.Ordinal));
        foreach (var file in files)
        {
            var desired = DesiredServerConfig.Load(file);
            var validation = desired.Validate(metadata);
            Assert.True(validation.IsValid, $"{Path.GetFileName(file)}: {string.Join("; ", validation.Errors)}");
            Assert.Empty(validation.Warnings);
            Assert.Equal(Path.GetFileNameWithoutExtension(file), (string?)desired.Meta["id"]);
        }
    }
}
