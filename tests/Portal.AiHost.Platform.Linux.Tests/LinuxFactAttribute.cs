using System.Runtime.CompilerServices;

namespace Portal.AiHost.Platform.Linux.Tests;

/// <summary>A fact that runs only on Linux; on other systems it is reported as skipped, not failed.</summary>
public sealed class LinuxFactAttribute : FactAttribute
{
    public LinuxFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!OperatingSystem.IsLinux())
        {
            Skip = "Linux host test; skipped on this operating system.";
        }
    }
}
