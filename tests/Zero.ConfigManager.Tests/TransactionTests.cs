using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

public class TransactionTests
{
    private static ConfigChange Set(string key, JsonNode v) => ConfigChange.Set(Fixtures.Ref(key), v);

    [Fact]
    public async Task Apply_Success_WritesPreservesUnknownAndCreatesBackup()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "other": { "keep": true }, "UseBloom": false }""");

        var result = await fx.Tx.ApplyAsync(
            [Set("UseBloom", JsonValue.Create(true)), Set("Brightness", JsonValue.Create(0.35)), Set("distortConfigs.Available", JsonValue.Create(false))],
            "Test apply");

        Assert.Equal(TransactionStatus.Success, result.Status);
        Assert.Equal([Fixtures.FancyLightingFile], result.ChangedFiles);
        var doc = ModConfigDocument.Parse("x", fx.ReadText(Fixtures.FancyLightingFile)!);
        Assert.True((bool)doc.Get("UseBloom")!);
        Assert.True((bool)doc.Get("other.keep")!);
        Assert.False((bool)doc.Get("distortConfigs.Available")!);
        Assert.Contains("\"Brightness\": 0.35", fx.ReadText(Fixtures.FancyLightingFile));
        Assert.Equal(["other", "UseBloom", "Brightness", "distortConfigs"], doc.Root.Select(p => p.Key));

        var sets = await fx.Backups.ListAsync();
        var set = Assert.Single(sets);
        Assert.Equal(result.BackupSetId, set.Id);
        Assert.True(set.IsValid);
        Assert.Contains(set.Files, f => f.FileName == Fixtures.FancyLightingFile && f.Existed);
        Assert.Empty(fx.TmpFiles());
    }

    [Fact]
    public async Task Apply_CreatesMissingFile_AndBackupRecordsNonExistence()
    {
        using var fx = new TxFixture();
        var result = await fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(2))], "create");
        Assert.True(result.IsSuccess);
        Assert.NotNull(fx.ReadBytes(Fixtures.ZoomFile));
        var set = (await fx.Backups.ListAsync()).Single();
        Assert.False(set.Files.Single().Existed);
    }

    [Fact]
    public async Task Apply_MultiFile_WritesAll()
    {
        using var fx = new TxFixture();
        var result = await fx.Tx.ApplyAsync(
            [Set("UseBloom", JsonValue.Create(true)), ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(3))], "multi");
        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.ChangedFiles.Count);
    }

    [Fact]
    public async Task Apply_Remove_DeletesProperty_NoOpWhenAbsent()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": true, "keep": 1 }""");
        var r1 = await fx.Tx.ApplyAsync([ConfigChange.Remove(Fixtures.Ref("UseBloom"))], "reset");
        Assert.True(r1.IsSuccess);
        Assert.DoesNotContain("UseBloom", fx.ReadText(Fixtures.FancyLightingFile));
        Assert.Contains("keep", fx.ReadText(Fixtures.FancyLightingFile));

        var r2 = await fx.Tx.ApplyAsync([ConfigChange.Remove(Fixtures.Ref("UseBloom"))], "again");
        Assert.True(r2.IsSuccess);
        Assert.Empty(r2.ChangedFiles);
        Assert.Null(r2.BackupSetId); // nothing changed, no backup
    }

    [Fact]
    public async Task Apply_NoChangeNeeded_DoesNotRewriteFile()
    {
        using var fx = new TxFixture();
        const string original = """{"UseBloom":true}""";
        fx.WriteConfig(Fixtures.FancyLightingFile, original);
        var result = await fx.Tx.ApplyAsync([Set("UseBloom", JsonValue.Create(true))], "same");
        Assert.True(result.IsSuccess);
        Assert.Empty(result.ChangedFiles);
        Assert.Equal(original, fx.ReadText(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task Apply_WritingDefaultValue_IsAllowed()
    {
        using var fx = new TxFixture();
        var result = await fx.Tx.ApplyAsync([Set("ThreadCount", JsonValue.Create(-1))], "default");
        Assert.True(result.IsSuccess);
        Assert.Contains("-1", fx.ReadText(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task Apply_ValidationFailure_WritesNothing_AndNoBackup()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": false }""");
        var before = fx.ReadBytes(Fixtures.FancyLightingFile);
        var result = await fx.Tx.ApplyAsync(
            [Set("UseBloom", JsonValue.Create(true)), Set("ThreadCount", JsonValue.Create(99))], "bad");
        Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
        Assert.NotEmpty(result.Errors);
        Assert.Equal(before, fx.ReadBytes(Fixtures.FancyLightingFile));
        Assert.Empty(await fx.Backups.ListAsync());
    }

    [Fact]
    public async Task Apply_UnknownSetting_IsRejected()
    {
        using var fx = new TxFixture();
        var result = await fx.Tx.ApplyAsync(
            [ConfigChange.Set(new Core.Registry.SettingRef("FancyLighting", "LightingConfig", "Nope"), JsonValue.Create(1))], "x");
        Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
    }

    [Fact]
    public async Task Apply_CorruptFile_IsRefused_AndLeftUntouched()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, "{ broken");
        var before = fx.ReadBytes(Fixtures.FancyLightingFile);
        var result = await fx.Tx.ApplyAsync([Set("UseBloom", JsonValue.Create(true))], "x");
        Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Errors, e => e.Contains("not valid JSON"));
        Assert.Equal(before, fx.ReadBytes(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task Apply_BlockedWhileGameRuns_TouchesNothing()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": false }""");
        var before = fx.ReadBytes(Fixtures.FancyLightingFile);
        fx.Monitor.IsGameRunning = true;
        var result = await fx.Tx.ApplyAsync([Set("UseBloom", JsonValue.Create(true))], "x");
        Assert.Equal(TransactionStatus.BlockedGameRunning, result.Status);
        Assert.Equal(before, fx.ReadBytes(Fixtures.FancyLightingFile));
        Assert.Empty(await fx.Backups.ListAsync());
    }

    [Fact]
    public async Task Apply_FaultAfterSecondFile_RollsBackEverything()
    {
        using var fx = new TxFixture();
        const string lighting = """{ "UseBloom": false, "unknown": [1, 2] }""";
        fx.WriteConfig(Fixtures.FancyLightingFile, lighting);
        // BetterZoom file does not exist: rollback must delete it again.
        var lightingBefore = fx.ReadBytes(Fixtures.FancyLightingFile);
        var written = new List<string>();
        fx.Tx.AfterFileWritten = file =>
        {
            written.Add(file);
            if (written.Count == 2) throw new IOException("injected fault");
            return Task.CompletedTask;
        };

        var result = await fx.Tx.ApplyAsync(
            [Set("UseBloom", JsonValue.Create(true)), ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(2))], "fault");

        Assert.Equal(TransactionStatus.RolledBack, result.Status);
        Assert.Contains(result.Errors, e => e.Contains("injected fault"));
        Assert.Equal(lightingBefore, fx.ReadBytes(Fixtures.FancyLightingFile));
        Assert.Null(fx.ReadBytes(Fixtures.ZoomFile));
        Assert.Empty(fx.TmpFiles());
        Assert.NotNull(result.BackupSetId);
    }

    [Fact]
    public async Task Apply_FaultOnFirstFile_RestoresOriginalBytes()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, "{\n  \"Zoom\": 1.25,\n  \"extra\": \"\u00e9\"\n}");
        var before = fx.ReadBytes(Fixtures.ZoomFile);
        fx.Tx.AfterFileWritten = _ => throw new InvalidOperationException("boom");
        var result = await fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(3))], "fault");
        Assert.Equal(TransactionStatus.RolledBack, result.Status);
        Assert.Equal(before, fx.ReadBytes(Fixtures.ZoomFile));
        Assert.Empty(fx.TmpFiles());
    }

    [Fact]
    public async Task Apply_ReloadsFreshFromDisk_ExternalEditsAreKept()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": false }""");
        // The game/user edits the file after the app loaded it; the transaction must start from disk.
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": false, "addedExternally": 7 }""");
        var result = await fx.Tx.ApplyAsync([Set("UseBloom", JsonValue.Create(true))], "x");
        Assert.True(result.IsSuccess);
        Assert.Contains("addedExternally", fx.ReadText(Fixtures.FancyLightingFile));
    }

    [Fact]
    public async Task WriteRaw_RejectsNonRegistryNames_AndTraversal()
    {
        using var fx = new TxFixture();
        foreach (var name in new[] { "Evil.json", "..\\Evil.json", "FancyLighting_LightingConfig.nbt", "sub/x.json" })
        {
            var result = await fx.Tx.WriteRawAsync(new Dictionary<string, byte[]?> { [name] = [1] }, "x");
            Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
        }
        Assert.Empty(Directory.GetFiles(fx.ConfigsDir));
        Assert.False(File.Exists(Path.Combine(fx.Temp.Path, "save", "Evil.json")));
    }

    [Fact]
    public async Task WriteRaw_AllowsExtraNamesOnlyWhenListed()
    {
        using var fx = new TxFixture();
        var files = new Dictionary<string, byte[]?> { ["Legacy_Old.json"] = "{}"u8.ToArray() };
        Assert.Equal(TransactionStatus.ValidationFailed, (await fx.Tx.WriteRawAsync(files, "x")).Status);
        Assert.True((await fx.Tx.WriteRawAsync(files, "x", ["Legacy_Old.json"])).IsSuccess);
        Assert.Equal("{}", fx.ReadText("Legacy_Old.json"));
        // never non-json even when listed
        var bad = new Dictionary<string, byte[]?> { ["x.dll"] = [1] };
        Assert.Equal(TransactionStatus.ValidationFailed, (await fx.Tx.WriteRawAsync(bad, "x", ["x.dll"])).Status);
    }

    [Fact]
    public async Task WriteRaw_NullDeletes_AndBackupKeepsOriginal()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var result = await fx.Tx.WriteRawAsync(new Dictionary<string, byte[]?> { [Fixtures.ZoomFile] = null }, "delete");
        Assert.True(result.IsSuccess);
        Assert.False(File.Exists(fx.PathOf(Fixtures.ZoomFile)));
        var set = (await fx.Backups.ListAsync()).Single();
        Assert.True(set.Files.Single().Existed);
    }

    [Fact]
    public async Task Completed_EventIsRaised()
    {
        using var fx = new TxFixture();
        ConfigTransactionResult? seen = null;
        fx.Tx.Completed += (_, r) => seen = r;
        await fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(2))], "x");
        Assert.NotNull(seen);
        Assert.True(seen!.IsSuccess);
    }

    [Fact]
    public async Task AutoBackups_ArePrunedToRetention()
    {
        using var fx = new TxFixture();
        fx.Settings.Current = fx.Settings.Current with { BackupRetention = 3 };
        for (var i = 0; i < 6; i++)
            Assert.True((await fx.Tx.ApplyAsync([ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(1 + i * 0.5))], $"step {i}")).IsSuccess);
        Assert.Equal(3, (await fx.Backups.ListAsync()).Count);
    }
}
