using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Backups;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

public class BackupTests
{
    [Fact]
    public async Task CreateSet_WritesManifestAndCopies_AndRecordsMissingFiles()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var set = await fx.Backups.CreateSetAsync("Manual backup!", BackupKind.Manual, [Fixtures.ZoomFile, Fixtures.FancyLightingFile]);

        Assert.True(set.IsValid);
        Assert.Matches(@"^\d{8}-\d{6}-\d{3}_manual-backup$", set.Id);
        Assert.True(File.Exists(Path.Combine(set.DirectoryPath, "manifest.json")));
        var zoom = set.Files.Single(f => f.FileName == Fixtures.ZoomFile);
        Assert.True(zoom.Existed);
        Assert.Equal(64, zoom.Sha256!.Length);
        Assert.False(set.Files.Single(f => f.FileName == Fixtures.FancyLightingFile).Existed);
        Assert.Equal(BackupKind.Manual, (await fx.Backups.GetAsync(set.Id))!.Kind);
    }

    [Fact]
    public async Task SameMillisecondSets_GetUniqueIds()
    {
        using var fx = new TxFixture();
        var ids = new HashSet<string>();
        for (var i = 0; i < 5; i++) ids.Add((await fx.Backups.CreateSetAsync("same", BackupKind.Auto, [])).Id);
        Assert.Equal(5, ids.Count);
    }

    [Fact]
    public async Task TamperedCopy_MakesSetInvalid()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var set = await fx.Backups.CreateSetAsync("x", BackupKind.Manual, [Fixtures.ZoomFile]);
        File.WriteAllText(Path.Combine(set.DirectoryPath, "files", Fixtures.ZoomFile), "tampered");
        Assert.False(await fx.Backups.IsValidAsync(set.Id));
        var restore = await fx.Backups.RestoreSetAsync(set.Id);
        Assert.Equal(TransactionStatus.ValidationFailed, restore.Status);
        Assert.Equal("""{ "Zoom": 2 }""", fx.ReadText(Fixtures.ZoomFile));
    }

    [Fact]
    public async Task FullSnapshot_CoversAllRegistryFiles()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var set = await fx.Backups.CreateFullSnapshotAsync("full");
        Assert.Equal(BackupKind.Full, set.Kind);
        Assert.Equal(fx.Registry.ConfigFileNames.Count(), set.Files.Count);
    }

    [Fact]
    public async Task RestoreSet_RestoresContent_DeletesFilesThatDidNotExist_AndBacksUpCurrentState()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var snapshot = await fx.Backups.CreateSetAsync("before", BackupKind.Manual, [Fixtures.ZoomFile, Fixtures.FancyLightingFile]);

        // later: zoom changes, lighting file gets created
        Assert.True((await fx.Tx.ApplyAsync(
            [ConfigChange.Set(Fixtures.ZoomRef, JsonValue.Create(3)), ConfigChange.Set(Fixtures.Ref("UseBloom"), JsonValue.Create(true))], "change")).IsSuccess);
        Assert.True(File.Exists(fx.PathOf(Fixtures.FancyLightingFile)));
        var setsBefore = (await fx.Backups.ListAsync()).Count;

        var result = await fx.Backups.RestoreSetAsync(snapshot.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("""{ "Zoom": 2 }""", fx.ReadText(Fixtures.ZoomFile));
        Assert.False(File.Exists(fx.PathOf(Fixtures.FancyLightingFile))); // did not exist at backup time
        Assert.Equal(setsBefore + 1, (await fx.Backups.ListAsync()).Count); // current state backed up first
        Assert.NotEqual(snapshot.Id, result.BackupSetId);
    }

    [Fact]
    public async Task RestoreFile_RestoresOnlyThatFile()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": false }""");
        var snapshot = await fx.Backups.CreateSetAsync("before", BackupKind.Manual, [Fixtures.ZoomFile, Fixtures.FancyLightingFile]);
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 4 }""");
        fx.WriteConfig(Fixtures.FancyLightingFile, """{ "UseBloom": true }""");

        var result = await fx.Backups.RestoreFileAsync(snapshot.Id, Fixtures.ZoomFile);

        Assert.True(result.IsSuccess);
        Assert.Equal("""{ "Zoom": 2 }""", fx.ReadText(Fixtures.ZoomFile));
        Assert.Equal("""{ "UseBloom": true }""", fx.ReadText(Fixtures.FancyLightingFile));
        Assert.Equal(TransactionStatus.ValidationFailed, (await fx.Backups.RestoreFileAsync(snapshot.Id, "Other.json")).Status);
    }

    [Fact]
    public async Task RestoreFile_NonExistedFile_IsDeleted()
    {
        using var fx = new TxFixture();
        var snapshot = await fx.Backups.CreateSetAsync("empty", BackupKind.Manual, [Fixtures.ZoomFile]);
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 4 }""");
        Assert.True((await fx.Backups.RestoreFileAsync(snapshot.Id, Fixtures.ZoomFile)).IsSuccess);
        Assert.False(File.Exists(fx.PathOf(Fixtures.ZoomFile)));
    }

    [Fact]
    public async Task Restore_BlockedWhileGameRuns()
    {
        using var fx = new TxFixture();
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 2 }""");
        var snapshot = await fx.Backups.CreateSetAsync("x", BackupKind.Manual, [Fixtures.ZoomFile]);
        fx.WriteConfig(Fixtures.ZoomFile, """{ "Zoom": 4 }""");
        fx.Monitor.IsGameRunning = true;
        Assert.Equal(TransactionStatus.BlockedGameRunning, (await fx.Backups.RestoreSetAsync(snapshot.Id)).Status);
        Assert.Equal("""{ "Zoom": 4 }""", fx.ReadText(Fixtures.ZoomFile));
    }

    [Fact]
    public async Task LastValidSet_CannotBeDeleted()
    {
        using var fx = new TxFixture();
        var only = await fx.Backups.CreateSetAsync("only", BackupKind.Manual, []);
        Assert.Equal(BackupDeleteResult.RefusedLastValidSet, await fx.Backups.DeleteAsync(only.Id));
        var second = await fx.Backups.CreateSetAsync("second", BackupKind.Manual, []);
        Assert.Equal(BackupDeleteResult.Deleted, await fx.Backups.DeleteAsync(only.Id));
        Assert.Equal(BackupDeleteResult.RefusedLastValidSet, await fx.Backups.DeleteAsync(second.Id));
        Assert.Equal(BackupDeleteResult.NotFound, await fx.Backups.DeleteAsync("nope"));
        Assert.Equal(BackupDeleteResult.NotFound, await fx.Backups.DeleteAsync(".."));
    }

    [Fact]
    public async Task InvalidSet_CanBeDeletedEvenIfLast()
    {
        using var fx = new TxFixture();
        var set = await fx.Backups.CreateSetAsync("x", BackupKind.Manual, []);
        File.Delete(Path.Combine(set.DirectoryPath, "manifest.json"));
        Assert.False((await fx.Backups.ListAsync()).Single().IsValid);
        Assert.Equal(BackupDeleteResult.Deleted, await fx.Backups.DeleteAsync(set.Id));
    }

    [Fact]
    public async Task Prune_RemovesOldestAutoOnly_NeverManualOrNewestValid()
    {
        using var fx = new TxFixture();
        var manual = await fx.Backups.CreateSetAsync("m", BackupKind.Manual, []);
        var autos = new List<BackupSet>();
        for (var i = 0; i < 4; i++) autos.Add(await fx.Backups.CreateSetAsync($"a{i}", BackupKind.Auto, []));

        var removed = await fx.Backups.PruneAsync(2);

        var left = (await fx.Backups.ListAsync()).Select(s => s.Id).ToList();
        Assert.Equal(3, removed);          // manual stays even though it is the oldest
        Assert.Contains(manual.Id, left);
        Assert.Contains(autos[3].Id, left); // newest stays
        Assert.DoesNotContain(autos[0].Id, left);
        Assert.Equal(2, left.Count);
    }

    [Fact]
    public async Task Prune_NeverDeletesTheLastValidSet_EvenWithRetentionOne()
    {
        using var fx = new TxFixture();
        var bad = await fx.Backups.CreateSetAsync("bad", BackupKind.Auto, []);
        var good = await fx.Backups.CreateSetAsync("good", BackupKind.Auto, []);
        var newer = await fx.Backups.CreateSetAsync("newer-but-broken", BackupKind.Auto, []);
        File.Delete(Path.Combine(newer.DirectoryPath, "manifest.json"));

        await fx.Backups.PruneAsync(1);

        var left = await fx.Backups.ListAsync();
        Assert.Contains(left, s => s.Id == good.Id && s.IsValid);
    }
}
