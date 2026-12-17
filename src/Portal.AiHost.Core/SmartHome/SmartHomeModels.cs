using System;

namespace Portal.AiHost.Core.SmartHome;

public enum HomeMode
{
    Home,
    Away,
    Night,
    Holiday
}

public enum CameraStreamKind
{
    DirectOnvifRtsp,
    HomeAssistantCloudOnly,
    FrigateNvr
}

public enum RecordingMode
{
    Off,
    EventsOnly,
    Continuous24x7,
    ContinuousWithEventMarkers
}

public enum RecordingTargetKind
{
    LocalFolder,
    NasSmb,
    PcSpilloverBuffer,
    EncryptedCloud
}

public enum DetectionEventKind
{
    Person,
    Vehicle,
    Animal,
    Package,
    Motion,
    Doorbell,
    Deterrent
}

public enum DeterrentActionKind
{
    Sound,
    Light,
    WaterSprayer,
    NonContactVisualDecoy,
    MechanicalContact,
    Shock,
    Trap
}

public sealed record HomeCameraRecord(
    string Id,
    string Name,
    CameraStreamKind StreamKind,
    string StreamEndpoint,
    RecordingMode RecordingMode,
    bool IsOnline,
    DateTimeOffset? PausedUntilUtc = null)
{
    public bool IsCloudOnly => StreamKind == CameraStreamKind.HomeAssistantCloudOnly;

    public string CapabilityBadge => IsCloudOnly
        ? "Events & snapshots via Home Assistant — no local continuous RTSP"
        : StreamKind == CameraStreamKind.FrigateNvr
            ? "Frigate NVR stream & event feed"
            : "Local ONVIF / RTSP stream";
}

public sealed record RecordedClipRecord(
    string ClipId,
    string CameraId,
    string RelativePath,
    DateTimeOffset CreatedUtc,
    long SizeBytes,
    DetectionEventKind EventKind,
    bool IsProtected,
    bool IsRecycled = false,
    DateTimeOffset? RecycledUtc = null,
    string Description = "");

public sealed record HomeAuditEntry(
    DateTimeOffset TimestampUtc,
    string Action,
    string Actor,
    string Target,
    string Outcome,
    string Details);

public sealed record PhoneAlertPreferences(
    bool Enabled = false,
    bool IncludeMediaAttachments = false,
    bool PrivacyNoticeAcknowledged = false,
    TimeOnly? QuietHoursStart = null,
    TimeOnly? QuietHoursEnd = null)
{
    public const string VerbatimPrivacyNotice =
        "Phone push alerts are sent through Apple Push Notification service (APNs) or Google Firebase Cloud Messaging (FCM) (via the Home Assistant Companion app in v1). If you opt in to snapshot or clip attachments, that snapshot or clip preview travels through Apple or Google push servers to reach your phone. Leave attachments off—or disable phone push—to keep all camera images strictly on your local network and E2E relay.";
}

public sealed record SmartHomeConfiguration(
    string? HomeAssistantUrl = null,
    bool HasHomeAssistantToken = false,
    HomeMode Mode = HomeMode.Home,
    string? RecordingTargetPath = null,
    int RetentionDays = 14,
    long MaxStorageBytes = 500L * 1024 * 1024 * 1024,
    PhoneAlertPreferences? PhoneAlerts = null,
    bool FaceRecognitionOptIn = false,
    bool BiometricNoticeAcknowledged = false);
