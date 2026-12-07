namespace Portal.AppDirectory;

/// <summary>Formats and validates Microsoft Store PDP URIs and safe custom app launch protocols.</summary>
public static class AppDirectoryStoreUri
{
    private static readonly HashSet<string> BlockedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "file", "ftp", "javascript", "data", "cmd", "powershell", "pwsh", "ms-msdt", "search-ms", "shell"
    };

    /// <summary>True when <paramref name="storeProductId"/> is a 12-character alphanumeric Store ProductId.</summary>
    public static bool IsValidStoreProductId(string? storeProductId)
    {
        if (string.IsNullOrEmpty(storeProductId) || storeProductId.Length != 12)
        {
            return false;
        }

        foreach (var ch in storeProductId)
        {
            if (!char.IsAsciiLetterOrDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Formats <c>ms-windows-store://pdp/?ProductId=&lt;id&gt;</c> when the Store ProductId is valid.</summary>
    public static bool TryFormat(string? storeProductId, out Uri? uri)
    {
        if (!IsValidStoreProductId(storeProductId))
        {
            uri = null;
            return false;
        }

        uri = new Uri($"ms-windows-store://pdp/?ProductId={storeProductId!.ToUpperInvariant()}", UriKind.Absolute);
        return true;
    }

    /// <summary>Formats <c>ms-windows-store://pdp/?ProductId=&lt;id&gt;</c> or throws if invalid.</summary>
    public static string Format(string storeProductId)
    {
        if (!TryFormat(storeProductId, out var uri) || uri is null)
        {
            throw new ArgumentException("Store ProductId must be a 12-character alphanumeric identifier.", nameof(storeProductId));
        }

        return uri.AbsoluteUri;
    }

    /// <summary>True when <paramref name="protocolUri"/> is a safe custom app protocol URI (e.g. <c>voiceportal:</c>).</summary>
    public static bool IsSafeAppProtocol(string? protocolUri)
    {
        if (string.IsNullOrWhiteSpace(protocolUri))
        {
            return false;
        }

        if (!Uri.TryCreate(protocolUri.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        return !BlockedSchemes.Contains(uri.Scheme) && uri.Scheme.Length >= 2;
    }
}
