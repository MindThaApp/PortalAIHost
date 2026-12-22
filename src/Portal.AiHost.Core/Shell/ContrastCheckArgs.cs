namespace Portal.AiHost.Core.Shell;

/// <summary>Guards check-only contrast switches so they are active only when an isolated state folder is given.</summary>
public static class ContrastCheckArgs
{
    public static bool IsCheckSwitch(string arg) =>
        arg.Equals("--contrast-check", StringComparison.OrdinalIgnoreCase)
        || arg.StartsWith("--windows-theme=", StringComparison.OrdinalIgnoreCase);

    public static bool IsAllowed(IEnumerable<string> args, string? stateFolder, string? testDataRoot) =>
        !args.Any(IsCheckSwitch)
        || !string.IsNullOrWhiteSpace(stateFolder)
        || !string.IsNullOrWhiteSpace(testDataRoot);
}
