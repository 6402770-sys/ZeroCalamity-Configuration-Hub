using Zero.ConfigManager.App.Tests.Support;
using Zero.ConfigManager.App.ViewModels;
using Zero.ConfigManager.Core.Changes;

namespace Zero.ConfigManager.App.Tests;

public class CategoryPageTests
{
    private static SectionRowViewModel Section(CategoryPageViewModel page, string mod)
        => page.Rows.OfType<SectionRowViewModel>().Single(s => s.Mod.InternalName == mod);

    [Fact]
    public async Task ModListedInTheRegistryButNotEnabled_RendersAsNotInstalled_WithDisabledCards()
    {
        using var sandbox = new Sandbox(missingMods: ["BetterBlending"]);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");

        var section = Section(page, "BetterBlending");

        Assert.True(section.IsMissing);
        Assert.Equal("Not installed", section.StatusText);
        Assert.Equal(StatusKind.Error, section.StatusKind);
        Assert.False(section.IsExpanded); // missing mods start collapsed
        Assert.Equal(3, section.Items.Count);
        Assert.All(section.Items, i =>
        {
            Assert.False(i.IsEnabled);
            Assert.Contains("is not installed", i.DisabledReason);
            Assert.False(i.CanReset);
        });
        Assert.False(section.CanReset);
        Assert.DoesNotContain(page.Rows, r => section.Items.Contains(r)); // collapsed: no cards listed

        // Expanding shows the cards (still disabled) and they refuse edits.
        section.IsExpanded = true;
        Assert.All(section.Items, i => Assert.Contains(i, page.Rows));
        var toggle = section.Items.First(i => i.EditorKind == SettingEditorKind.Toggle);
        toggle.BoolValue = !toggle.BoolValue;
        Assert.Equal(0, host.Pending.Count);
        Assert.False(host.Pending.Contains(toggle.Ref));
    }

    [Fact]
    public async Task InstalledMods_AreEnabled_AndCompatible()
    {
        using var sandbox = new Sandbox(missingMods: ["BetterBlending"]);
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");

        var lights = Section(page, "Lights");

        Assert.False(lights.IsMissing);
        Assert.True(lights.IsExpanded);
        Assert.All(lights.Items, i => Assert.True(i.IsEnabled));
        Assert.NotEqual("Not installed", lights.StatusText);
        Assert.Equal(2, lights.ModifiedCount); // lightIntensity and UseBloom differ from their defaults; BloomCounts is an explicit default
    }

    [Fact]
    public async Task ModWithATmodFile_IsInstalledEvenWhenNotEnabled()
    {
        using var sandbox = new Sandbox(missingMods: ["BetterBlending"]);
        TmodWriter.Write(Path.Combine(sandbox.SaveDir, "Mods", "BetterBlending.tmod"), "BetterBlending", "1.2.6");
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");

        var section = Section(page, "BetterBlending");

        Assert.False(section.IsMissing);
        Assert.Equal("Disabled", section.StatusText);
    }

    [Fact]
    public async Task ResetMod_StagesRemoveOnlyForModifiedSettings_AfterConfirming()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        var lights = Section(page, "Lights");
        Assert.True(lights.CanReset);

        await lights.ResetModCommand.ExecuteAsync(null);

        var staged = host.Pending.Snapshot();
        Assert.Equal(2, staged.Count);
        Assert.All(staged, c => Assert.Equal(ChangeKind.Remove, c.Kind));
        Assert.Equal(["UseBloom", "lightIntensity"], staged.Select(c => c.Ref.Key).Order(StringComparer.Ordinal));
        Assert.All(staged, c => Assert.Equal("Lights", c.Ref.Mod));
        Assert.False(host.Pending.Contains(TestData.Lights("BloomCounts"))); // explicit default: nothing to reset
        Assert.False(host.Pending.Contains(TestData.Lights("shadowIntensity"))); // never in the file
        Assert.False(host.Pending.Contains(TestData.LootBeams("MinRarity"))); // other mods are not touched
        var confirm = Assert.Single(host.Dialogs.Confirms);
        Assert.Equal("Reset Lights and Shadows?", confirm.Title);
        Assert.Equal("Stage reset", confirm.ConfirmText);
        Assert.Contains("2 modified", confirm.Message);
        Assert.True(host.Toasts.Has(Zero.ConfigManager.App.Services.ToastKind.Info, "2 resets added"));
        Assert.Equal(2, host.State.PendingCount);

        // Everything is staged now, so there is nothing left to reset.
        Assert.False(lights.CanReset);
    }

    [Fact]
    public async Task ResetMod_Declined_StagesNothing()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        host.Dialogs.ConfirmAnswer = _ => false;

        await Section(page, "Lights").ResetModCommand.ExecuteAsync(null);

        Assert.Equal(0, host.Pending.Count);
    }

    [Fact]
    public async Task ResetMod_OnAModWithNothingModified_IsNotOffered()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        var untouched = Section(page, "ImprovedTorches"); // DisableTorchFlickering is modified here...
        var other = Section(page, "ParticleLibrary");      // ...but this one has no config file at all

        Assert.True(untouched.CanReset);
        Assert.False(other.CanReset);
        Assert.Equal(0, other.ModifiedCount);
    }

    [Fact]
    public async Task EditingASetting_StagesIt_AndEditingBackToTheCurrentValueUnstagesIt()
    {
        using var sandbox = new Sandbox();
        await using var host = await AppTestHost.StartAsync(sandbox);
        var page = host.CategoryPage(SettingCategory.Graphics, "Graphics & Lighting");
        var bloom = Section(page, "Lights").Items.Single(i => i.Ref.Key == "UseBloom");
        Assert.False(bloom.BoolValue);

        bloom.BoolValue = true;
        Assert.True(host.Pending.TryGet(bloom.Ref, out var change));
        Assert.Equal(ChangeKind.Set, change!.Kind);
        Assert.True(bloom.IsPending);

        bloom.BoolValue = false; // back to what the file holds
        Assert.False(host.Pending.Contains(bloom.Ref));
        Assert.False(bloom.IsPending);
    }
}
