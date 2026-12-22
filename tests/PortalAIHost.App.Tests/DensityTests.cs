using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

/// <summary>
/// DensityPreference is one process-wide value that every SettingsViewModel listens to, so these tests must not run
/// at the same time as other tests that build a view model: the collection runs alone, after the parallel ones.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DensityPreferenceCollection
{
    public const string Name = "DensityPreference";
}

[Collection(DensityPreferenceCollection.Name)]
public sealed class DensityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "PortalAIHost.DensityTests-" + Guid.NewGuid().ToString("N"));

    public DensityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Four_density_presets_exist_and_compact_is_default()
    {
        Assert.Equal(
            [DensityChoice.Dense, DensityChoice.Compact, DensityChoice.Comfortable, DensityChoice.Spacious],
            Enum.GetValues<DensityChoice>());
        Assert.Equal(DensityChoice.Compact, AppearancePrefs.Default.Density);
        Assert.Equal(AppearancePrefs.CurrentDensityVersion, AppearancePrefs.Default.DensityVersion);
    }

    [Fact]
    public void Density_tokens_are_strictly_increasing_and_compact_is_smaller_than_legacy_baseline()
    {
        var dense = AppearanceMath.Tokens(DensityChoice.Dense);
        var compact = AppearanceMath.Tokens(DensityChoice.Compact);
        var comfortable = AppearanceMath.Tokens(DensityChoice.Comfortable);
        var spacious = AppearanceMath.Tokens(DensityChoice.Spacious);

        // Strictly monotonic: Dense < Compact < Comfortable < Spacious
        Assert.True(dense.HeaderHeight < compact.HeaderHeight && compact.HeaderHeight < comfortable.HeaderHeight && comfortable.HeaderHeight < spacious.HeaderHeight);
        Assert.True(dense.AppMenuButtonSize < compact.AppMenuButtonSize && compact.AppMenuButtonSize < comfortable.AppMenuButtonSize && comfortable.AppMenuButtonSize < spacious.AppMenuButtonSize);
        Assert.True(dense.AppMenuIconSize < compact.AppMenuIconSize && compact.AppMenuIconSize < comfortable.AppMenuIconSize && comfortable.AppMenuIconSize < spacious.AppMenuIconSize);
        Assert.True(dense.PaletteButtonHeight < compact.PaletteButtonHeight && compact.PaletteButtonHeight < comfortable.PaletteButtonHeight && comfortable.PaletteButtonHeight < spacious.PaletteButtonHeight);
        Assert.True(dense.PaletteButtonPaddingX < compact.PaletteButtonPaddingX && compact.PaletteButtonPaddingX < comfortable.PaletteButtonPaddingX && comfortable.PaletteButtonPaddingX < spacious.PaletteButtonPaddingX);
        Assert.True(dense.ButtonMinHeight < compact.ButtonMinHeight && compact.ButtonMinHeight < comfortable.ButtonMinHeight && comfortable.ButtonMinHeight < spacious.ButtonMinHeight);
        Assert.True(dense.ButtonPaddingX < compact.ButtonPaddingX && compact.ButtonPaddingX < comfortable.ButtonPaddingX && comfortable.ButtonPaddingX < spacious.ButtonPaddingX);
        Assert.True(dense.ButtonPaddingTop < compact.ButtonPaddingTop && compact.ButtonPaddingTop < comfortable.ButtonPaddingTop && comfortable.ButtonPaddingTop < spacious.ButtonPaddingTop);
        Assert.True(dense.ButtonPaddingBottom < compact.ButtonPaddingBottom && compact.ButtonPaddingBottom < comfortable.ButtonPaddingBottom && comfortable.ButtonPaddingBottom < spacious.ButtonPaddingBottom);
        Assert.True(dense.IconButtonMinWidth < compact.IconButtonMinWidth && compact.IconButtonMinWidth < comfortable.IconButtonMinWidth && comfortable.IconButtonMinWidth < spacious.IconButtonMinWidth);
        Assert.True(dense.InfoTipButtonSize < compact.InfoTipButtonSize && compact.InfoTipButtonSize < comfortable.InfoTipButtonSize && comfortable.InfoTipButtonSize < spacious.InfoTipButtonSize);
        Assert.True(dense.ButtonIconSize < compact.ButtonIconSize && compact.ButtonIconSize < comfortable.ButtonIconSize && comfortable.ButtonIconSize < spacious.ButtonIconSize);
        Assert.True(dense.ButtonSpacing < compact.ButtonSpacing && compact.ButtonSpacing < comfortable.ButtonSpacing && comfortable.ButtonSpacing < spacious.ButtonSpacing);
        Assert.True(dense.ChipPaddingX < compact.ChipPaddingX && compact.ChipPaddingX < comfortable.ChipPaddingX && comfortable.ChipPaddingX < spacious.ChipPaddingX);
        Assert.True(dense.ChipPaddingY < compact.ChipPaddingY && compact.ChipPaddingY < comfortable.ChipPaddingY && comfortable.ChipPaddingY < spacious.ChipPaddingY);
        Assert.True(dense.CardPadding < compact.CardPadding && compact.CardPadding < comfortable.CardPadding && comfortable.CardPadding < spacious.CardPadding);
        Assert.True(dense.RowGap < compact.RowGap && compact.RowGap < comfortable.RowGap && comfortable.RowGap < spacious.RowGap);
        Assert.True(dense.PagePaddingX < compact.PagePaddingX && compact.PagePaddingX < comfortable.PagePaddingX && comfortable.PagePaddingX < spacious.PagePaddingX);
        Assert.True(dense.PagePaddingY < compact.PagePaddingY && compact.PagePaddingY < comfortable.PagePaddingY && comfortable.PagePaddingY < spacious.PagePaddingY);
        Assert.True(dense.ListRowMinHeight < compact.ListRowMinHeight && compact.ListRowMinHeight < comfortable.ListRowMinHeight && comfortable.ListRowMinHeight < spacious.ListRowMinHeight);

        // Compact (default) is measurably smaller than the legacy origin/main baseline
        // (Header 40, AppMenu 32/24, Palette 28/10, Button 32/11x5.5, More 34, InfoTip 28, Chip 12x4, Card 16, RowGap 10, Page 32x24, ListRow 36).
        Assert.True(compact.HeaderHeight < 40);
        Assert.True(compact.AppMenuButtonSize < 32);
        Assert.True(compact.AppMenuIconSize < 24);
        Assert.True(compact.PaletteButtonHeight < 28);
        Assert.True(compact.PaletteButtonPaddingX < 10);
        Assert.True(compact.ButtonMinHeight < 32);
        Assert.True(compact.ButtonPaddingX < 11);
        Assert.True(compact.IconButtonMinWidth < 34);
        Assert.True(compact.InfoTipButtonSize < 28);
        Assert.True(compact.ChipPaddingX < 12);
        Assert.True(compact.ChipPaddingY < 4);
        Assert.True(compact.CardPadding < 16);
        Assert.True(compact.RowGap < 10);
        Assert.True(compact.PagePaddingX < 32);
        Assert.True(compact.PagePaddingY < 24);
        Assert.True(compact.ListRowMinHeight < 36);

        // 12 px minimum text floor across every density preset and text scaling step.
        foreach (var choice in Enum.GetValues<DensityChoice>())
        {
            var t = AppearanceMath.Tokens(choice);
            Assert.True(t.ButtonFontSize >= 12, $"{choice} violates 12 px font floor");
            for (var step = 0; step <= 2; step++)
            {
                Assert.True(AppearanceMath.ButtonFontSize(choice, step) >= 12, $"{choice} step {step} violates 12 px font floor");
            }
        }
    }

    [Theory]
    [InlineData(DensityChoice.Dense)]
    [InlineData(DensityChoice.Compact)]
    [InlineData(DensityChoice.Comfortable)]
    [InlineData(DensityChoice.Spacious)]
    public void Every_density_choice_round_trips_through_app_state_store(DensityChoice choice)
    {
        var store = new AppStateStore(_dir);
        store.SaveAppearance(new AppearancePrefs { Theme = ThemeChoice.Dark, Density = choice });

        var reloaded = new AppStateStore(_dir);
        Assert.Equal(ThemeChoice.Dark, reloaded.Appearance.Theme);
        Assert.Equal(choice, reloaded.Appearance.Density);
        Assert.Equal(AppearancePrefs.CurrentDensityVersion, reloaded.Appearance.DensityVersion);
    }

    [Fact]
    public void Legacy_settings_with_standard_migrate_to_compact_without_resetting_prior_choices()
    {
        File.WriteAllText(
            Path.Combine(_dir, AppStateStore.FileName),
            """
            {
              "FirstRunDone": true,
              "Language": "de-DE",
              "SendCrashReports": false,
              "LastSeenVersion": "1.0.8",
              "Appearance": {
                "Theme": "Dark",
                "Material": "Acrylic",
                "Corners": "ExtraRound",
                "Density": "Standard",
                "TextStep": 2,
                "Motion": "Reduced"
              }
            }
            """);

        var store = new AppStateStore(_dir);
        Assert.True(store.FirstRunDone);
        Assert.Equal("de-DE", store.Language);
        Assert.False(store.SendCrashReports);
        Assert.Equal("1.0.8", store.LastSeenVersion);
        Assert.Equal(ThemeChoice.Dark, store.Appearance.Theme);
        Assert.Equal(MaterialChoice.Acrylic, store.Appearance.Material);
        Assert.Equal(CornerChoice.ExtraRound, store.Appearance.Corners);
        Assert.Equal(DensityChoice.Compact, store.Appearance.Density);
        Assert.Equal(AppearancePrefs.CurrentDensityVersion, store.Appearance.DensityVersion);
        Assert.Equal(2, store.Appearance.TextStep);
        Assert.Equal(MotionChoice.Reduced, store.Appearance.Motion);
    }

    [Fact]
    public void Legacy_settings_with_explicit_compact_or_comfortable_keep_their_choice()
    {
        File.WriteAllText(
            Path.Combine(_dir, AppStateStore.FileName),
            "{ \"FirstRunDone\": true, \"Appearance\": { \"Theme\": \"Light\", \"Density\": \"Compact\" } }");
        var compactStore = new AppStateStore(_dir);
        Assert.True(compactStore.FirstRunDone);
        Assert.Equal(ThemeChoice.Light, compactStore.Appearance.Theme);
        Assert.Equal(DensityChoice.Compact, compactStore.Appearance.Density);

        File.WriteAllText(
            Path.Combine(_dir, AppStateStore.FileName),
            "{ \"FirstRunDone\": true, \"Appearance\": { \"Theme\": \"Dark\", \"Density\": \"Comfortable\" } }");
        var comfortableStore = new AppStateStore(_dir);
        Assert.True(comfortableStore.FirstRunDone);
        Assert.Equal(ThemeChoice.Dark, comfortableStore.Appearance.Theme);
        Assert.Equal(DensityChoice.Comfortable, comfortableStore.Appearance.Density);
    }

    [Fact]
    public void Settings_view_model_exposes_four_choices_and_syncs_with_density_preference()
    {
        var previous = DensityPreference.Current;
        try
        {
            DensityPreference.Set(DensityChoice.Compact);
            using var rig = new Rig(FakeScenario.Loaded);
            var applier = new RecordingAppearance();
            using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, null, applier);

            Assert.Equal(4, vm.DensityChoices.Count);
            Assert.Equal((int)DensityChoice.Compact, vm.DensityIndex);

            // Switching via quick-switch DensityPreference updates SettingsViewModel live without triggering a duplicate apply.
            DensityPreference.Set(DensityChoice.Dense);
            Assert.Equal((int)DensityChoice.Dense, vm.DensityIndex);
            Assert.Empty(applier.Applied);

            // Switching via SettingsViewModel updates DensityPreference, persists, and notifies applier.
            vm.DensityIndex = (int)DensityChoice.Spacious;
            Assert.Equal(DensityChoice.Spacious, DensityPreference.Current);
            Assert.Equal(DensityChoice.Spacious, rig.State.Appearance.Density);
            Assert.Single(applier.Applied);
            Assert.Equal(DensityChoice.Spacious, applier.Applied[0].Density);
        }
        finally
        {
            DensityPreference.Set(previous);
        }
    }

    [Fact]
    public void Density_preference_request_change_notifies_host_or_falls_back_to_set()
    {
        var previous = DensityPreference.Current;
        DensityChoice? requested = null;
        EventHandler<DensityChoice> handler = (_, d) => requested = d;
        try
        {
            DensityPreference.Set(DensityChoice.Compact);
            DensityPreference.ChangeRequested += handler;
            DensityPreference.RequestChange(DensityChoice.Dense);
            Assert.Equal(DensityChoice.Dense, requested);

            DensityPreference.ChangeRequested -= handler;
            DensityPreference.RequestChange(DensityChoice.Spacious);
            Assert.Equal(DensityChoice.Spacious, DensityPreference.Current);
        }
        finally
        {
            DensityPreference.ChangeRequested -= handler;
            DensityPreference.Set(previous);
        }
    }
}
