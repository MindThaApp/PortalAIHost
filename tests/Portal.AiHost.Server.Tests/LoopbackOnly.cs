using System.Runtime.CompilerServices;

namespace Portal.AiHost.Server.Tests;

internal static class LoopbackOnly
{
    [ModuleInitializer]
    internal static void Init() => Environment.SetEnvironmentVariable("PORTALAIHOST_LOOPBACK_ONLY", "1");
}
