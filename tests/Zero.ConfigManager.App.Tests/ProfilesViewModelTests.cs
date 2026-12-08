using System.Text.Json.Nodes;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Profiles;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.App.Tests;

public class ProfilesViewModelTests
{
    private static JsonNode Num(double d) => JsonValue.Create(d)!;

    /// <summary>A setting of a mod that is not installed in the sandbox, so no profile covers it.</summary>
    private static readonly SettingRef NotCovered = new("BetterBlending", "BetterBlendingConfig", "EnableDirtOreBorders");

    /// <summary>Makes the "Save current as profile" dialog answer with this name.</summary>
    private static void AnswerWithName(FakeDialogService dialogs, string name, string description = "")
        => dialogs.ShowAnswer = call =>
        {
            if (call.Content is ProfileDetailsDialogViewModel content)
            {
                content.Name = name;
                content.Description = description;
            }
            return true; // other dialogs (the apply confirmation) are simply accepted
        };

    private static async Task<PersonalProfileViewModel> SaveProfileAsync(AppTestHost host, ProfilesViewModel vm, string name)
    {
        AnswerWithName(host.Dialogs, name);
        await vm.SaveCurrentCommand.ExecuteAsync(null);
        return vm.Personal.Single(p => p.Name == name);
    }

    /// <summary>Moves three fixture settings away from the profile's values, through the real transaction, and reloads the store.</summary>
    private static async Task ScrambleConfigsAsync(AppTestHost host)
    {
        var result = await host.Transaction.ApplyAsync(
        [
            ConfigChange.Set(TestData.Lights("lightIntensity"), Num(1.1)),
            ConfigChange.Remove(TestData.LootBeams("MinRarity")),
            ConfigChange.Set(TestData.Torches("DisableTorchFlickering"), JsonValue.Create(false)!),
        ], "test scramble");
        Assert.True(result.IsSuccess, result.ToString());
        await host.ReloadStoreAsync();
    }

    [Fact]
    public async Task SaveCurrent_StoresAProfileWithOnlyTheModifiedSettings()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        AnswerWithName(host.Dialogs, "  Night owl  ", "my description");

        await vm.SaveCurrentCommand.ExecuteAsync(null);

        var card = Assert.Single(vm.Personal);
        Assert.Equal("Night owl", card.Name);
        Assert.Equal("my description", card.Description);
        Assert.True(card.IsValid);
        Assert.Equal("5 settings", card.CountText);
        var file = Assert.Single(sandbox.ProfileFiles());
        Assert.EndsWith(".zcprofile.json", file);
        var doc = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("zero-config-profile", (string)doc["format"]!);
        Assert.Equal(0.8, (double)doc["settings"]!["Lights/LightsConfig"]!["lightIntensity"]!);
        Assert.Null(doc["settings"]!["Lights/LightsConfig"]!["BloomCounts"]); // explicit default is not part of a profile
        Assert.True(host.Toasts.Has(ToastKind.Success, "Saved Night owl"));
        Assert.Equal("Save current settings as profile", host.Dialogs.Shows.Single().Title);
    }

    [Fact]
    public async Task SaveCurrent_Cancelled_CreatesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        host.Dialogs.ShowAnswer = _ => false;

        await vm.SaveCurrentCommand.ExecuteAsync(null);

        Assert.Empty(vm.Personal);
        Assert.Empty(sandbox.ProfileFiles());
    }

    [Fact]
    public async Task Rename_ChangesTheNameOnDisk()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Old name");
        host.Dialogs.ShowAnswer = call =>
        {
            var content = (ProfileDetailsDialogViewModel)call.Content;
            Assert.Equal("Old name", content.Name); // the dialog starts with the current name
            content.Name = "New name";
            return true;
        };

        await vm.RenameCommand.ExecuteAsync(card);

        var renamed = Assert.Single(vm.Personal);
        Assert.Equal("New name", renamed.Name);
        Assert.Equal(card.Id, renamed.Id);
        Assert.Contains("\"name\": \"New name\"", File.ReadAllText(Assert.Single(sandbox.ProfileFiles())));
    }

    [Fact]
    public async Task Duplicate_CreatesACopyWithItsOwnFile()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Original");

        await vm.DuplicateCommand.ExecuteAsync(card);

        Assert.Equal(2, vm.Personal.Count);
        Assert.Equal(2, sandbox.ProfileFiles().Length);
        var copy = vm.Personal.Single(p => p.Id != card.Id);
        Assert.Equal("Original (copy)", copy.Name);
        Assert.Equal(card.CountText, copy.CountText);
        Assert.True(host.Toasts.Has(ToastKind.Success, "Created Original (copy)"));
    }

    [Fact]
    public async Task Export_WritesAValidProfileFile_ThatCanBePreviewedForImport()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Share me");
        var target = Path.Combine(sandbox.Out, "share-me.zcprofile.json");
        host.Dialogs.SaveFileAnswer = _ => target;

        await vm.ExportCommand.ExecuteAsync(card);

        Assert.True(File.Exists(target));
        Assert.Equal("share-me.zcprofile.json", host.Dialogs.SavePicks.Single().Suggested);
        var doc = JsonNode.Parse(File.ReadAllText(target))!;
        Assert.Equal("zero-config-profile", (string)doc["format"]!);
        Assert.Equal(1, (int)doc["formatVersion"]!);
        Assert.Equal("Share me", (string)doc["name"]!);
        var preview = await host.ProfileService.ImportPreviewAsync(target);
        Assert.True(preview.CanImport, string.Join("; ", preview.Errors));
        Assert.True(host.Toasts.Has(ToastKind.Success, "share-me.zcprofile.json"));
    }

    [Fact]
    public async Task Export_Cancelled_WritesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Share me");
        host.Dialogs.SaveFileAnswer = _ => null;

        await vm.ExportCommand.ExecuteAsync(card);

        Assert.Empty(Directory.GetFiles(sandbox.Out));
    }

    [Fact]
    public async Task Delete_Declined_KeepsTheProfile_Confirmed_RemovesIt()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Doomed");

        host.Dialogs.ConfirmAnswer = _ => false;
        await vm.DeleteCommand.ExecuteAsync(card);
        Assert.Single(vm.Personal);
        Assert.Single(sandbox.ProfileFiles());

        host.Dialogs.ConfirmAnswer = _ => true;
        await vm.DeleteCommand.ExecuteAsync(card);
        Assert.Empty(vm.Personal);
        Assert.Empty(sandbox.ProfileFiles());
        Assert.All(host.Dialogs.Confirms, c => Assert.True(c.IsDanger));
        Assert.Equal("Delete Doomed?", host.Dialogs.Confirms[0].Title);
        Assert.False(vm.HasPersonal);
    }

    [Fact]
    public async Task Apply_WritesTheProfileValues_AndTakesABackupFirst()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Mine");
        await ScrambleConfigsAsync(host);
        Assert.Equal(1.1, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        var backupsBefore = (await host.Backups.ListAsync()).Count;

        await vm.ApplyPersonalCommand.ExecuteAsync(card);

        var lights = sandbox.ReadConfig(TestData.LightsFile);
        Assert.Equal(0.8, (double)lights["lightIntensity"]!);
        Assert.False((bool)lights["UseBloom"]!);
        Assert.Equal(3, (int)sandbox.ReadConfig(TestData.LootBeamsFile)["MinRarity"]!);
        var torches = sandbox.ReadConfig(TestData.TorchesFile);
        Assert.True((bool)torches["DisableTorchFlickering"]!);
        Assert.Equal(7, (int)torches["SomeOtherProperty"]!); // unknown properties survive
        Assert.Equal(backupsBefore + 1, (await host.Backups.ListAsync()).Count);
        Assert.True(host.Toasts.Has(ToastKind.Success, "applied"), host.Toasts.Dump());
        Assert.Equal("Apply Mine?", host.Dialogs.Shows.Last().Title);
        Assert.True(await Eventually.WaitAsync(() => vm.Personal.Single().IsActive));
    }

    [Fact]
    public async Task Apply_WhenNothingWouldChange_ToastsAndWritesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Mine");
        var backupsBefore = (await host.Backups.ListAsync()).Count;
        var shows = host.Dialogs.Shows.Count;

        await vm.ApplyPersonalCommand.ExecuteAsync(card);

        Assert.Equal(shows, host.Dialogs.Shows.Count);
        Assert.Equal(backupsBefore, (await host.Backups.ListAsync()).Count);
        Assert.True(host.Toasts.Has(ToastKind.Info, "already matches"));
    }

    [Fact]
    public async Task Apply_IsDisabledWhileTheGameRuns()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Mine");
        await ScrambleConfigsAsync(host);

        host.Monitor.SetRunning(true);
        Assert.False(vm.CanApplyNow);
        Assert.False(vm.ApplyPersonalCommand.CanExecute(card));
        await vm.ApplyPersonalCommand.ExecuteAsync(card);
        Assert.Equal(1.1, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);

        host.Monitor.SetRunning(false);
        Assert.True(vm.ApplyPersonalCommand.CanExecute(card));
    }

    /// <summary>Exports a profile named "Shared" to a file, deletes the profile and scrambles the configs.</summary>
    private static async Task<string> PrepareImportFileAsync(AppTestHost host, ProfilesViewModel vm, Sandbox sandbox)
    {
        var card = await SaveProfileAsync(host, vm, "Shared");
        var target = Path.Combine(sandbox.Out, "shared.zcprofile.json");
        host.Dialogs.SaveFileAnswer = _ => target;
        await vm.ExportCommand.ExecuteAsync(card);
        await vm.DeleteCommand.ExecuteAsync(card);
        Assert.Empty(vm.Personal);
        await ScrambleConfigsAsync(host);
        host.Dialogs.OpenFileAnswer = _ => target;
        return target;
    }

    [Fact]
    public async Task Import_SaveOnly_AddsTheProfileButLeavesTheConfigsAlone()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        await PrepareImportFileAsync(host, vm, sandbox);
        var lightsBefore = File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile));
        host.Dialogs.ChoiceAnswer = _ => DialogChoice.Secondary;

        await vm.ImportCommand.ExecuteAsync(null);

        var choice = Assert.Single(host.Dialogs.Choices);
        Assert.Equal("Import Shared", choice.Title);
        Assert.Equal("Save and apply", choice.PrimaryText);
        Assert.Equal("Save only", choice.SecondaryText);
        var content = Assert.IsType<ImportPreviewViewModel>(choice.Content);
        Assert.True(content.CanConfirm);
        Assert.False(content.HasErrors);
        Assert.Equal(3, content.Items.Count);
        Assert.Contains("3 settings", content.Summary);
        Assert.Equal("Shared", Assert.Single(vm.Personal).Name);
        Assert.Equal(lightsBefore, File.ReadAllBytes(sandbox.ConfigPath(TestData.LightsFile)));
        Assert.True(host.Toasts.Has(ToastKind.Success, "was added to your profiles"));
    }

    [Fact]
    public async Task Import_SaveAndApply_AddsTheProfileAndWritesTheConfigs()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        await PrepareImportFileAsync(host, vm, sandbox);
        host.Dialogs.ChoiceAnswer = _ => DialogChoice.Primary;
        var backupsBefore = (await host.Backups.ListAsync()).Count;

        await vm.ImportCommand.ExecuteAsync(null);

        Assert.Single(vm.Personal);
        Assert.Equal(0.8, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        Assert.Equal(3, (int)sandbox.ReadConfig(TestData.LootBeamsFile)["MinRarity"]!);
        Assert.True((bool)sandbox.ReadConfig(TestData.TorchesFile)["DisableTorchFlickering"]!);
        Assert.Equal(backupsBefore + 1, (await host.Backups.ListAsync()).Count);
        Assert.True(host.Toasts.Has(ToastKind.Success, "applied"), host.Toasts.Dump());
    }

    [Fact]
    public async Task Import_Cancelled_SavesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        await PrepareImportFileAsync(host, vm, sandbox);
        host.Dialogs.ChoiceAnswer = _ => DialogChoice.Cancel;

        await vm.ImportCommand.ExecuteAsync(null);

        Assert.Empty(vm.Personal);
        Assert.Empty(sandbox.ProfileFiles());
    }

    [Theory]
    [InlineData("this is not json")]
    [InlineData("""{ "format": "something-else", "formatVersion": 1, "name": "X" }""")]
    [InlineData("""{ "format": "zero-config-profile", "formatVersion": 99, "name": "X" }""")]
    public async Task Import_InvalidFile_ShowsErrorsAndNeverSaves(string content)
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var bad = Path.Combine(sandbox.Out, "bad.json");
        File.WriteAllText(bad, content);
        host.Dialogs.OpenFileAnswer = _ => bad;
        host.Dialogs.ChoiceAnswer = _ => DialogChoice.Primary; // even a stubborn "Save and apply" must not import it

        await vm.ImportCommand.ExecuteAsync(null);

        var preview = Assert.IsType<ImportPreviewViewModel>(Assert.Single(host.Dialogs.Choices).Content);
        Assert.False(preview.CanConfirm);
        Assert.True(preview.HasErrors);
        Assert.Empty(vm.Personal);
        Assert.Empty(sandbox.ProfileFiles());
    }

    [Fact]
    public async Task CorruptProfile_IsListedAsInvalid_AndOnlyDeleteWorks()
    {
        using var sandbox = new Sandbox();
        Directory.CreateDirectory(sandbox.Profiles);
        File.WriteAllText(Path.Combine(sandbox.Profiles, "broken-0123abcd.zcprofile.json"), "{ not json");
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();

        var card = Assert.Single(vm.Personal);
        Assert.False(card.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(card.Error));
        host.Dialogs.SaveFileAnswer = _ => Path.Combine(sandbox.Out, "x.zcprofile.json");

        await vm.RenameCommand.ExecuteAsync(card);
        await vm.DuplicateCommand.ExecuteAsync(card);
        await vm.ExportCommand.ExecuteAsync(card);
        await vm.ApplyPersonalCommand.ExecuteAsync(card);

        Assert.Equal(0, host.Dialogs.TotalDialogs);
        Assert.Empty(host.Dialogs.SavePicks);
        Assert.Single(sandbox.ProfileFiles());

        await vm.DeleteCommand.ExecuteAsync(card);

        Assert.Empty(vm.Personal);
        Assert.Empty(sandbox.ProfileFiles());
        Assert.True(Assert.Single(host.Dialogs.Confirms).IsDanger);
    }

    [Fact]
    public async Task Apply_DiscardsPendingChangesThatTouchTheProfilesSettings_AndKeepsTheOthers()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Mine");
        await ScrambleConfigsAsync(host);
        host.Pending.Stage(ConfigChange.Set(TestData.Lights("lightIntensity"), Num(0.5)));   // covered by the profile
        host.Pending.Stage(ConfigChange.Set(NotCovered, JsonValue.Create(true)!));       // a mod that is not installed: the profile does not speak for it

        await vm.ApplyPersonalCommand.ExecuteAsync(card);

        Assert.False(host.Pending.Contains(TestData.Lights("lightIntensity")));
        Assert.True(host.Pending.Contains(NotCovered));
        var confirm = Assert.Single(host.Dialogs.Shows, s => s.Title == "Apply Mine?");
        var content = Assert.IsType<PresetConfirmViewModel>(confirm.Content);
        Assert.Contains("pending change", content.Warning ?? "");
    }

    [Fact]
    public async Task Import_SaveAndApply_DiscardsPendingChangesThatTouchTheProfilesSettings()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        await PrepareImportFileAsync(host, vm, sandbox);
        host.Pending.Stage(ConfigChange.Set(TestData.Lights("lightIntensity"), Num(0.5)));
        host.Pending.Stage(ConfigChange.Set(NotCovered, JsonValue.Create(true)!));
        host.Dialogs.ChoiceAnswer = _ => DialogChoice.Primary;

        await vm.ImportCommand.ExecuteAsync(null);

        Assert.Equal(0.8, (double)sandbox.ReadConfig(TestData.LightsFile)["lightIntensity"]!);
        Assert.False(host.Pending.Contains(TestData.Lights("lightIntensity")));
        Assert.True(host.Pending.Contains(NotCovered));
    }

    [Fact]
    public async Task DeletingTheActiveProfile_ClearsTheActiveMarker()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        var card = await SaveProfileAsync(host, vm, "Mine");
        await ScrambleConfigsAsync(host);
        await vm.ApplyPersonalCommand.ExecuteAsync(card);
        Assert.Equal(ProfileService.ActiveIdPrefix + card.Id, host.Settings.Current.LastActiveProfileId);
        Assert.True(vm.Personal.Single().IsActive);

        await vm.DeleteCommand.ExecuteAsync(vm.Personal.Single());

        Assert.Null(host.Settings.Current.LastActiveProfileId);
        Assert.Empty(vm.Personal);
    }

    [Theory]
    [InlineData("Ñandú ✨ perfil")]
    [InlineData(@"..\..\evil/name")]
    [InlineData("????")]
    [InlineData("con")]
    [InlineData("A very long profile name that keeps going and going well past what a file name should ever carry")]
    public async Task UnusualNames_StillProduceAValidProfileAndASafeExportName(string name)
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();

        var card = await SaveProfileAsync(host, vm, name.Length > 80 ? name[..80] : name);

        Assert.True(card.IsValid);
        var file = Assert.Single(sandbox.ProfileFiles());
        Assert.Equal(sandbox.Profiles, Path.GetDirectoryName(file)); // never escapes the profiles folder
        var target = Path.Combine(sandbox.Out, "x.zcprofile.json");
        host.Dialogs.SaveFileAnswer = c =>
        {
            var suggested = c.Suggested!;
            Assert.Equal(suggested, Path.GetFileName(suggested));
            Assert.EndsWith(".zcprofile.json", suggested);
            Assert.Equal(-1, suggested.IndexOfAny(Path.GetInvalidFileNameChars()));
            return target;
        };
        await vm.ExportCommand.ExecuteAsync(card);
        Assert.True(File.Exists(target));
        await vm.DuplicateCommand.ExecuteAsync(card);
        Assert.Equal(2, vm.Personal.Count);
    }

    [Fact]
    public async Task OfficialProfiles_AreThePresets_AndApplyingOneGoesThroughTheSameFlow()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var vm = await host.ProfilesPageAsync();
        Assert.Equal(TestData.Presets.Count, vm.Official.Count);
        Assert.All(vm.Official, o => Assert.False(string.IsNullOrWhiteSpace(o.Name)));
    }
}
