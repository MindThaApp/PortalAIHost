using Windows.ApplicationModel.DataTransfer;

namespace PortalAIHost.App.Services;

/// <summary>Non-blocking WinRT clipboard helpers for secrets and pairing links.</summary>
public static class SafeClipboard
{
    /// <summary>
    /// Copies a secret string while keeping it out of Windows clipboard history and cloud sync.
    /// Retries asynchronously without blocking the UI thread if the clipboard is briefly busy.
    /// </summary>
    public static Task<bool> TrySetSecretTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return Task.FromResult(false);
        return SafeClipboardPolicy.RunWithRetryAsync(() =>
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContentWithOptions(
                package,
                new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
            return true;
        });
    }

    /// <summary>Copies plain text to the clipboard with non-blocking retries.</summary>
    public static Task<bool> TrySetTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text)) return Task.FromResult(false);
        return SafeClipboardPolicy.RunWithRetryAsync(() =>
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            return true;
        });
    }

    /// <summary>Reads clipboard text safely without throwing when the clipboard is busy or empty.</summary>
    public static Task<string?> TryGetTextAsync() =>
        SafeClipboardPolicy.ReadSafelyAsync(async () =>
        {
            var content = Clipboard.GetContent();
            return content.Contains(StandardDataFormats.Text)
                ? await content.GetTextAsync()
                : null;
        });
}
