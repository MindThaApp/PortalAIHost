namespace Portal.AiHost.Server.WebUi;

/// <summary>Explicit enablement and disabled-reason tooltip for a browser UI control.</summary>
public sealed record WebControlEnablement(bool IsEnabled, string? DisabledReason = null)
{
    public static WebControlEnablement Enabled() => new(true, null);

    public static WebControlEnablement Disabled(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        return new(false, reason);
    }
}

/// <summary>Single primary action surfaced for the active page state.</summary>
public sealed record WebPrimaryAction(string Id, string Label, bool IsEnabled, string? DisabledReason = null);

#region Transcript Page

public enum WebTranscriptPageState
{
    BackendOffline,
    NoMediaSelected,
    Transcribing,
    GuestReadOnly,
    PendingOverdubApproval,
    Ready
}

public sealed record WebTranscriptPageInput(
    bool BackendOnline,
    bool HasMedia,
    bool IsTranscribing,
    bool IsGuestReadOnly,
    int PendingOverdubSpanCount,
    bool HasOverdubPreviewAudio,
    bool HasUnsavedEdits);

public sealed record WebTranscriptPageSnapshot(
    WebTranscriptPageState State,
    string StatusLine,
    WebPrimaryAction PrimaryAction,
    WebControlEnablement EditTextControl,
    WebControlEnablement ApproveOverdubControl,
    WebControlEnablement PlayBeforeAfterControl,
    WebControlEnablement SaveTranscriptControl);

public static class WebTranscriptPageStateModel
{
    private const string OfflineReason = "Host is offline. Reconnect before changing or playing transcripts.";
    private const string NoMediaReason = "Select an audio or video item first.";
    private const string TranscribingReason = "Wait for transcription to finish before editing.";
    private const string GuestReadOnlyReason = "Guest read-only mode disables transcript edits and overdub approval.";
    private const string NoPendingOverdubReason = "There are no pending overdub spans to approve.";
    private const string NoOverdubAudioReason = "No overdub preview audio is available for before/after playback.";
    private const string NoUnsavedEditsReason = "There are no unsaved transcript changes.";

    public static WebTranscriptPageSnapshot Evaluate(WebTranscriptPageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!input.BackendOnline)
        {
            return new WebTranscriptPageSnapshot(
                State: WebTranscriptPageState.BackendOffline,
                StatusLine: "Host is offline. Transcript editing and playback are unavailable.",
                PrimaryAction: new WebPrimaryAction("reconnect", "Reconnect", true),
                EditTextControl: WebControlEnablement.Disabled(OfflineReason),
                ApproveOverdubControl: WebControlEnablement.Disabled(OfflineReason),
                PlayBeforeAfterControl: WebControlEnablement.Disabled(OfflineReason),
                SaveTranscriptControl: WebControlEnablement.Disabled(OfflineReason));
        }

        if (!input.HasMedia)
        {
            return new WebTranscriptPageSnapshot(
                State: WebTranscriptPageState.NoMediaSelected,
                StatusLine: "No media item selected. Choose a recording to view or edit its transcript.",
                PrimaryAction: new WebPrimaryAction("select-media", "Select media", true),
                EditTextControl: WebControlEnablement.Disabled(NoMediaReason),
                ApproveOverdubControl: WebControlEnablement.Disabled(NoMediaReason),
                PlayBeforeAfterControl: WebControlEnablement.Disabled(NoMediaReason),
                SaveTranscriptControl: WebControlEnablement.Disabled(NoMediaReason));
        }

        if (input.IsTranscribing)
        {
            return new WebTranscriptPageSnapshot(
                State: WebTranscriptPageState.Transcribing,
                StatusLine: "Transcribing selected media. Editing and playback will unlock when finished.",
                PrimaryAction: new WebPrimaryAction("cancel-transcription", "Cancel", !input.IsGuestReadOnly,
                    input.IsGuestReadOnly ? GuestReadOnlyReason : null),
                EditTextControl: WebControlEnablement.Disabled(TranscribingReason),
                ApproveOverdubControl: WebControlEnablement.Disabled(TranscribingReason),
                PlayBeforeAfterControl: WebControlEnablement.Disabled(TranscribingReason),
                SaveTranscriptControl: WebControlEnablement.Disabled(TranscribingReason));
        }

        var playBeforeAfter = input.HasOverdubPreviewAudio
            ? WebControlEnablement.Enabled()
            : WebControlEnablement.Disabled(NoOverdubAudioReason);

        if (input.IsGuestReadOnly)
        {
            return new WebTranscriptPageSnapshot(
                State: WebTranscriptPageState.GuestReadOnly,
                StatusLine: "Guest read-only mode is active. You can review and play audio, but editing and overdub approval are disabled.",
                PrimaryAction: new WebPrimaryAction("play-before-after", "Play before/after",
                    playBeforeAfter.IsEnabled, playBeforeAfter.DisabledReason),
                EditTextControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                ApproveOverdubControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                PlayBeforeAfterControl: playBeforeAfter,
                SaveTranscriptControl: WebControlEnablement.Disabled(GuestReadOnlyReason));
        }

        var saveControl = input.HasUnsavedEdits
            ? WebControlEnablement.Enabled()
            : WebControlEnablement.Disabled(NoUnsavedEditsReason);

        if (input.PendingOverdubSpanCount > 0)
        {
            var spanWord = input.PendingOverdubSpanCount == 1 ? "span" : "spans";
            return new WebTranscriptPageSnapshot(
                State: WebTranscriptPageState.PendingOverdubApproval,
                StatusLine: $"{input.PendingOverdubSpanCount} overdub {spanWord} waiting for review and approval.",
                PrimaryAction: new WebPrimaryAction("approve-overdub", "Approve overdub", true),
                EditTextControl: WebControlEnablement.Enabled(),
                ApproveOverdubControl: WebControlEnablement.Enabled(),
                PlayBeforeAfterControl: playBeforeAfter,
                SaveTranscriptControl: saveControl);
        }

        return new WebTranscriptPageSnapshot(
            State: WebTranscriptPageState.Ready,
            StatusLine: "Transcript is ready for editing and playback.",
            PrimaryAction: new WebPrimaryAction("save-transcript", "Save",
                saveControl.IsEnabled, saveControl.DisabledReason),
            EditTextControl: WebControlEnablement.Enabled(),
            ApproveOverdubControl: WebControlEnablement.Disabled(NoPendingOverdubReason),
            PlayBeforeAfterControl: playBeforeAfter,
            SaveTranscriptControl: saveControl);
    }
}

#endregion

#region Generate Page

public enum WebGenerateMediaKind
{
    Image,
    Video,
    Music,
    Voice
}

public enum WebGeneratePageState
{
    BackendOffline,
    GuestReadOnly,
    NoModelInstalled,
    Generating,
    Ready
}

public sealed record WebGeneratePreset(
    string Id,
    string Label,
    WebGenerateMediaKind Kind,
    string Summary);

public sealed record WebGeneratePageInput(
    bool BackendOnline,
    bool IsGuestReadOnly,
    WebGenerateMediaKind SelectedKind,
    string? SelectedPresetId,
    bool HasCompatibleModel,
    bool IsGenerating,
    bool HasPrompt);

public sealed record WebGeneratePageSnapshot(
    WebGeneratePageState State,
    WebGenerateMediaKind SelectedKind,
    WebGeneratePreset ActivePreset,
    string StatusLine,
    WebPrimaryAction PrimaryAction,
    WebControlEnablement PromptInputControl,
    WebControlEnablement PresetSelectorControl,
    WebControlEnablement GenerateControl,
    WebControlEnablement CancelControl);

public static class WebGeneratePageStateModel
{
    private const string OfflineReason = "Host is offline. Reconnect before starting generation.";
    private const string GuestReadOnlyReason = "Guest read-only mode disables media generation.";
    private const string NoModelReason = "Install a compatible model for this media type first.";
    private const string GeneratingReason = "A generation job is already running.";
    private const string NotGeneratingReason = "No generation job is currently running.";
    private const string EmptyPromptReason = "Enter a prompt before generating.";

    public static IReadOnlyList<WebGeneratePreset> Presets { get; } =
    [
        new("image-fast", "Fast draft", WebGenerateMediaKind.Image, "Quick 1024x1024 preview"),
        new("image-detail", "High detail", WebGenerateMediaKind.Image, "Balanced detail and texture"),
        new("video-clip", "Short clip", WebGenerateMediaKind.Video, "4-second 720p clip"),
        new("video-smooth", "Smooth motion", WebGenerateMediaKind.Video, "8-second high-frame clip"),
        new("music-loop", "Instrumental loop", WebGenerateMediaKind.Music, "30-second seamless loop"),
        new("music-track", "Full track", WebGenerateMediaKind.Music, "2-minute stereo arrangement"),
        new("voice-narration", "Clean narration", WebGenerateMediaKind.Voice, "Studio speech preset"),
        new("voice-expressive", "Expressive read", WebGenerateMediaKind.Voice, "Dynamic cadence preset")
    ];

    public static IReadOnlyList<WebGeneratePreset> GetPresetsFor(WebGenerateMediaKind kind) =>
        Presets.Where(p => p.Kind == kind).ToArray();

    public static WebGeneratePreset ResolvePreset(WebGenerateMediaKind kind, string? presetId)
    {
        if (!string.IsNullOrWhiteSpace(presetId))
        {
            var match = Presets.FirstOrDefault(p =>
                p.Kind == kind && string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return Presets.First(p => p.Kind == kind);
    }

    public static WebGeneratePageSnapshot Evaluate(WebGeneratePageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var preset = ResolvePreset(input.SelectedKind, input.SelectedPresetId);

        if (!input.BackendOnline)
        {
            return new WebGeneratePageSnapshot(
                State: WebGeneratePageState.BackendOffline,
                SelectedKind: input.SelectedKind,
                ActivePreset: preset,
                StatusLine: "Generation host is offline. Reconnect to create media.",
                PrimaryAction: new WebPrimaryAction("reconnect", "Reconnect", true),
                PromptInputControl: WebControlEnablement.Disabled(OfflineReason),
                PresetSelectorControl: WebControlEnablement.Disabled(OfflineReason),
                GenerateControl: WebControlEnablement.Disabled(OfflineReason),
                CancelControl: WebControlEnablement.Disabled(OfflineReason));
        }

        if (input.IsGuestReadOnly)
        {
            return new WebGeneratePageSnapshot(
                State: WebGeneratePageState.GuestReadOnly,
                SelectedKind: input.SelectedKind,
                ActivePreset: preset,
                StatusLine: "Guest read-only mode is active. Starting new generation jobs is disabled.",
                PrimaryAction: new WebPrimaryAction("switch-owner", "Sign in as owner", true),
                PromptInputControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                PresetSelectorControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                GenerateControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                CancelControl: WebControlEnablement.Disabled(GuestReadOnlyReason));
        }

        if (!input.HasCompatibleModel)
        {
            var kindName = input.SelectedKind.ToString().ToLowerInvariant();
            return new WebGeneratePageSnapshot(
                State: WebGeneratePageState.NoModelInstalled,
                SelectedKind: input.SelectedKind,
                ActivePreset: preset,
                StatusLine: $"No {kindName} model is installed. Install one on the Models page to continue.",
                PrimaryAction: new WebPrimaryAction("open-models", "Open Models", true),
                PromptInputControl: WebControlEnablement.Disabled(NoModelReason),
                PresetSelectorControl: WebControlEnablement.Disabled(NoModelReason),
                GenerateControl: WebControlEnablement.Disabled(NoModelReason),
                CancelControl: WebControlEnablement.Disabled(NotGeneratingReason));
        }

        if (input.IsGenerating)
        {
            var kindName = input.SelectedKind.ToString().ToLowerInvariant();
            return new WebGeneratePageSnapshot(
                State: WebGeneratePageState.Generating,
                SelectedKind: input.SelectedKind,
                ActivePreset: preset,
                StatusLine: $"Generating {kindName} with preset '{preset.Label}'.",
                PrimaryAction: new WebPrimaryAction("cancel-generation", "Cancel", true),
                PromptInputControl: WebControlEnablement.Disabled(GeneratingReason),
                PresetSelectorControl: WebControlEnablement.Disabled(GeneratingReason),
                GenerateControl: WebControlEnablement.Disabled(GeneratingReason),
                CancelControl: WebControlEnablement.Enabled());
        }

        var generateControl = input.HasPrompt
            ? WebControlEnablement.Enabled()
            : WebControlEnablement.Disabled(EmptyPromptReason);

        return new WebGeneratePageSnapshot(
            State: WebGeneratePageState.Ready,
            SelectedKind: input.SelectedKind,
            ActivePreset: preset,
            StatusLine: $"Ready to generate {input.SelectedKind.ToString().ToLowerInvariant()} using '{preset.Label}'.",
            PrimaryAction: new WebPrimaryAction("start-generation", "Generate",
                generateControl.IsEnabled, generateControl.DisabledReason),
            PromptInputControl: WebControlEnablement.Enabled(),
            PresetSelectorControl: WebControlEnablement.Enabled(),
            GenerateControl: generateControl,
            CancelControl: WebControlEnablement.Disabled(NotGeneratingReason));
    }
}

#endregion

#region Models Page

public enum WebModelBadge
{
    Store,
    Personal
}

public enum WebModelLocation
{
    Installed,
    Remote
}

public enum WebModelsPageState
{
    BackendOffline,
    GuestReadOnly,
    ConfirmingRemove,
    Busy,
    Empty,
    Ready
}

public sealed record WebModelItemInput(
    string ModelId,
    string DisplayName,
    WebModelBadge Badge,
    WebModelLocation Location,
    bool IsLoaded,
    bool IsBusy = false);

public sealed record WebModelItemControls(
    string ModelId,
    string DisplayName,
    WebModelBadge Badge,
    string BadgeLabel,
    WebModelLocation Location,
    bool IsLoaded,
    WebControlEnablement LoadControl,
    WebControlEnablement UnloadControl,
    WebControlEnablement RemoveControl,
    bool RequiresRemoveConfirmation);

public sealed record WebModelsPageInput(
    bool BackendOnline,
    bool IsGuestReadOnly,
    IReadOnlyList<WebModelItemInput> Models,
    string? PendingRemoveModelId = null);

public sealed record WebModelsPageSnapshot(
    WebModelsPageState State,
    string StatusLine,
    WebPrimaryAction PrimaryAction,
    string? PendingRemoveModelId,
    WebControlEnablement ConfirmRemoveControl,
    WebControlEnablement CancelRemoveControl,
    IReadOnlyList<WebModelItemControls> Items);

public static class WebModelsPageStateModel
{
    private const string OfflineReason = "Host is offline. Reconnect to manage models.";
    private const string GuestReadOnlyReason = "Guest read-only mode disables loading, unloading, and removing models.";
    private const string RemoteNotInstalledReason = "Download this remote model before loading or removing it.";
    private const string AlreadyLoadedReason = "Model is already loaded in memory.";
    private const string NotLoadedReason = "Model is not currently loaded.";
    private const string ModelBusyReason = "Wait for the current model operation to finish.";
    private const string ConfirmingOtherReason = "Finish or cancel the pending model removal first.";
    private const string NoPendingRemoveReason = "No model is awaiting removal confirmation.";

    public static string GetBadgeLabel(WebModelBadge badge) => badge switch
    {
        WebModelBadge.Store => "Store",
        WebModelBadge.Personal => "Personal",
        _ => badge.ToString()
    };

    public static WebModelsPageSnapshot Evaluate(WebModelsPageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Models);

        if (!input.BackendOnline)
        {
            var offlineItems = input.Models.Select(m => BuildItemControls(
                m,
                WebControlEnablement.Disabled(OfflineReason),
                WebControlEnablement.Disabled(OfflineReason),
                WebControlEnablement.Disabled(OfflineReason))).ToArray();

            return new WebModelsPageSnapshot(
                State: WebModelsPageState.BackendOffline,
                StatusLine: "Host is offline. Installed and remote model controls are unavailable.",
                PrimaryAction: new WebPrimaryAction("reconnect", "Reconnect", true),
                PendingRemoveModelId: null,
                ConfirmRemoveControl: WebControlEnablement.Disabled(OfflineReason),
                CancelRemoveControl: WebControlEnablement.Disabled(OfflineReason),
                Items: offlineItems);
        }

        if (input.IsGuestReadOnly)
        {
            var guestItems = input.Models.Select(m => BuildItemControls(
                m,
                WebControlEnablement.Disabled(GuestReadOnlyReason),
                WebControlEnablement.Disabled(GuestReadOnlyReason),
                WebControlEnablement.Disabled(GuestReadOnlyReason))).ToArray();

            return new WebModelsPageSnapshot(
                State: WebModelsPageState.GuestReadOnly,
                StatusLine: "Guest read-only mode is active. You can inspect models, but load, unload, and remove are disabled.",
                PrimaryAction: new WebPrimaryAction("switch-owner", "Sign in as owner", true),
                PendingRemoveModelId: null,
                ConfirmRemoveControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                CancelRemoveControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                Items: guestItems);
        }

        var pendingRemoveModel = string.IsNullOrWhiteSpace(input.PendingRemoveModelId)
            ? null
            : input.Models.FirstOrDefault(m =>
                m.Location == WebModelLocation.Installed &&
                string.Equals(m.ModelId, input.PendingRemoveModelId, StringComparison.OrdinalIgnoreCase));

        if (pendingRemoveModel is not null)
        {
            var lockedItems = input.Models.Select(m => BuildItemControls(
                m,
                WebControlEnablement.Disabled(ConfirmingOtherReason),
                WebControlEnablement.Disabled(ConfirmingOtherReason),
                WebControlEnablement.Disabled(ConfirmingOtherReason))).ToArray();

            return new WebModelsPageSnapshot(
                State: WebModelsPageState.ConfirmingRemove,
                StatusLine: $"Confirm removal of '{pendingRemoveModel.DisplayName}'. This deletes the local copy after confirmation.",
                PrimaryAction: new WebPrimaryAction("confirm-remove", "Confirm remove", true),
                PendingRemoveModelId: pendingRemoveModel.ModelId,
                ConfirmRemoveControl: WebControlEnablement.Enabled(),
                CancelRemoveControl: WebControlEnablement.Enabled(),
                Items: lockedItems);
        }

        var anyBusy = input.Models.Any(m => m.IsBusy);
        var items = input.Models.Select(m => EvaluateItem(m)).ToArray();

        if (anyBusy)
        {
            return new WebModelsPageSnapshot(
                State: WebModelsPageState.Busy,
                StatusLine: "A model operation is in progress. Busy items are temporarily locked.",
                PrimaryAction: new WebPrimaryAction("refresh-models", "Refresh", true),
                PendingRemoveModelId: null,
                ConfirmRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
                CancelRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
                Items: items);
        }

        if (items.Length == 0)
        {
            return new WebModelsPageSnapshot(
                State: WebModelsPageState.Empty,
                StatusLine: "No installed or remote models were found.",
                PrimaryAction: new WebPrimaryAction("refresh-models", "Refresh catalog", true),
                PendingRemoveModelId: null,
                ConfirmRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
                CancelRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
                Items: items);
        }

        var installedCount = items.Count(i => i.Location == WebModelLocation.Installed);
        var remoteCount = items.Length - installedCount;
        return new WebModelsPageSnapshot(
            State: WebModelsPageState.Ready,
            StatusLine: $"Showing {installedCount} installed and {remoteCount} remote models.",
            PrimaryAction: new WebPrimaryAction("refresh-models", "Refresh", true),
            PendingRemoveModelId: null,
            ConfirmRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
            CancelRemoveControl: WebControlEnablement.Disabled(NoPendingRemoveReason),
            Items: items);
    }

    private static WebModelItemControls EvaluateItem(WebModelItemInput model)
    {
        if (model.IsBusy)
        {
            return BuildItemControls(
                model,
                WebControlEnablement.Disabled(ModelBusyReason),
                WebControlEnablement.Disabled(ModelBusyReason),
                WebControlEnablement.Disabled(ModelBusyReason));
        }

        if (model.Location == WebModelLocation.Remote)
        {
            return BuildItemControls(
                model,
                WebControlEnablement.Disabled(RemoteNotInstalledReason),
                WebControlEnablement.Disabled(RemoteNotInstalledReason),
                WebControlEnablement.Disabled(RemoteNotInstalledReason));
        }

        var loadControl = model.IsLoaded
            ? WebControlEnablement.Disabled(AlreadyLoadedReason)
            : WebControlEnablement.Enabled();

        var unloadControl = model.IsLoaded
            ? WebControlEnablement.Enabled()
            : WebControlEnablement.Disabled(NotLoadedReason);

        return BuildItemControls(
            model,
            loadControl,
            unloadControl,
            WebControlEnablement.Enabled());
    }

    private static WebModelItemControls BuildItemControls(
        WebModelItemInput model,
        WebControlEnablement load,
        WebControlEnablement unload,
        WebControlEnablement remove) =>
        new(
            ModelId: model.ModelId,
            DisplayName: model.DisplayName,
            Badge: model.Badge,
            BadgeLabel: GetBadgeLabel(model.Badge),
            Location: model.Location,
            IsLoaded: model.IsLoaded,
            LoadControl: load,
            UnloadControl: unload,
            RemoveControl: remove,
            RequiresRemoveConfirmation: true);
}

#endregion

#region Settings Page

public enum WebAppearanceTheme
{
    System,
    Light,
    Dark
}

public enum WebMotionPreference
{
    Full,
    Reduced
}

public enum WebConnectionMode
{
    Offline,
    LanOnly,
    RelayOnly,
    LanAndRelay
}

public enum WebSettingsPageState
{
    BackendOffline,
    GuestReadOnly,
    NasPathInvalid,
    RelayDisconnected,
    Ready
}

public sealed record WebSettingsPageInput(
    bool BackendOnline,
    bool IsGuestReadOnly,
    WebAppearanceTheme Theme,
    WebMotionPreference Motion,
    bool LanConnected,
    bool RelayConnected,
    bool RelayEnabled,
    bool GuestReadOnlyEnabled,
    string? NasPath,
    bool NasPathValid);

public sealed record WebSettingsPageSnapshot(
    WebSettingsPageState State,
    string StatusLine,
    WebPrimaryAction PrimaryAction,
    WebAppearanceTheme Theme,
    WebMotionPreference Motion,
    WebConnectionMode ConnectionMode,
    string ConnectionSummary,
    WebControlEnablement ThemeControl,
    WebControlEnablement MotionControl,
    WebControlEnablement GuestReadOnlyToggleControl,
    WebControlEnablement NasPathControl,
    WebControlEnablement SaveSettingsControl);

public static class WebSettingsPageStateModel
{
    private const string OfflineReason = "Host is offline. Reconnect before changing host settings.";
    private const string GuestReadOnlyReason = "Guest read-only mode only allows local appearance changes.";
    private const string InvalidNasPathReason = "Enter a valid NAS folder path before saving.";

    public static WebSettingsPageSnapshot Evaluate(WebSettingsPageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var connectionMode = ResolveConnectionMode(input.BackendOnline, input.LanConnected, input.RelayConnected);
        var connectionSummary = FormatConnectionSummary(connectionMode);

        // Theme and motion are local browser preferences and remain adjustable in every state.
        var themeControl = WebControlEnablement.Enabled();
        var motionControl = WebControlEnablement.Enabled();

        if (!input.BackendOnline)
        {
            return new WebSettingsPageSnapshot(
                State: WebSettingsPageState.BackendOffline,
                StatusLine: "Host is offline. Appearance preferences stay available, but host settings are locked.",
                PrimaryAction: new WebPrimaryAction("reconnect", "Reconnect", true),
                Theme: input.Theme,
                Motion: input.Motion,
                ConnectionMode: connectionMode,
                ConnectionSummary: connectionSummary,
                ThemeControl: themeControl,
                MotionControl: motionControl,
                GuestReadOnlyToggleControl: WebControlEnablement.Disabled(OfflineReason),
                NasPathControl: WebControlEnablement.Disabled(OfflineReason),
                SaveSettingsControl: WebControlEnablement.Disabled(OfflineReason));
        }

        if (input.IsGuestReadOnly)
        {
            return new WebSettingsPageSnapshot(
                State: WebSettingsPageState.GuestReadOnly,
                StatusLine: "Guest read-only mode is active. You can change theme and motion, but host settings are disabled.",
                PrimaryAction: new WebPrimaryAction("switch-owner", "Sign in as owner", true),
                Theme: input.Theme,
                Motion: input.Motion,
                ConnectionMode: connectionMode,
                ConnectionSummary: connectionSummary,
                ThemeControl: themeControl,
                MotionControl: motionControl,
                GuestReadOnlyToggleControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                NasPathControl: WebControlEnablement.Disabled(GuestReadOnlyReason),
                SaveSettingsControl: WebControlEnablement.Disabled(GuestReadOnlyReason));
        }

        var hasNasPath = !string.IsNullOrWhiteSpace(input.NasPath);
        if (hasNasPath && !input.NasPathValid)
        {
            return new WebSettingsPageSnapshot(
                State: WebSettingsPageState.NasPathInvalid,
                StatusLine: "The configured NAS path is unreachable or invalid. Fix the path before saving.",
                PrimaryAction: new WebPrimaryAction("validate-nas-path", "Verify NAS path", true),
                Theme: input.Theme,
                Motion: input.Motion,
                ConnectionMode: connectionMode,
                ConnectionSummary: connectionSummary,
                ThemeControl: themeControl,
                MotionControl: motionControl,
                GuestReadOnlyToggleControl: WebControlEnablement.Enabled(),
                NasPathControl: WebControlEnablement.Enabled(),
                SaveSettingsControl: WebControlEnablement.Disabled(InvalidNasPathReason));
        }

        if (input.RelayEnabled && !input.RelayConnected)
        {
            return new WebSettingsPageSnapshot(
                State: WebSettingsPageState.RelayDisconnected,
                StatusLine: "Relay is enabled but disconnected. Local LAN settings can still be saved.",
                PrimaryAction: new WebPrimaryAction("reconnect-relay", "Reconnect relay", true),
                Theme: input.Theme,
                Motion: input.Motion,
                ConnectionMode: connectionMode,
                ConnectionSummary: connectionSummary,
                ThemeControl: themeControl,
                MotionControl: motionControl,
                GuestReadOnlyToggleControl: WebControlEnablement.Enabled(),
                NasPathControl: WebControlEnablement.Enabled(),
                SaveSettingsControl: WebControlEnablement.Enabled());
        }

        return new WebSettingsPageSnapshot(
            State: WebSettingsPageState.Ready,
            StatusLine: $"Settings are ready. Connection: {connectionSummary}.",
            PrimaryAction: new WebPrimaryAction("save-settings", "Save settings", true),
            Theme: input.Theme,
            Motion: input.Motion,
            ConnectionMode: connectionMode,
            ConnectionSummary: connectionSummary,
            ThemeControl: themeControl,
            MotionControl: motionControl,
            GuestReadOnlyToggleControl: WebControlEnablement.Enabled(),
            NasPathControl: WebControlEnablement.Enabled(),
            SaveSettingsControl: WebControlEnablement.Enabled());
    }

    private static WebConnectionMode ResolveConnectionMode(bool backendOnline, bool lanConnected, bool relayConnected)
    {
        if (!backendOnline || (!lanConnected && !relayConnected))
        {
            return WebConnectionMode.Offline;
        }

        if (lanConnected && relayConnected)
        {
            return WebConnectionMode.LanAndRelay;
        }

        return lanConnected ? WebConnectionMode.LanOnly : WebConnectionMode.RelayOnly;
    }

    private static string FormatConnectionSummary(WebConnectionMode mode) => mode switch
    {
        WebConnectionMode.Offline => "Offline",
        WebConnectionMode.LanOnly => "LAN connected",
        WebConnectionMode.RelayOnly => "Relay connected",
        WebConnectionMode.LanAndRelay => "LAN and relay connected",
        _ => mode.ToString()
    };
}

#endregion
