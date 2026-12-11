using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

/// <summary>
/// Unit tests for Ctrl+1..5 navigation shortcuts, Task-Aware Model Profiles (Fast/Balanced/Best),
/// HomePage route badge, Command Palette (Ctrl+K), TrayPopup DPI-aware sizing & live active job
/// Pause/Cancel controls, and ModelsPage calm-UI invariants.
/// </summary>
public sealed class UiFeaturesTests
{
    private static CatalogueModelSummary Model(
        string id, string name, string category, long sizeGb, double quality,
        bool installed = true, bool fits = true, bool recommended = false, bool damaged = false,
        string kind = ModelKinds.Chat) => new()
    {
        Id = id,
        DisplayName = name,
        Kind = kind,
        Category = category,
        SizeBytes = sizeGb * (1L << 30),
        Quality = quality,
        Installed = installed,
        FitsThisPc = fits,
        Recommended = recommended,
        Damaged = damaged,
    };

    [Fact]
    public void NavigationShortcutsIncludeDevicesWithoutSkipping()
    {
        Assert.Equal(6, ShellShortcuts.NavigationPages.Count);
        Assert.Equal("home", ShellShortcuts.PageForNumber(1));
        Assert.Equal("models", ShellShortcuts.PageForNumber(2));
        Assert.Equal("apps", ShellShortcuts.PageForNumber(3));
        Assert.Equal("devices", ShellShortcuts.PageForNumber(4));
        Assert.Equal("tryit", ShellShortcuts.PageForNumber(5));
        Assert.Equal("suiteapps", ShellShortcuts.PageForNumber(6));
        Assert.Null(ShellShortcuts.PageForNumber(0));
        Assert.Null(ShellShortcuts.PageForNumber(7));
    }

    [Fact]
    public void ModelProfileRouterPicksFastBalancedAndBestModels()
    {
        var models = new List<CatalogueModelSummary>
        {
            Model("chat-small", "Qwen 3 4B", ModelCategories.Chat, sizeGb: 3, quality: 0.72),
            Model("chat-mid", "Qwen 3 8B", ModelCategories.Chat, sizeGb: 5, quality: 0.85, recommended: true),
            Model("chat-large", "Qwen 3 32B", ModelCategories.Chat, sizeGb: 18, quality: 0.96),
            Model("chat-damaged", "Broken 70B", ModelCategories.Chat, sizeGb: 40, quality: 0.99, damaged: true),
            Model("chat-not-installed", "Uninstalled 1B", ModelCategories.Chat, sizeGb: 1, quality: 0.50, installed: false),
            Model("embed-1", "Nomic Embed", ModelCategories.Search, sizeGb: 1, quality: 0.80, kind: ModelKinds.Embedding),
        };

        Assert.Equal("chat-small", ModelProfiles.PickModel(ModelProfiles.Chat, ModelProfileTier.Fast, models)?.Id);
        Assert.Equal("chat-mid", ModelProfiles.PickModel(ModelProfiles.Chat, ModelProfileTier.Balanced, models)?.Id);
        Assert.Equal("chat-large", ModelProfiles.PickModel(ModelProfiles.Chat, ModelProfileTier.Best, models)?.Id);
        // Coding falls back to installed chat models when no dedicated coding model is installed.
        Assert.Equal("chat-large", ModelProfiles.PickModel(ModelProfiles.Coding, ModelProfileTier.Best, models)?.Id);
        Assert.Equal("embed-1", ModelProfiles.PickModel(ModelProfiles.Search, ModelProfileTier.Balanced, models)?.Id);
    }

    [Fact]
    public void AppStateStorePersistsModelProfilesAcrossReload()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-profile-state-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store1 = new AppStateStore(dir);
            Assert.Equal(ModelProfileTier.Balanced, ModelProfiles.GetTier(store1.ModelProfiles, ModelProfiles.Chat));

            var raised = 0;
            store1.ModelProfilesChanged += () => raised++;
            store1.SaveModelProfile(ModelProfiles.Chat, ModelProfileTier.Fast);
            store1.SaveModelProfile(ModelProfiles.Coding, ModelProfileTier.Best);
            Assert.Equal(2, raised);

            var store2 = new AppStateStore(dir);
            Assert.Equal(ModelProfileTier.Fast, ModelProfiles.GetTier(store2.ModelProfiles, ModelProfiles.Chat));
            Assert.Equal(ModelProfileTier.Best, ModelProfiles.GetTier(store2.ModelProfiles, ModelProfiles.Coding));
            Assert.Equal(ModelProfileTier.Balanced, ModelProfiles.GetTier(store2.ModelProfiles, ModelProfiles.Vision));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task ModelsProfileSelectionUpdatesHomeRouteBadgeLive()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        using var modelsVm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        using var homeVm = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings);
        await modelsVm.LoadAsync();
        await homeVm.LoadAsync();

        Assert.Equal(ModelProfiles.Capabilities.Count, modelsVm.ProfileRows.Count);
        Assert.True(homeVm.HasProfileRouteBadge);
        Assert.Contains("Vm_ProfileBalanced", homeVm.ProfileRouteBadge, StringComparison.Ordinal);

        var chatRow = modelsVm.ProfileRows.First(r => r.CapabilityId == ModelProfiles.Chat);
        chatRow.SelectFastCommand.Execute(null);

        Assert.True(chatRow.IsFast);
        Assert.Equal(ModelProfileTier.Fast, ModelProfiles.GetTier(rig.State.ModelProfiles, ModelProfiles.Chat));
        Assert.Contains("Vm_ProfileFast", homeVm.ProfileRouteBadge, StringComparison.Ordinal);
        Assert.Contains("Vm_ProfileCapChat", homeVm.ProfileRouteTip, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandPaletteFiltersByPrefixTracksRecentsAndRunsActions()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var navigated = new List<string>();
        var shortcutsShown = 0;
        var palette = new CommandPaletteViewModel(rig.Strings, () =>
            CommandPaletteViewModel.BuildDefaultItems(
                rig.Strings,
                rig.State,
                rig.Host,
                tag => navigated.Add(tag),
                () => { shortcutsShown++; return Task.CompletedTask; }));

        palette.Open();
        Assert.True(palette.IsOpen);
        Assert.InRange(palette.FilteredItems.Count, 1, CommandPaletteViewModel.MaxVisible);

        // "@" prefix restricts to pages only.
        palette.Query = "@devices";
        Assert.Single(palette.FilteredItems);
        Assert.Equal("page.devices", palette.FilteredItems[0].Id);
        await palette.RunSelectedAsync();
        Assert.False(palette.IsOpen);
        Assert.Equal(["devices"], navigated);

        // Re-opening puts the most recently used item first.
        palette.Open();
        Assert.Equal("page.devices", palette.FilteredItems[0].Id);

        // ">" prefix restricts to commands/profiles and sets profile tier.
        palette.Query = ">fast";
        Assert.Contains(palette.FilteredItems, i => i.Id == "profile.chat.fast");
        await palette.RunItemAsync(palette.FilteredItems.First(i => i.Id == "profile.chat.fast"));
        Assert.Equal(ModelProfileTier.Fast, ModelProfiles.GetTier(rig.State.ModelProfiles, ModelProfiles.Chat));

        // Keyboard wrap navigation & no-match state.
        palette.Open();
        palette.MoveSelection(-1);
        Assert.Equal(palette.FilteredItems.Count - 1, palette.SelectedIndex);
        palette.Query = "zzzz-definitely-not-found";
        Assert.True(palette.HasNoMatch);
        Assert.Empty(palette.FilteredItems);
        Assert.Equal(-1, palette.SelectedIndex);

        palette.Query = ">shortcuts";
        await palette.RunSelectedAsync();
        Assert.Equal(1, shortcutsShown);
    }

    [Fact]
    public void TrayPlacementComputeSizeRespectsDpiAndClampsToWorkArea()
    {
        // Standard 1080p at 100% DPI.
        var (w100, h100, m100) = TrayPlacement.ComputeSize(desiredHeightDip: 380, dpiScale: 1.0, work: new Box(0, 0, 1920, 1040));
        Assert.Equal(TrayPlacement.DefaultWidthDip, w100);
        Assert.Equal(380, h100);
        Assert.Equal(TrayPlacement.DefaultMarginDip, m100);

        // 200% DPI on a 4K display scales cleanly.
        var (w200, h200, m200) = TrayPlacement.ComputeSize(desiredHeightDip: 420, dpiScale: 2.0, work: new Box(0, 0, 3840, 2080));
        Assert.Equal(TrayPlacement.DefaultWidthDip * 2, w200);
        Assert.Equal(840, h200);
        Assert.Equal(TrayPlacement.DefaultMarginDip * 2, m200);

        // 200% DPI on a compact laptop work area (1280x680) clamps height inside work area so footer never clips.
        var (wSmall, hSmall, mSmall) = TrayPlacement.ComputeSize(desiredHeightDip: 900, dpiScale: 2.0, work: new Box(0, 0, 1280, 680));
        Assert.True(wSmall <= 1280 - 2 * mSmall);
        Assert.True(hSmall <= 680 - 2 * mSmall);
        Assert.Equal(680 - 2 * mSmall, hSmall);
    }

    [Fact]
    public async Task TrayPopupShowsActiveJobAndPausesOrCancelsActiveCaller()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.Activity.Add(new AppActivity
        {
            AppId = "voice-portal",
            AppName = "Voice Portal",
            Running = 1,
            Requests = 3,
            LastSeen = DateTimeOffset.UtcNow,
        });

        using var popup = new TrayPopupViewModel(rig.Host, rig.Ui, rig.Strings);
        await popup.Live.RefreshAsync();

        Assert.True(popup.HasActiveJob);
        Assert.Contains("Voice Portal", popup.ActiveJobTitle, StringComparison.Ordinal);
        Assert.True(popup.CanPauseActiveApp);
        Assert.True(popup.CanCancelActiveJob);
        Assert.Contains("Voice Portal", popup.PauseActiveAppTip, StringComparison.Ordinal);

        await popup.Live.PauseActiveAppCommand.ExecuteAsync(null);
        var clients = await rig.Host.ListClientsAsync();
        Assert.True(clients.First(c => c.AppId == "voice-portal").Paused);

        // Cancel stops active engine generation.
        await popup.Live.CancelActiveJobCommand.ExecuteAsync(null);
        var status = await rig.Host.GetStatusAsync();
        Assert.Equal(ModelStates.Unloaded, status.Status!.Models[ModelKinds.Chat].State);
    }

    [Fact]
    public void ModelsPageXamlHasNoUnderButtonHintsAndSingleAccentDiscipline()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "PortalAIHost.App", "Pages", "ModelsPage.xaml"));
        Assert.DoesNotContain("ModelsAddOwnHint", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ModelsMoveHint", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("ModelsCleanupHint", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Opacity=\"0.45\"", xaml, StringComparison.Ordinal);

        var accentCount = Regex.Matches(xaml, "AccentButtonStyle").Count;
        Assert.True(accentCount <= 1, $"Expected at most 1 AccentButtonStyle on ModelsPage.xaml, found {accentCount}.");
    }
}
