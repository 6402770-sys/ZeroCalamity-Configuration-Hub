using System.Text.Json.Nodes;
using Xunit;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Tests;

/// <summary>RELAXED / STANDARD / CHALLENGE: the embedded presets validate, switch deterministically and respect the modpack's hard rules.</summary>
public class ServerPresetTests
{
    private const string ImproveFile = "ImproveGame_ImproveConfigs.json";
    private const string DmFile = "DefinitiveMultiplayer_ServerConfig.json";

    // The ImproveGame file as the real folder had it before any preset was applied, plus an unknown property that must survive.
    private const string OriginalImprove = """
    { "SuperVault": true, "GrabDistance": 5, "NoConsume_SummonItem": true, "BedTimeRate": 80, "TownNPCSpawnSpeed": 12,
      "NPCCoinDropRate": 8, "LifeFruitLimit": 30, "BedOnlyOne": true, "UnknownFromAnotherVersion": { "keep": [1, 2, 3] } }
    """;

    private sealed class Fx : IDisposable
    {
        public TxFixture Tx { get; } = new();
        public ServerConfigDefinition Definition { get; } = ServerConfigDefinition.LoadEmbedded();
        public ServerConfigService Service { get; }

        public Fx()
        {
            Service = new ServerConfigService(Definition, Tx.Environment, Tx.Tx, new ModAvailability());
            Tx.WriteConfig(ImproveFile, OriginalImprove);
            Tx.WriteConfig(DmFile, """{ "BossFightLives": 2, "Mystery": "x" }""");
        }

        /// <summary>Every file of the ModConfigs folder (name to bytes), ordered by name.</summary>
        public SortedDictionary<string, byte[]> Snapshot()
            => new(Directory.GetFiles(Tx.ConfigsDir, "*.json").ToDictionary(p => Path.GetFileName(p), File.ReadAllBytes), StringComparer.OrdinalIgnoreCase);

        public void Dispose() => Tx.Dispose();
    }

    private static readonly string[] Ids = ["relaxed", "standard", "challenge"];

    [Fact]
    public void EmbeddedPresets_Validate_AndAreInPageOrder()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();

        Assert.True(definition.IsValid, string.Join("; ", definition.Errors));
        Assert.Equal(Ids, definition.Presets.Select(p => p.Id));
        Assert.Equal(["RELAXED", "STANDARD", "CHALLENGE"], definition.Presets.Select(p => p.Name));
        Assert.Equal([3, 2, 1], definition.Presets.Select(p => p.ComfortLevel));
        Assert.All(definition.Presets, p =>
        {
            Assert.True(p.IsValid, p.Id);
            Assert.False(string.IsNullOrWhiteSpace(p.Description), p.Id);
            Assert.False(string.IsNullOrWhiteSpace(p.Intent), p.Id);
            Assert.True(p.Validation.Resolved.Values.Sum(v => v.Count) > 20, p.Id);
        });
        Assert.Equal("standard", definition.DefaultPreset.Id);
    }

    [Fact]
    public void EveryChangedKey_HasASpanishReason_InEveryPreset()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();
        foreach (var preset in definition.Presets)
        {
            if (preset.Id == "standard") continue; // STANDARD keeps the reasons it always had (kept values have none)
            foreach (var e in preset.Desired.Entries)
                Assert.False(string.IsNullOrWhiteSpace(preset.ReasonFor(e.Group, e.Path)), $"{preset.Id}: {e.Group} :: {e.Path}");
        }
    }

    [Fact]
    public void Standard_IsTheUnchangedDecidedState()
    {
        var standard = ServerConfigDefinition.LoadEmbedded().FindPreset("standard")!;
        var values = standard.Desired.Entries.ToDictionary(e => $"{e.Group}::{e.Path}", e => e.Value!.ToJsonString());

        Assert.Equal(36, values.Count);
        Assert.Equal("6", values["DefinitiveMultiplayer/ServerConfig::BossFightLives"]);
        Assert.Equal("100", values["ImproveGame/ImproveConfigs::NoConsume_PotionRequirement"]);
        Assert.Equal("\"Disabled\"", values["miningcracks_take_on_luiafk/LuiAFKConfig::harvesterAvailability"]);
        Assert.Equal("600", values["OreExcavator/OreExcavatorConfig_Server::recursionLimit"]);
        Assert.Equal("0", values["miningcracks_take_on_luiafk/LuiAFKConfig::rangerAmmo"]);
        Assert.Equal("true", values["NoFishingQuests/Config::useCustomCurrency"]);
        Assert.Equal("\"ResetFish\"", values["ImproveGame/ImproveConfigs::NoCD_FishermanQuest"]);
    }

    [Theory]
    [InlineData("relaxed")]
    [InlineData("standard")]
    [InlineData("challenge")]
    public async Task EachPreset_PlanApplyReplan_EndsWithZeroDifferences_AndIsDetectedActive(string id)
    {
        using var fx = new Fx();
        var preset = fx.Definition.FindPreset(id)!;

        var plan = fx.Service.Plan(id);
        Assert.False(plan.HasProblems, string.Join("; ", plan.Problems));
        Assert.True(plan.ChangeCount > 0);
        Assert.Null(fx.Service.DetectActive());

        var result = await fx.Service.ApplyAsync(id);
        Assert.True(result.IsSuccess, result.ToString());

        var again = fx.Service.Plan(id);
        Assert.Equal(0, again.ChangeCount);
        Assert.True(again.IsApplied);
        Assert.Equal(id, fx.Service.DetectActive());
        var set = (await fx.Tx.Backups.ListAsync()).Single();
        Assert.Equal($"Server preset {preset.Name}", set.Reason);
        Assert.Equal(ServerConfigService.BackupReasonFor(preset), set.Reason);

        // The other presets now show differences and none of them is "active".
        foreach (var other in Ids.Where(o => o != id))
            Assert.True(fx.Service.Plan(other).ChangeCount > 0, $"{other} must differ from {id}");
        var improve = JsonNode.Parse(fx.Tx.ReadText(ImproveFile)!)!.AsObject();
        Assert.Equal(1, (int)improve["UnknownFromAnotherVersion"]!["keep"]![0]!); // unknown properties survive every preset
        Assert.Equal("x", (string)JsonNode.Parse(fx.Tx.ReadText(DmFile)!)!["Mystery"]!);
    }

    [Fact]
    public void AllPresets_ManageTheSameSetOfConfigs()
    {
        using var fx = new Fx();
        var managed = fx.Service.ManagedFileNames.Order(StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var id in Ids)
        {
            var files = fx.Service.Plan(id).FilePlans.Select(f => f.FileName).Order(StringComparer.OrdinalIgnoreCase).ToList();
            Assert.Equal(managed, files);
        }
        // Every group a preset lists belongs to that managed set (and to a ServerSide config).
        var keys = fx.Definition.Metadata.ManagedServerConfigs.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var preset in fx.Definition.Presets)
            Assert.All(preset.Desired.Groups, g => Assert.Contains(g, keys));
    }

    [Fact]
    public async Task SwitchingRelaxedChallengeStandard_EndsByteIdenticalToApplyingStandardDirectly()
    {
        using var direct = new Fx();
        using var switched = new Fx();
        Assert.Equal(direct.Snapshot().Keys, switched.Snapshot().Keys);

        Assert.True((await direct.Service.ApplyAsync("standard")).IsSuccess);
        Assert.True((await switched.Service.ApplyAsync("relaxed")).IsSuccess);
        Assert.True((await switched.Service.ApplyAsync("challenge")).IsSuccess);
        Assert.True((await switched.Service.ApplyAsync("standard")).IsSuccess);

        var a = direct.Snapshot();
        var b = switched.Snapshot();
        Assert.Equal(a.Keys, b.Keys);
        foreach (var (name, bytes) in a)
            Assert.True(bytes.SequenceEqual(b[name]), $"{name} differs after switching presets:\n{System.Text.Encoding.UTF8.GetString(bytes)}\n---\n{System.Text.Encoding.UTF8.GetString(b[name])}");
        Assert.Equal("standard", switched.Service.DetectActive());
    }

    [Fact]
    public void KeysShareOneRelativeOrder_AcrossPresets()
    {
        // The deterministic file order (see ServerConfigPlanner) relies on every preset listing shared keys in the same relative order.
        var definition = ServerConfigDefinition.LoadEmbedded();
        foreach (var group in definition.Presets.SelectMany(p => p.Desired.Groups).Distinct())
        {
            var orders = definition.Presets
                .Select(p => p.Desired.Entries.Where(e => e.Group == group).Select(e => e.Path).ToList())
                .Where(o => o.Count > 1).ToList();
            foreach (var a in orders)
                foreach (var b in orders)
                {
                    var shared = a.Intersect(b).ToList();
                    Assert.Equal(shared, b.Where(shared.Contains).ToList());
                }
        }
    }

    [Fact]
    public async Task SwitchingBetweenEveryPair_AlwaysEndsInTheTargetPreset()
    {
        using var fx = new Fx();
        foreach (var from in Ids)
            foreach (var to in Ids)
            {
                Assert.True((await fx.Service.ApplyAsync(from)).IsSuccess);
                Assert.True((await fx.Service.ApplyAsync(to)).IsSuccess);
                Assert.Equal(0, fx.Service.Plan(to).ChangeCount);
                Assert.Equal(to, fx.Service.DetectActive());
            }
    }

    [Fact]
    public async Task DetectActive_IsNull_WhenOneKeyIsEdited_AndAfterwardsFollowsTheRepair()
    {
        using var fx = new Fx();
        Assert.True((await fx.Service.ApplyAsync("challenge")).IsSuccess);
        Assert.Equal("challenge", fx.Service.DetectActive());

        var improve = JsonNode.Parse(fx.Tx.ReadText(ImproveFile)!)!.AsObject();
        improve["GrabDistance"] = 9; // a manual tweak: no preset matches any more
        fx.Tx.WriteConfig(ImproveFile, improve.ToJsonString());
        Assert.Null(fx.Service.DetectActive());
        Assert.Equal(1, fx.Service.Plan("challenge").ChangeCount);

        Assert.True((await fx.Service.ApplyAsync("challenge")).IsSuccess);
        Assert.Equal("challenge", fx.Service.DetectActive());
    }

    [Fact]
    public async Task UnknownPreset_IsRefused_AndWritesNothing()
    {
        using var fx = new Fx();
        var before = fx.Snapshot();

        var plan = fx.Service.Plan("nope");
        var result = await fx.Service.ApplyAsync("nope");

        Assert.True(plan.HasProblems);
        Assert.Equal(TransactionStatus.ValidationFailed, result.Status);
        Assert.Equal(before.Count, fx.Snapshot().Count);
        Assert.Empty(await fx.Tx.Backups.ListAsync());
    }

    [Fact]
    public void CorruptFile_MakesEveryPlanReportAProblem_AndNoPresetIsActive()
    {
        using var fx = new Fx();
        fx.Tx.WriteConfig("FancyWhips_FancyWhipsConfig.json", "{ broken");

        Assert.All(fx.Service.PlanAll().Values, p => Assert.True(p.HasProblems));
        Assert.Null(fx.Service.DetectActive());
    }

    // ------------------------------------------------------------------ hard rules

    /// <summary>Whole configs no preset may list at all (world generation, the Calamity server spine, money rates).</summary>
    private static readonly string[] ForbiddenConfigs =
    [
        "AdvancedWorldGen/WorldgenSettings", "HighTrees/HigherTreesConfig", "CalamityMod/CalamityServerConfig", "BetterTaxes/BetterTaxesConfig",
    ];

    /// <summary>Single keys no preset may list: world generation, loot probabilities, enemy/boss health and damage, difficulty, shortcut shops.</summary>
    private static readonly (string Group, string Key)[] ForbiddenKeys =
    [
        // world generation / secret seeds / tree heights
        ("Fargowiltas/FargoServerConfig", "Halloween"), ("Fargowiltas/FargoServerConfig", "Christmas"), ("Fargowiltas/FargoServerConfig", "DrunkWorld"),
        ("Fargowiltas/FargoServerConfig", "BeeWorld"), ("Fargowiltas/FargoServerConfig", "WorthyWorld"), ("Fargowiltas/FargoServerConfig", "CelebrationWorld"),
        ("Fargowiltas/FargoServerConfig", "ConstantWorld"), ("Fargowiltas/FargoServerConfig", "NoTrapsWorld"), ("Fargowiltas/FargoServerConfig", "RemixWorld"),
        ("Fargowiltas/FargoServerConfig", "ZenithWorld"),
        ("ImproveGame/ImproveConfigs", "MostTreeMin"), ("ImproveGame/ImproveConfigs", "MostTreeMax"), ("ImproveGame/ImproveConfigs", "PalmTreeMin"),
        ("ImproveGame/ImproveConfigs", "PalmTreeMax"), ("ImproveGame/ImproveConfigs", "GemTreeMin"), ("ImproveGame/ImproveConfigs", "GemTreeMax"),
        // loot probabilities, money and shop prices
        ("ImproveGame/ImproveConfigs", "NPCCoinDropRate"), ("ImproveGame/ImproveConfigs", "SlimeExDrop"), ("ImproveGame/ImproveConfigs", "ShakeTreeFruit"),
        ("ImproveGame/ImproveConfigs", "GemTreeAlwaysDropGem"), ("ImproveGame/ImproveConfigs", "BannerRequirement"),
        ("ImproveGame/ImproveConfigs", "ModifyNPCHappiness"), ("ImproveGame/ImproveConfigs", "NPCHappiness"),
        ("ImproveGame/ImproveConfigs", "TravellingMerchantStay"), ("ImproveGame/ImproveConfigs", "LifeFruitGrowsFaster"),
        ("ImproveGame/ImproveConfigs", "LifeFruitLimit"), ("ImproveGame/ImproveConfigs", "NoConsume_SummonItem"),
        ("OreExcavator/OreExcavatorConfig_Server", "oreMultiplier"), ("OreExcavator/OreExcavatorConfig_Server", "creativeMode"),
        ("CalValEX/CalValEXConfig", "DisableVanityDrops"), ("AutoTrash/AutoTrashServerConfig", "SellValue"),
        // enemy / boss health, damage and fight rules; spawn rates
        ("Fargowiltas/FargoServerConfig", "EnemyHealth"), ("Fargowiltas/FargoServerConfig", "BossHealth"),
        ("Fargowiltas/FargoServerConfig", "EnemyDamage"), ("Fargowiltas/FargoServerConfig", "BossDamage"),
        ("DefinitiveMultiplayer/ServerConfig", "BossFightDamageMultiplier"), ("DefinitiveMultiplayer/ServerConfig", "BossFightDamageDealtMultiplier"),
        ("DefinitiveMultiplayer/ServerConfig", "BossFightBossHealthMultiplier"), ("DefinitiveMultiplayer/ServerConfig", "BossFightTeamLives"),
        ("DefinitiveMultiplayer/ServerConfig", "SharedHealthEnabled"), ("DefinitiveMultiplayer/ServerConfig", "MarkedEnabled"),
        ("DefinitiveMultiplayer/ServerConfig", "HotPotatoEnabled"), ("DefinitiveMultiplayer/ServerConfig", "PlayerSwapEnabled"),
        ("ImproveGame/ImproveConfigs", "SpawnRateMaxValue"), ("ImproveGame/ImproveConfigs", "SpawnRateMinValue"),
        ("ImproveGame/ImproveConfigs", "LongerExpertDebuff"),
    ];

    [Fact]
    public void HardRules_NoPresetTouchesWorldGenLootOrDifficulty()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();

        // The deny-list is compiled from the registry: every entry must exist there (so it cannot rot after a mod update).
        foreach (var cfg in ForbiddenConfigs) Assert.NotNull(definition.Metadata.Find(cfg));
        foreach (var (group, key) in ForbiddenKeys)
            Assert.True(definition.Metadata.Find(group)?.Members.ContainsKey(key) == true, $"{group} :: {key} is not in the registry");

        foreach (var preset in definition.Presets)
        {
            foreach (var cfg in ForbiddenConfigs)
                Assert.DoesNotContain(preset.Desired.Entries, e => e.Group == cfg);
            foreach (var (group, key) in ForbiddenKeys)
                Assert.DoesNotContain(preset.Desired.Entries, e => e.Group == group && e.Path == key);
        }
    }

    [Fact]
    public void HardRules_FixedValuesInEveryPreset()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();
        foreach (var preset in definition.Presets)
        {
            Assert.Equal("false", preset.ValueFor("UsefulNPCs/UsefulConfig", "martian")?.ToJsonString());
            Assert.Equal("false", preset.ValueFor("UsefulNPCs/UsefulConfig", "oldChampion")?.ToJsonString());
            Assert.Equal("false", preset.ValueFor("ImproveGame/ImproveConfigs", "WorldFeaturePanel")?.ToJsonString()); // secret-seed panel
            Assert.Equal("false", preset.ValueFor("ImproveGame/ImproveConfigs", "NoBiomeSpread")?.ToJsonString());   // evil spread allowed
            Assert.Equal("6", preset.ValueFor("DefinitiveMultiplayer/ServerConfig", "BossFightLives")?.ToJsonString()); // Vanilla lives: a lives cap adds difficulty
            Assert.Equal("\"Disabled\"", preset.ValueFor("miningcracks_take_on_luiafk/LuiAFKConfig", "harvesterAvailability")?.ToJsonString()); // no AFK loot
            Assert.Equal("false", preset.ValueFor("miningcracks_take_on_luiafk/LuiAFKConfig", "manaEnable")?.ToJsonString());
            Assert.Equal("\"Disabled\"", preset.ValueFor("miningcracks_take_on_luiafk/LuiAFKConfig", "vanillaPotionsEnable")?.ToJsonString());
        }
    }

    [Fact]
    public void ComfortOrdering_HoldsForTheNumericKnobs()
    {
        var definition = ServerConfigDefinition.LoadEmbedded();
        double Effective(string id, string group, string key)
        {
            var preset = definition.FindPreset(id)!;
            var node = preset.ValueFor(group, key) ?? definition.Metadata.Find(group)!.Members[key].Default;
            return double.Parse(node!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
        }

        foreach (var (group, key) in new[]
                 {
                     ("ImproveGame/ImproveConfigs", "GrabDistance"), ("ImproveGame/ImproveConfigs", "ExtraToolSpeed"),
                     ("ImproveGame/ImproveConfigs", "BedTimeRate"), ("OreExcavator/OreExcavatorConfig_Server", "recursionLimit"),
                     ("miningcracks_take_on_luiafk/LuiAFKConfig", "rangerAmmo"), ("miningcracks_take_on_luiafk/LuiAFKConfig", "thrownAmmo"),
                 })
        {
            var (r, s, c) = (Effective("relaxed", group, key), Effective("standard", group, key), Effective("challenge", group, key));
            Assert.True(r >= s && s >= c, $"{key}: relaxed {r}, standard {s}, challenge {c}");
        }
        // The infinite-potion threshold goes the other way: lower = more comfortable.
        var (rp, sp, cp) = (Effective("relaxed", "ImproveGame/ImproveConfigs", "NoConsume_PotionRequirement"),
            Effective("standard", "ImproveGame/ImproveConfigs", "NoConsume_PotionRequirement"),
            Effective("challenge", "ImproveGame/ImproveConfigs", "NoConsume_PotionRequirement"));
        Assert.True(rp <= sp && sp <= cp);
    }
}
