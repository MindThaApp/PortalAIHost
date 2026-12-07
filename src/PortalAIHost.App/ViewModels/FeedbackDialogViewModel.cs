using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// View model for the in-app Send Feedback dialog: supports Idea / Problem / Praise, optional window-only screenshot,
/// optional opt-in single example inclusion (default false), live preview of what will be sent, and opt-out enforcement.
/// </summary>
public sealed partial class FeedbackDialogViewModel : ObservableObject
{
    private readonly IStrings _s;
    private readonly IFeedbackSender _sender;
    private readonly IWindowScreenshotCapturer? _capturer;
    private readonly string _appVersion;
    private readonly string _osDescription;
    private readonly FeedbackExampleContext? _example;
    private FeedbackScreenshot? _screenshot;

    public FeedbackDialogViewModel(
        IStrings strings,
        IFeedbackSender sender,
        IWindowScreenshotCapturer? capturer = null,
        FeedbackExampleContext? example = null,
        string? appVersion = null,
        string? osDescription = null)
    {
        _s = strings;
        _sender = sender;
        _capturer = capturer;
        _example = example;
        _appVersion = appVersion ?? Links.AppVersion;
        _osDescription = osDescription ?? $"Windows {Environment.OSVersion.Version}";
        KindChoices = [_s.Get("Vm_FeedbackKindIdea"), _s.Get("Vm_FeedbackKindProblem"), _s.Get("Vm_FeedbackKindPraise")];
        RefreshAvailability();
        RebuildPreview();
    }

    public IReadOnlyList<string> KindChoices { get; }

    [ObservableProperty] private int _kindIndex;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _includeScreenshot;
    [ObservableProperty] private bool _includeExample;
    [ObservableProperty] private string _screenshotNote = "";
    [ObservableProperty] private string _previewText = "";
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private bool _isSending;
    [ObservableProperty] private bool _sentSuccessfully;
    [ObservableProperty] private bool _isOptedOut;
    [ObservableProperty] private bool _isUnavailable;

    public FeedbackKind Kind => KindIndex switch
    {
        1 => FeedbackKind.Problem,
        2 => FeedbackKind.Praise,
        _ => FeedbackKind.Idea,
    };

    public bool HasExample => _example is not null;
    public bool CanCaptureScreenshot => _capturer is not null;
    public bool HasStatusMessage => StatusMessage.Length > 0;
    public bool ShowOptOutBanner => IsOptedOut || IsUnavailable;
    public string OptOutBannerText => IsUnavailable
        ? _s.Get("Vm_FeedbackUnavailable")
        : _s.Get("Vm_FeedbackOptedOut");

    public bool CanSend => !IsSending && !SentSuccessfully && !IsOptedOut && !IsUnavailable && Message.Trim().Length > 0;

    public FeedbackPayload BuildPayload() =>
        FeedbackPayloadBuilder.Build(
            Kind,
            Message,
            _appVersion,
            _osDescription,
            IncludeScreenshot ? _screenshot : null,
            _example,
            IncludeExample);

    public void RefreshAvailability()
    {
        IsUnavailable = !_sender.IsAvailable;
        IsOptedOut = _sender.IsAvailable && !_sender.IsEnabled;
        OnPropertyChanged(nameof(ShowOptOutBanner));
        OnPropertyChanged(nameof(OptOutBannerText));
        OnPropertyChanged(nameof(CanSend));
        SendCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Captures (or clears) the window-only screenshot when the user toggles the checkbox.</summary>
    public async Task SetIncludeScreenshotAsync(bool include, CancellationToken ct = default)
    {
        if (!include)
        {
            _screenshot = null;
            ScreenshotNote = "";
            IncludeScreenshot = false;
            RebuildPreview();
            return;
        }

        if (_capturer is null)
        {
            IncludeScreenshot = false;
            ScreenshotNote = _s.Get("Vm_FeedbackShotFailed");
            RebuildPreview();
            return;
        }

        var captured = await _capturer.CaptureOwnWindowAsync(ct).ConfigureAwait(false);
        if (captured is null)
        {
            _screenshot = null;
            IncludeScreenshot = false;
            ScreenshotNote = _s.Get("Vm_FeedbackShotFailed");
        }
        else
        {
            _screenshot = captured;
            IncludeScreenshot = true;
            ScreenshotNote = _s.Format("Vm_FeedbackShotReady", captured.Width, captured.Height, Math.Max(1, captured.PngBytes.Length / 1024));
        }

        RebuildPreview();
    }

    partial void OnKindIndexChanged(int value) => RebuildPreview();

    partial void OnMessageChanged(string value)
    {
        StatusMessage = "";
        RebuildPreview();
        OnPropertyChanged(nameof(CanSend));
        SendCommand.NotifyCanExecuteChanged();
    }

    partial void OnIncludeExampleChanged(bool value) => RebuildPreview();

    partial void OnStatusMessageChanged(string value) => OnPropertyChanged(nameof(HasStatusMessage));

    private void RebuildPreview()
    {
        PreviewText = BuildPayload().PreviewText;
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task<FeedbackSendStatus> SendAsync(CancellationToken ct = default)
    {
        RefreshAvailability();
        if (IsUnavailable)
        {
            StatusMessage = _s.Get("Vm_FeedbackUnavailable");
            return FeedbackSendStatus.Unavailable;
        }

        if (IsOptedOut)
        {
            StatusMessage = _s.Get("Vm_FeedbackOptedOut");
            return FeedbackSendStatus.OptedOut;
        }

        var payload = BuildPayload();
        if (string.IsNullOrWhiteSpace(payload.RedactedMessage))
        {
            StatusMessage = _s.Get("Vm_FeedbackEmpty");
            return FeedbackSendStatus.EmptyMessage;
        }

        IsSending = true;
        OnPropertyChanged(nameof(CanSend));
        SendCommand.NotifyCanExecuteChanged();
        try
        {
            var status = await _sender.SendAsync(payload, payload.ScreenshotIncluded ? _screenshot?.PngBytes : null, ct).ConfigureAwait(false);
            SentSuccessfully = status == FeedbackSendStatus.Sent;
            StatusMessage = status switch
            {
                FeedbackSendStatus.Sent => _s.Get("Vm_FeedbackSent"),
                FeedbackSendStatus.OptedOut => _s.Get("Vm_FeedbackOptedOut"),
                FeedbackSendStatus.Unavailable => _s.Get("Vm_FeedbackUnavailable"),
                FeedbackSendStatus.EmptyMessage => _s.Get("Vm_FeedbackEmpty"),
                _ => _s.Get("Vm_FeedbackFailed"),
            };
            return status;
        }
        finally
        {
            IsSending = false;
            OnPropertyChanged(nameof(CanSend));
            SendCommand.NotifyCanExecuteChanged();
        }
    }
}
