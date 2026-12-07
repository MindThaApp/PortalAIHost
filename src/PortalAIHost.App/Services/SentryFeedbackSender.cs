using Portal.AiHost.CrashReports;

namespace PortalAIHost.App.Services;

/// <summary>Sends user feedback through the existing Sentry channel via <see cref="CrashReporting"/>.</summary>
public sealed class SentryFeedbackSender : IFeedbackSender
{
    public bool IsAvailable => CrashReporting.IsAvailable;

    public bool IsEnabled => CrashReporting.IsEnabled;

    public async Task<FeedbackSendStatus> SendAsync(FeedbackPayload payload, byte[]? screenshotPng, CancellationToken ct = default)
    {
        var result = await CrashReporting.SendFeedbackAsync(
            payload.Kind.ToString().ToLowerInvariant(),
            payload.WireMessage,
            payload.ScreenshotIncluded ? screenshotPng : null,
            ct).ConfigureAwait(false);

        return result switch
        {
            CrashFeedbackResult.Sent => FeedbackSendStatus.Sent,
            CrashFeedbackResult.OptedOut => FeedbackSendStatus.OptedOut,
            CrashFeedbackResult.Unavailable => FeedbackSendStatus.Unavailable,
            CrashFeedbackResult.EmptyMessage => FeedbackSendStatus.EmptyMessage,
            _ => FeedbackSendStatus.Failed,
        };
    }
}
