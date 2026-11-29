namespace Portal.AiHost.Platform.Windows.Portable;

/// <summary>
/// Portable (unzip and run) mode. A file named <c>portable.marker</c> beside the exe switches it on: the host and
/// the window then keep every file under <c>%LOCALAPPDATA%\PortalAIHost-portable</c>, never under the installed
/// package's folders, and no package-only feature (start with Windows, protocol launch, update nudge) is used.
/// Removing the marker, or running the Store package, gives the normal behaviour.
/// </summary>
public static class PortableMode
{
    public const string MarkerFileName = "portable.marker";
    public const string FolderName = "PortalAIHost-portable";

    /// <summary>True when the marker file sits beside the running exe.</summary>
    public static bool IsPortable { get; } = DetectMarker(AppContext.BaseDirectory);

    /// <summary>The per-user folder that holds all portable data.</summary>
    public static string DataRoot { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    internal static bool DetectMarker(string baseDirectory)
    {
        try
        {
            return File.Exists(Path.Combine(baseDirectory, MarkerFileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
