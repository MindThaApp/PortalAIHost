using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Portal.AiHost.Core.SmartHome;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// ViewModel for the Smart Home, security cameras, recording, and phone-alerts surface.
/// Pure C# (no WinUI types) so every state and safety invariant is directly unit-tested.
/// </summary>
public sealed partial class SmartHomeViewModel : ObservableObject
{
    private readonly Func<DateTimeOffset> _now;
    private readonly IStrings? _strings;
    private readonly bool _isPersonalBuild;

    public SmartHomeViewModel(
        IStrings? strings = null,
        Func<DateTimeOffset>? now = null,
        bool? isPersonalBuildOverride = null)
    {
        _strings = strings;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _isPersonalBuild = isPersonalBuildOverride ?? !BuildFlavour.IsStoreBuild;

        RefreshState();
    }

    public bool IsPersonalBuild => _isPersonalBuild;
    public string PhoneAlertPrivacyNotice => PhoneAlertPreferences.VerbatimPrivacyNotice;

    [ObservableProperty] private bool _hasHubOrCameraConfigured;
    [ObservableProperty] private bool _isHomeAssistantConfigured;
    [ObservableProperty] private bool _isHomeAssistantReachable;
    [ObservableProperty] private bool _isRecordingTargetHealthy;

    [ObservableProperty] private HomeMode _activeMode = HomeMode.Home;
    [ObservableProperty] private bool _deterrentKillSwitchActive;
    [ObservableProperty] private bool _phoneAlertsEnabled;
    [ObservableProperty] private bool _phoneAlertMediaAttachmentsEnabled;
    [ObservableProperty] private bool _phoneAlertPrivacyNoticeAcknowledged;
    [ObservableProperty] private bool _faceRecognitionOptIn;
    [ObservableProperty] private bool _biometricNoticeAcknowledged;

    [ObservableProperty] private SmartHomeStateSnapshot _stateSnapshot = SmartHomeStateModel.Evaluate(
        hasHubOrCameraConfigured: false,
        isHomeAssistantConfigured: false,
        isHomeAssistantReachable: false,
        isRecordingTargetHealthy: false,
        isPersonalBuild: false);

    public string StatusText => _strings?.Get(StateSnapshot.StatusKey) is { Length: > 0 } s
        ? s
        : StateSnapshot.DefaultStatusText;

    public string PrimaryActionText => _strings?.Get(StateSnapshot.PrimaryActionKey) is { Length: > 0 } s
        ? s
        : StateSnapshot.DefaultPrimaryActionText;

    public bool CanEnableFaceRecognition =>
        SmartHomeSafetyLinter.CanEnableFaceRecognition(_isPersonalBuild, FaceRecognitionOptIn, BiometricNoticeAcknowledged);

    public ObservableCollection<HomeCameraRecord> Cameras { get; } = new();
    public ObservableCollection<HomeAuditEntry> AuditLog { get; } = new();

    public void RefreshState()
    {
        StateSnapshot = SmartHomeStateModel.Evaluate(
            hasHubOrCameraConfigured: HasHubOrCameraConfigured || Cameras.Count > 0,
            isHomeAssistantConfigured: IsHomeAssistantConfigured,
            isHomeAssistantReachable: IsHomeAssistantReachable,
            isRecordingTargetHealthy: IsRecordingTargetHealthy,
            isPersonalBuild: _isPersonalBuild);

        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PrimaryActionText));
        OnPropertyChanged(nameof(CanEnableFaceRecognition));
    }

    public bool TrySetMode(HomeMode mode, string actor = "user")
    {
        if (!StateSnapshot.CanChangeMode)
            return false;

        var previous = ActiveMode;
        ActiveMode = mode;
        AuditLog.Add(new HomeAuditEntry(
            _now(),
            "mode_change",
            actor,
            mode.ToString(),
            "allowed",
            $"Mode changed from {previous} to {mode}."));
        return true;
    }

    public void SetDeterrentKillSwitch(bool active, string actor = "user")
    {
        DeterrentKillSwitchActive = active;
        AuditLog.Add(new HomeAuditEntry(
            _now(),
            "deterrent_kill_switch",
            actor,
            "deterrent",
            active ? "disabled" : "armed",
            active ? "Deterrent disabled by user kill switch." : "Deterrent kill switch cleared."));
    }

    /// <summary>
    /// Enables or updates phone push alert preferences.
    /// Enabling snapshot/clip media attachments requires explicit acknowledgement of the APNs/FCM privacy notice.
    /// </summary>
    public bool TryUpdatePhoneAlerts(bool enabled, bool includeMediaAttachments, bool privacyNoticeAcknowledged)
    {
        if (!StateSnapshot.CanManagePhoneAlerts)
            return false;

        if (enabled && includeMediaAttachments && !privacyNoticeAcknowledged)
            return false;

        PhoneAlertsEnabled = enabled;
        PhoneAlertMediaAttachmentsEnabled = enabled && includeMediaAttachments;
        PhoneAlertPrivacyNoticeAcknowledged = privacyNoticeAcknowledged;

        AuditLog.Add(new HomeAuditEntry(
            _now(),
            "phone_alerts_update",
            "user",
            "phone_alerts",
            enabled ? "enabled" : "disabled",
            $"Enabled={PhoneAlertsEnabled}, MediaAttachments={PhoneAlertMediaAttachmentsEnabled}."));
        return true;
    }

    public SafetyLintResult LintAutomationAction(string domain, string service, string? entityId, bool isAutonomous = true)
    {
        var result = SmartHomeSafetyLinter.EvaluateAutomationAction(domain, service, entityId, isAutonomous);
        AuditLog.Add(new HomeAuditEntry(
            _now(),
            "automation_lint",
            "user",
            $"{domain}.{service}",
            result.ReasonCode,
            result.Explanation));
        return result;
    }
}
