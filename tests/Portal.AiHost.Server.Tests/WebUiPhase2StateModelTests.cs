using Portal.AiHost.Server.WebUi;

namespace Portal.AiHost.Server.Tests;

public class WebUiPhase2StateModelTests
{
    private static void AssertControlInvariant(WebControlEnablement control)
    {
        if (control.IsEnabled)
        {
            Assert.Null(control.DisabledReason);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(control.DisabledReason));
        }
    }

    #region Transcript Page

    [Fact]
    public void Transcript_AllStatesHaveDistinctStatusLinesAndValidControls()
    {
        var snapshots = new[]
        {
            WebTranscriptPageStateModel.Evaluate(new(false, true, false, false, 1, true, true)),
            WebTranscriptPageStateModel.Evaluate(new(true, false, false, false, 0, false, false)),
            WebTranscriptPageStateModel.Evaluate(new(true, true, true, false, 0, false, false)),
            WebTranscriptPageStateModel.Evaluate(new(true, true, false, true, 2, true, true)),
            WebTranscriptPageStateModel.Evaluate(new(true, true, false, false, 2, true, true)),
            WebTranscriptPageStateModel.Evaluate(new(true, true, false, false, 0, true, false))
        };

        var states = snapshots.Select(s => s.State).Distinct().ToArray();
        var statuses = snapshots.Select(s => s.StatusLine).Distinct(StringComparer.Ordinal).ToArray();

        Assert.Equal(6, states.Length);
        Assert.Equal(6, statuses.Length);

        foreach (var s in snapshots)
        {
            Assert.False(string.IsNullOrWhiteSpace(s.StatusLine));
            Assert.False(string.IsNullOrWhiteSpace(s.PrimaryAction.Id));
            Assert.False(string.IsNullOrWhiteSpace(s.PrimaryAction.Label));
            AssertControlInvariant(s.EditTextControl);
            AssertControlInvariant(s.ApproveOverdubControl);
            AssertControlInvariant(s.PlayBeforeAfterControl);
            AssertControlInvariant(s.SaveTranscriptControl);
        }
    }

    [Fact]
    public void Transcript_GuestReadOnlyDisablesEditAndApproveWithReasonTooltip()
    {
        var snapshot = WebTranscriptPageStateModel.Evaluate(new(
            BackendOnline: true,
            HasMedia: true,
            IsTranscribing: false,
            IsGuestReadOnly: true,
            PendingOverdubSpanCount: 3,
            HasOverdubPreviewAudio: true,
            HasUnsavedEdits: true));

        Assert.Equal(WebTranscriptPageState.GuestReadOnly, snapshot.State);
        Assert.False(snapshot.EditTextControl.IsEnabled);
        Assert.Contains("read-only", snapshot.EditTextControl.DisabledReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(snapshot.ApproveOverdubControl.IsEnabled);
        Assert.Contains("read-only", snapshot.ApproveOverdubControl.DisabledReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(snapshot.SaveTranscriptControl.IsEnabled);
        Assert.True(snapshot.PlayBeforeAfterControl.IsEnabled);
        Assert.Equal("play-before-after", snapshot.PrimaryAction.Id);
    }

    [Fact]
    public void Transcript_PendingOverdubEnablesEditApproveAndBeforeAfter()
    {
        var snapshot = WebTranscriptPageStateModel.Evaluate(new(
            BackendOnline: true,
            HasMedia: true,
            IsTranscribing: false,
            IsGuestReadOnly: false,
            PendingOverdubSpanCount: 2,
            HasOverdubPreviewAudio: true,
            HasUnsavedEdits: true));

        Assert.Equal(WebTranscriptPageState.PendingOverdubApproval, snapshot.State);
        Assert.Equal("approve-overdub", snapshot.PrimaryAction.Id);
        Assert.True(snapshot.PrimaryAction.IsEnabled);
        Assert.True(snapshot.EditTextControl.IsEnabled);
        Assert.True(snapshot.ApproveOverdubControl.IsEnabled);
        Assert.True(snapshot.PlayBeforeAfterControl.IsEnabled);
        Assert.True(snapshot.SaveTranscriptControl.IsEnabled);
    }

    [Fact]
    public void Transcript_ReadyWithoutOverdubDisablesApproveAndBeforeAfterWithReason()
    {
        var snapshot = WebTranscriptPageStateModel.Evaluate(new(
            BackendOnline: true,
            HasMedia: true,
            IsTranscribing: false,
            IsGuestReadOnly: false,
            PendingOverdubSpanCount: 0,
            HasOverdubPreviewAudio: false,
            HasUnsavedEdits: true));

        Assert.Equal(WebTranscriptPageState.Ready, snapshot.State);
        Assert.True(snapshot.EditTextControl.IsEnabled);
        Assert.False(snapshot.ApproveOverdubControl.IsEnabled);
        Assert.False(snapshot.PlayBeforeAfterControl.IsEnabled);
        Assert.True(snapshot.SaveTranscriptControl.IsEnabled);
        Assert.Equal("save-transcript", snapshot.PrimaryAction.Id);
    }

    #endregion

    #region Generate Page

    [Theory]
    [InlineData(WebGenerateMediaKind.Image)]
    [InlineData(WebGenerateMediaKind.Video)]
    [InlineData(WebGenerateMediaKind.Music)]
    [InlineData(WebGenerateMediaKind.Voice)]
    public void Generate_EveryMediaKindHasPresetsAndResolvesDefault(WebGenerateMediaKind kind)
    {
        var presets = WebGeneratePageStateModel.GetPresetsFor(kind);
        Assert.NotEmpty(presets);
        Assert.All(presets, p => Assert.Equal(kind, p.Kind));

        var resolved = WebGeneratePageStateModel.ResolvePreset(kind, "unknown-preset");
        Assert.Equal(presets[0].Id, resolved.Id);
    }

    [Fact]
    public void Generate_AllStatesHaveDistinctStatusLinesAndValidControls()
    {
        var snapshots = new[]
        {
            WebGeneratePageStateModel.Evaluate(new(false, false, WebGenerateMediaKind.Image, "image-fast", true, false, true)),
            WebGeneratePageStateModel.Evaluate(new(true, true, WebGenerateMediaKind.Video, "video-clip", true, false, true)),
            WebGeneratePageStateModel.Evaluate(new(true, false, WebGenerateMediaKind.Music, "music-loop", false, false, true)),
            WebGeneratePageStateModel.Evaluate(new(true, false, WebGenerateMediaKind.Voice, "voice-narration", true, true, true)),
            WebGeneratePageStateModel.Evaluate(new(true, false, WebGenerateMediaKind.Image, "image-detail", true, false, true))
        };

        Assert.Equal(5, snapshots.Select(s => s.State).Distinct().Count());
        Assert.Equal(5, snapshots.Select(s => s.StatusLine).Distinct(StringComparer.Ordinal).Count());

        foreach (var s in snapshots)
        {
            AssertControlInvariant(s.PromptInputControl);
            AssertControlInvariant(s.PresetSelectorControl);
            AssertControlInvariant(s.GenerateControl);
            AssertControlInvariant(s.CancelControl);
        }
    }

    [Fact]
    public void Generate_GeneratingEnablesCancelAndDisablesNewGeneration()
    {
        var snapshot = WebGeneratePageStateModel.Evaluate(new(
            BackendOnline: true,
            IsGuestReadOnly: false,
            SelectedKind: WebGenerateMediaKind.Music,
            SelectedPresetId: "music-track",
            HasCompatibleModel: true,
            IsGenerating: true,
            HasPrompt: true));

        Assert.Equal(WebGeneratePageState.Generating, snapshot.State);
        Assert.Equal("music-track", snapshot.ActivePreset.Id);
        Assert.Equal("cancel-generation", snapshot.PrimaryAction.Id);
        Assert.True(snapshot.CancelControl.IsEnabled);
        Assert.False(snapshot.GenerateControl.IsEnabled);
        Assert.False(snapshot.PromptInputControl.IsEnabled);
        Assert.False(snapshot.PresetSelectorControl.IsEnabled);
    }

    [Fact]
    public void Generate_ReadyWithEmptyPromptDisablesGenerateWithReason()
    {
        var snapshot = WebGeneratePageStateModel.Evaluate(new(
            BackendOnline: true,
            IsGuestReadOnly: false,
            SelectedKind: WebGenerateMediaKind.Voice,
            SelectedPresetId: "voice-expressive",
            HasCompatibleModel: true,
            IsGenerating: false,
            HasPrompt: false));

        Assert.Equal(WebGeneratePageState.Ready, snapshot.State);
        Assert.True(snapshot.PromptInputControl.IsEnabled);
        Assert.True(snapshot.PresetSelectorControl.IsEnabled);
        Assert.False(snapshot.GenerateControl.IsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.GenerateControl.DisabledReason));
        Assert.False(snapshot.PrimaryAction.IsEnabled);
    }

    #endregion

    #region Models Page

    [Fact]
    public void Models_AllStatesHaveDistinctStatusLinesAndValidControls()
    {
        var installedLoaded = new WebModelItemInput("m1", "Whisper Large", WebModelBadge.Store, WebModelLocation.Installed, IsLoaded: true);
        var installedIdle = new WebModelItemInput("m2", "Custom Voice", WebModelBadge.Personal, WebModelLocation.Installed, IsLoaded: false);
        var remoteModel = new WebModelItemInput("m3", "Music Base", WebModelBadge.Store, WebModelLocation.Remote, IsLoaded: false);
        var busyModel = new WebModelItemInput("m4", "Video Fast", WebModelBadge.Store, WebModelLocation.Installed, IsLoaded: false, IsBusy: true);

        var snapshots = new[]
        {
            WebModelsPageStateModel.Evaluate(new(false, false, [installedLoaded])),
            WebModelsPageStateModel.Evaluate(new(true, true, [installedLoaded])),
            WebModelsPageStateModel.Evaluate(new(true, false, [installedLoaded, installedIdle], PendingRemoveModelId: "m2")),
            WebModelsPageStateModel.Evaluate(new(true, false, [busyModel])),
            WebModelsPageStateModel.Evaluate(new(true, false, [])),
            WebModelsPageStateModel.Evaluate(new(true, false, [installedLoaded, installedIdle, remoteModel]))
        };

        Assert.Equal(6, snapshots.Select(s => s.State).Distinct().Count());
        Assert.Equal(6, snapshots.Select(s => s.StatusLine).Distinct(StringComparer.Ordinal).Count());

        foreach (var s in snapshots)
        {
            AssertControlInvariant(s.ConfirmRemoveControl);
            AssertControlInvariant(s.CancelRemoveControl);
            foreach (var item in s.Items)
            {
                AssertControlInvariant(item.LoadControl);
                AssertControlInvariant(item.UnloadControl);
                AssertControlInvariant(item.RemoveControl);
                Assert.True(item.RequiresRemoveConfirmation);
            }
        }
    }

    [Fact]
    public void Models_ReadyDistinguishesStorePersonalInstalledAndRemoteControls()
    {
        var models = new[]
        {
            new WebModelItemInput("m1", "Store Loaded", WebModelBadge.Store, WebModelLocation.Installed, IsLoaded: true),
            new WebModelItemInput("m2", "Personal Idle", WebModelBadge.Personal, WebModelLocation.Installed, IsLoaded: false),
            new WebModelItemInput("m3", "Remote Catalog", WebModelBadge.Store, WebModelLocation.Remote, IsLoaded: false)
        };

        var snapshot = WebModelsPageStateModel.Evaluate(new(true, false, models));

        Assert.Equal(WebModelsPageState.Ready, snapshot.State);
        Assert.Equal("Store", snapshot.Items[0].BadgeLabel);
        Assert.False(snapshot.Items[0].LoadControl.IsEnabled);
        Assert.True(snapshot.Items[0].UnloadControl.IsEnabled);
        Assert.True(snapshot.Items[0].RemoveControl.IsEnabled);

        Assert.Equal("Personal", snapshot.Items[1].BadgeLabel);
        Assert.True(snapshot.Items[1].LoadControl.IsEnabled);
        Assert.False(snapshot.Items[1].UnloadControl.IsEnabled);
        Assert.True(snapshot.Items[1].RemoveControl.IsEnabled);

        Assert.False(snapshot.Items[2].LoadControl.IsEnabled);
        Assert.False(snapshot.Items[2].UnloadControl.IsEnabled);
        Assert.False(snapshot.Items[2].RemoveControl.IsEnabled);
    }

    [Fact]
    public void Models_ConfirmingRemoveRequiresExplicitConfirmationAndLocksOtherControls()
    {
        var models = new[]
        {
            new WebModelItemInput("m1", "Local Model", WebModelBadge.Personal, WebModelLocation.Installed, IsLoaded: false)
        };

        var snapshot = WebModelsPageStateModel.Evaluate(new(true, false, models, PendingRemoveModelId: "m1"));

        Assert.Equal(WebModelsPageState.ConfirmingRemove, snapshot.State);
        Assert.Equal("m1", snapshot.PendingRemoveModelId);
        Assert.Equal("confirm-remove", snapshot.PrimaryAction.Id);
        Assert.True(snapshot.ConfirmRemoveControl.IsEnabled);
        Assert.True(snapshot.CancelRemoveControl.IsEnabled);
        Assert.False(snapshot.Items[0].LoadControl.IsEnabled);
        Assert.False(snapshot.Items[0].RemoveControl.IsEnabled);
    }

    #endregion

    #region Settings Page

    [Fact]
    public void Settings_AllStatesHaveDistinctStatusLinesAndKeepAppearanceEnabled()
    {
        var snapshots = new[]
        {
            WebSettingsPageStateModel.Evaluate(new(false, false, WebAppearanceTheme.Dark, WebMotionPreference.Reduced, false, false, true, false, @"\\nas\media", true)),
            WebSettingsPageStateModel.Evaluate(new(true, true, WebAppearanceTheme.Light, WebMotionPreference.Full, true, false, false, true, @"\\nas\media", true)),
            WebSettingsPageStateModel.Evaluate(new(true, false, WebAppearanceTheme.System, WebMotionPreference.Full, true, true, true, false, @"\\bad\path", false)),
            WebSettingsPageStateModel.Evaluate(new(true, false, WebAppearanceTheme.Dark, WebMotionPreference.Full, true, false, true, false, @"\\nas\media", true)),
            WebSettingsPageStateModel.Evaluate(new(true, false, WebAppearanceTheme.System, WebMotionPreference.Reduced, true, true, true, false, @"\\nas\media", true))
        };

        Assert.Equal(5, snapshots.Select(s => s.State).Distinct().Count());
        Assert.Equal(5, snapshots.Select(s => s.StatusLine).Distinct(StringComparer.Ordinal).Count());

        foreach (var s in snapshots)
        {
            Assert.True(s.ThemeControl.IsEnabled);
            Assert.True(s.MotionControl.IsEnabled);
            AssertControlInvariant(s.GuestReadOnlyToggleControl);
            AssertControlInvariant(s.NasPathControl);
            AssertControlInvariant(s.SaveSettingsControl);
        }
    }

    [Theory]
    [InlineData(false, true, true, WebConnectionMode.Offline)]
    [InlineData(true, true, false, WebConnectionMode.LanOnly)]
    [InlineData(true, false, true, WebConnectionMode.RelayOnly)]
    [InlineData(true, true, true, WebConnectionMode.LanAndRelay)]
    public void Settings_ConnectionModeReflectsLanAndRelayState(
        bool backendOnline,
        bool lanConnected,
        bool relayConnected,
        WebConnectionMode expectedMode)
    {
        var snapshot = WebSettingsPageStateModel.Evaluate(new(
            BackendOnline: backendOnline,
            IsGuestReadOnly: false,
            Theme: WebAppearanceTheme.System,
            Motion: WebMotionPreference.Full,
            LanConnected: lanConnected,
            RelayConnected: relayConnected,
            RelayEnabled: relayConnected,
            GuestReadOnlyEnabled: false,
            NasPath: @"\\nas\share",
            NasPathValid: true));

        Assert.Equal(expectedMode, snapshot.ConnectionMode);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.ConnectionSummary));
    }

    [Fact]
    public void Settings_InvalidNasPathDisablesSaveWithReasonTooltip()
    {
        var snapshot = WebSettingsPageStateModel.Evaluate(new(
            BackendOnline: true,
            IsGuestReadOnly: false,
            Theme: WebAppearanceTheme.Dark,
            Motion: WebMotionPreference.Reduced,
            LanConnected: true,
            RelayConnected: true,
            RelayEnabled: true,
            GuestReadOnlyEnabled: false,
            NasPath: @"\\missing\share",
            NasPathValid: false));

        Assert.Equal(WebSettingsPageState.NasPathInvalid, snapshot.State);
        Assert.Equal("validate-nas-path", snapshot.PrimaryAction.Id);
        Assert.True(snapshot.NasPathControl.IsEnabled);
        Assert.False(snapshot.SaveSettingsControl.IsEnabled);
        Assert.Contains("NAS", snapshot.SaveSettingsControl.DisabledReason, StringComparison.OrdinalIgnoreCase);
    }

    #endregion
}
