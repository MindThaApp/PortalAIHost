using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Platform.Linux;

namespace PortalAIHost.LinuxService;

/// <summary>Everything the Linux host needs from outside. Tests replace the engines, ports and probes.</summary>
public sealed class LinuxHostOptions
{
    public required LinuxPaths Paths { get; init; }

    public required IHostKeyProtector KeyProtector { get; init; }

    public required ISecretProtector SecretProtector { get; init; }

    public ICallerIdentityResolver? CallerResolver { get; init; }

    public IHardwareProbe? Hardware { get; init; }

    public IProcessUsageProbe? UsageProbe { get; init; }

    public IEaseOffSensors? EaseOffSensors { get; init; }

    /// <summary>Engine supervisors by model kind. Null: <c>llama-server</c> processes from the engine folder.</summary>
    public IReadOnlyDictionary<string, IEngineSupervisor>? Supervisors { get; init; }

    /// <summary>The folder with the <c>engine</c> subfolders (default: beside the executable).</summary>
    public string? EngineRoot { get; init; }

    public IReadOnlyList<CatalogueEntry>? Catalogue { get; init; }

    public string HostVersion { get; init; } = "1.0.0";

    /// <summary>Tests: candidate API ports (default 41870 to 41879 then a system port).</summary>
    public IReadOnlyList<int>? ApiPorts { get; init; }

    /// <summary>Port of the loopback status page (default 41880; 0 picks a free one).</summary>
    public int StatusPort { get; init; } = StatusServer.DefaultPort;

    /// <summary>Tests: where the LAN listener binds and which sources it serves.</summary>
    public LinuxRemoteTestOptions? RemoteTest { get; init; }

    /// <summary>Test mode never uses the default relay and never leaves loopback.</summary>
    public bool TestMode { get; init; }

    public Action<string>? Log { get; init; }
}

public sealed class LinuxRemoteTestOptions
{
    public System.Net.IPAddress BindAddress { get; init; } = System.Net.IPAddress.Loopback;

    public Func<System.Net.IPAddress?, bool>? AllowSource { get; init; }

    public int Port { get; init; }

    public Func<List<string>>? Addresses { get; init; }
}
