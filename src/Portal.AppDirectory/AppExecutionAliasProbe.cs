namespace Portal.AppDirectory;

/// <summary>Checks Windows app execution aliases safely under <c>%LOCALAPPDATA%\Microsoft\WindowsApps</c>.</summary>
public static class AppExecutionAliasProbe
{
    /// <summary>True when <paramref name="alias"/> is a bare <c>.exe</c> filename with no directory separators.</summary>
    public static bool IsValidAliasFileName(string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias))
        {
            return false;
        }

        var trimmed = alias.Trim();
        if (trimmed.Contains(Path.DirectorySeparatorChar)
            || trimmed.Contains(Path.AltDirectorySeparatorChar)
            || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4;
    }

    /// <summary>Returns the expected full path in <c>%LOCALAPPDATA%\Microsoft\WindowsApps</c>, or null if invalid.</summary>
    public static string? ResolveWindowsAppsPath(string? alias, string? localAppData = null)
    {
        if (!IsValidAliasFileName(alias))
        {
            return null;
        }

        var root = string.IsNullOrWhiteSpace(localAppData)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : localAppData;
        if (string.IsNullOrWhiteSpace(root))
        {
            return null;
        }

        return Path.Combine(root, "Microsoft", "WindowsApps", alias!.Trim());
    }

    /// <summary>True when the alias executable exists in the user's WindowsApps folder.</summary>
    public static bool IsAliasPresent(string? alias, string? localAppData = null, Func<string, bool>? fileExists = null)
    {
        var path = ResolveWindowsAppsPath(alias, localAppData);
        if (path is null)
        {
            return false;
        }

        return (fileExists ?? File.Exists)(path);
    }
}
