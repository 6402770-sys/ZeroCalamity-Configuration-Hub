using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

public class ServerConfigServiceTests
{
    private const string FileA = "ModA_ServerCfg.json";
    private const string FileB = "ModB_OtherCfg.json";

    // Compact registry in the exact format of Data/server-registry.json.
    private const string RegistryJson = """
    { "schemaVersion": 1, "configs": [
      { "mod": "ModA", "modDisplayName": "Mod A", "modVersion": "1.0", "type": "ServerCfg", "displayName": "Server", "fileName": "ModA_ServerCfg.json",
        "members": [
          { "path": "Flag", "type": "bool", "label": "Flag", "default": true },
          { "path": "Count", "type": "int", "label": "Count", "default": 5, "min": 1, "max": 10, "reload": true },
          { "path": "Mode", "type": "enum", "label": "Mode", "default": 1, "values": { "Off": 0, "On": 1, "Max": 2 } },
          { "path": "Items", "type": "unsupported", "label": "Items", "clr": "System.Collections.Generic.List`1[[System.String]]" },
          { "path": "Nested", "type": "object", "label": "Nested", "clr": "ModA.Nested" },
          { "path": "Nested.Inner", "type": "bool", "label": "Inner", "default": false }
        ] },
      { "mod": "ModB", "modDisplayName": "Mod B", "modVersion": "2.0", "type": "OtherCfg", "displayName": "Other", "fileName": "ModB_OtherCfg.json",
        "members": [ { "path": "Enabled", "type": "bool", "label": "Enabled", "default": true } ] }
    ] }
    """;

    private const string DesiredJson = """
    { "_meta": { "modpack": "T", "date": "2026-12-08", "modVersions": { "ModA": "1.0", "ModB": "2.0" } },
      "_reasons": { "ModA/ServerCfg": { "Flag": "Motivo de Flag.", "Count": "Motivo de Count." }, "ModB/OtherCfg": { "Enabled": "Motivo B." } },
      "ModA/ServerCfg": { "Flag": false, "Count": 7, "Nested.Inner": true },
      "ModB/OtherCfg": { "Enabled": false } }
    """;

    private sealed class Fx : IDisposable
    {
        public TxFixture Tx { get; } = new();
        public ModAvailability Availability { get; } = new();
        public ServerConfigService Service { get; }

        public Fx(string? desiredJson = null, ServerConfigDefinition? definition = null)
        {
            definition ??= ServerConfigDefinition.From(ServerRegistryFormat.Parse(RegistryJson), DesiredServerConfig.Parse(desiredJson ?? DesiredJson));
            Service = new ServerConfigService(definition, Tx.Environment, Tx.Tx, Availability);
        }

        public void SetInstalled(params string[] mods)
            => Availability.Update(new DiscoveryResult(null, null, null,
                mods.Select(m => new InstalledMod(m, true, false, "1.0", VersionSource.None, null, null, null)).ToList(), [], [], []));

        public void Dispose() => Tx.Dispose();
    }

    [Fact]
    public void Definition_Parses_And_ReasonsAreIgnoredByValidation()
    {
        using var fx = new Fx();
        Assert.True(fx.Service.Definition.IsValid);
        Assert.Equal("Motivo de Flag.", fx.Service.Definition.DefaultPreset.ReasonFor("ModA/ServerCfg", "Flag"));
        Assert.DoesNotContain("_reasons", fx.Service.Definition.DefaultPreset.Desired.Groups);
        Assert.Equal(4, fx.Service.Definition.DefaultPreset.Desired.Entries.Count);
    }

    [Fact]
    public void Plan_OnDefaults_ListsEveryDesiredKey_AndFilesToCreate()
    {
        using var fx = new Fx();
        var plan = fx.Service.Plan();

        Assert.Equal(4, plan.ChangeCount);
        Assert.Equal(2, plan.FileCount);
        Assert.Equal(2, plan.CreateCount);
        Assert.Equal(1, plan.ReloadCount);
        Assert.Equal(0, plan.ResetCount);
        Assert.False(plan.IsApplied);
        var a = plan.Configs.Single(c => c.Mod == "ModA");
        Assert.True(a.WillCreate);
        Assert.Equal("Mod A", a.ModDisplay);
        var flag = a.Changes.Single(c => c.Path == "Flag");
        Assert.Equal("On (default)", flag.CurrentText);
        Assert.Equal("Off", flag.DesiredText);
        Assert.Equal("Motivo de Flag.", flag.Reason);
        Assert.True(a.Changes.Single(c => c.Path == "Count").ReloadRequired);
        Assert.Null(a.Changes.Single(c => c.Path == "Nested.Inner").Reason);
        Assert.Empty(Directory.GetFiles(fx.Tx.ConfigsDir)); // planning writes nothing
    }

    [Fact]
    public async Task Apply_Then_Plan_HasNoDifferences()
    {
        using var fx = new Fx();
        var result = await fx.Service.ApplyAsync();

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal([FileA, FileB], result.ChangedFiles.Order());
        var a = JsonNode.Parse(fx.Tx.ReadText(FileA)!)!;
        Assert.False((bool)a["Flag"]!);
        Assert.Equal(7, (int)a["Count"]!);
        Assert.True((bool)a["Nested"]!["Inner"]!);
        var plan = fx.Service.Plan();
        Assert.Equal(0, plan.ChangeCount);
        Assert.True(plan.IsApplied);
        Assert.Equal(4, plan.AlreadyAsDesiredCount);

        var again = await fx.Service.ApplyAsync();
        Assert.True(again.IsSuccess);
        Assert.Empty(again.ChangedFiles);
        Assert.Single(await fx.Tx.Backups.ListAsync()); // nothing to do: no second backup
    }

    [Fact]
    public async Task Apply_PreservesUnknownProperties_AndResetsNonListedKnownOnes()
    {
        using var fx = new Fx();
        fx.Tx.WriteConfig(FileA, """{ "Mystery": { "keep": 1 }, "Mode": 2, "Items": [ "x" ], "Flag": false, "Count": 3 }""");

        var plan = fx.Service.Plan();
        var a = plan.Configs.Single(c => c.Mod == "ModA");
        Assert.Equal(["Count", "Items", "Mode", "Nested.Inner"], a.Changes.Select(c => c.Path).Order());
        Assert.True(a.Changes.Single(c => c.Path == "Mode").IsReset);
        Assert.Equal("Max", a.Changes.Single(c => c.Path == "Mode").CurrentText);
        Assert.Equal("On", a.Changes.Single(c => c.Path == "Mode").DesiredText);
        Assert.Equal("Not set by this preset; goes back to the mod's default.", a.Changes.Single(c => c.Path == "Mode").Reason);
        Assert.Single(a.AlreadyAsDesired, c => c.Path == "Flag");

        Assert.True((await fx.Service.ApplyAsync()).IsSuccess);
        var doc = JsonNode.Parse(fx.Tx.ReadText(FileA)!)!.AsObject();
        Assert.False(doc.ContainsKey("Mode"));
        Assert.False(doc.ContainsKey("Items"));
        Assert.Equal(1, (int)doc["Mystery"]!["keep"]!);
        Assert.Equal(7, (int)doc["Count"]!);
        Assert.Equal(0, fx.Service.Plan().ChangeCount);
    }

    [Fact]
    public async Task MissingMod_IsSkipped_AndNoFileIsCreatedForIt()
    {
        using var fx = new Fx();
        fx.SetInstalled("ModA");

        var plan = fx.Service.Plan();
        Assert.Equal(["ModB"], plan.SkippedMods);
        Assert.DoesNotContain(plan.Configs, c => c.Mod == "ModB");

        Assert.True((await fx.Service.ApplyAsync()).IsSuccess);
        Assert.NotNull(fx.Tx.ReadBytes(FileA));
        Assert.Null(fx.Tx.ReadBytes(FileB));
        Assert.True(fx.Service.Plan().IsApplied);
    }

    [Fact]
    public async Task Apply_IsBlockedWhileTheGameRuns_AndWritesNothing()
    {
        using var fx = new Fx();
        fx.Tx.Monitor.IsGameRunning = true;

        var result = await fx.Service.ApplyAsync();

        Assert.Equal(TransactionStatus.BlockedGameRunning, result.Status);
        Assert.Empty(Directory.GetFiles(fx.Tx.ConfigsDir));
        Assert.Equal(4, fx.Service.Plan().ChangeCount);
    }

    [Fact]
    public async Task CorruptFile_BlocksTheApply_AndIsNotTouched()
    {
        using var fx = new Fx();
        fx.Tx.WriteConfig(FileA, "{ not json");

        var plan = fx.Service.Plan();
        Assert.True(plan.HasProblems);
        var result = await fx.Service.ApplyAsync();

        Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
        Assert.Equal("{ not json", fx.Tx.ReadText(FileA));
        Assert.Null(fx.Tx.ReadBytes(FileB));
    }

    [Fact]
    public async Task BackupSet_RestoresTheServerFiles()
    {
        using var fx = new Fx();
        fx.Tx.WriteConfig(FileA, """{ "Count": 3, "Mystery": true }""");
        var before = fx.Tx.ReadBytes(FileA)!;

        var applied = await fx.Service.ApplyAsync();
        Assert.True(applied.IsSuccess);
        var set = (await fx.Tx.Backups.ListAsync()).Single();
        Assert.Equal("Server preset STANDARD", set.Reason);
        Assert.Equal(applied.BackupSetId, set.Id);

        var restored = await fx.Tx.Backups.RestoreSetAsync(set.Id);

        Assert.True(restored.IsSuccess, restored.ToString());
        Assert.Equal(before, fx.Tx.ReadBytes(FileA));
        Assert.Null(fx.Tx.ReadBytes(FileB)); // did not exist then
        Assert.Equal(2, fx.Service.Plan().FileCount);
    }

    // The 40-change desired state against the file the real folder had before it was applied.
    private const string OriginalImproveConfigs = """
    { "SuperVault": true, "SuperVoidVault": true, "SmartVoidVault": true, "GrabDistance": 5, "ExtraToolSpeed": 0.5,
      "ModifyPlayerPlaceSpeed": true, "NoConsume_SummonItem": true, "BedTimeRate": 80, "TownNPCGetTFIntoHouse": true,
      "TownNPCSpawnSpeed": 12, "NPCCoinDropRate": 8, "ModifyNPCHappiness": true, "SlimeExDrop": true, "LavalessLavaSlime": true,
      "TravellingMerchantStay": true, "AlchemyGrassGrowsFaster": true, "AlchemyGrassAlwaysBlooms": true, "PumpkinGrowsFaster": true,
      "LifeFruitGrowsFaster": true, "LifeFruitLimit": 30, "StaffOfRegenerationAutomaticPlanting": true, "BombsNotDamage": 1,
      "DisableNonPlayerBombsExplosions": 1, "ShakeTreeFruit": true, "GemTreeAlwaysDropGem": true, "MostTreeMin": 22, "MostTreeMax": 36,
      "PalmTreeMin": 22, "PalmTreeMax": 36, "GemTreeMin": 20, "GemTreeMax": 30, "BedOnlyOne": true }
    """;

    [Fact]
    public async Task EmbeddedDefinition_IsValid_AndGivesTheFortyReasonedChanges()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();
        Assert.True(definition.IsValid, string.Join("; ", definition.Errors));
        using var fx = new Fx(definition: definition);
        fx.Tx.WriteConfig("ImproveGame_ImproveConfigs.json", OriginalImproveConfigs);

        var plan = fx.Service.Plan();

        Assert.False(plan.HasProblems, string.Join("; ", plan.Problems));
        Assert.Equal(40, plan.ChangeCount);
        Assert.Equal(10, plan.FileCount);
        Assert.Equal(18, plan.ResetCount);
        Assert.Equal(9, plan.CreateCount);
        Assert.All(plan.Configs.SelectMany(c => c.Changes), c => Assert.False(string.IsNullOrWhiteSpace(c.Reason), c.Path));
        Assert.Contains(plan.Configs.SelectMany(c => c.Changes), c => c.Path == "BossFightLives" && !c.IsReset);

        Assert.True((await fx.Service.ApplyAsync()).IsSuccess);
        var after = fx.Service.Plan();
        Assert.Equal(0, after.ChangeCount);
        Assert.True(after.IsApplied);
    }
}
