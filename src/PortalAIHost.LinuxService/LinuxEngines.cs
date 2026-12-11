using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Engine;

namespace PortalAIHost.LinuxService;

/// <summary>
/// The <c>llama-server</c> builds beside the host: <c>engine/vulkan</c>, <c>engine/rocm</c> and <c>engine/cpu</c>
/// (see <c>scripts/fetch-engine-linux.sh</c>). Auto uses Vulkan, then CPU; <c>PORTALAIHOST_ENGINE_FLAVOUR</c> picks
/// <c>rocm</c> (or any other installed flavour) explicitly. The CPU build is always the fallback.
/// </summary>
internal static class LinuxEngines
{
    public const string FlavourVariable = "PORTALAIHOST_ENGINE_FLAVOUR";
    public const string Rocm = "rocm";

    public static readonly string[] Flavours = [RuntimeProbe.Vulkan, Rocm, RuntimeProbe.Cpu];

    public static string ExePath(string engineRoot, string flavour) => Path.Combine(engineRoot, flavour, RuntimeProbe.ExeName);

    public static IReadOnlyList<EngineFileStatus> Files(string engineRoot) =>
        [.. Flavours.Select(f => new EngineFileStatus(f, File.Exists(ExePath(engineRoot, f))))];

    public static Dictionary<string, IEngineSupervisor> CreateSupervisors(string engineRoot, Func<string, string?> env,
        Func<string, TimeSpan?> idle, Action<string> log) => new(StringComparer.Ordinal)
    {
        [ModelKinds.Chat] = Create(ModelKinds.Chat, engineRoot, env, idle, log),
        [ModelKinds.Embedding] = Create(ModelKinds.Embedding, engineRoot, env, idle, log),
        [ModelSlots.Second(ModelKinds.Chat)] = Create(ModelSlots.Second(ModelKinds.Chat), engineRoot, env, idle, log),
    };

    internal static EngineBinary Resolve(string engineRoot, string? requested, string? placementBackend, string? preferred, bool forceCpu)
    {
        var cpu = new EngineBinary(RuntimeProbe.Cpu, ExePath(engineRoot, RuntimeProbe.Cpu));
        if (forceCpu || Is(preferred, RuntimeProbe.Cpu) || Is(placementBackend, RuntimeProbe.Cpu))
        {
            return cpu;
        }

        foreach (var flavour in Order(requested, preferred))
        {
            var exe = ExePath(engineRoot, flavour);
            if (File.Exists(exe))
            {
                return new EngineBinary(flavour, exe);
            }
        }

        return cpu;
    }

    private static IEnumerable<string> Order(string? requested, string? preferred)
    {
        var first = !string.IsNullOrWhiteSpace(requested) ? requested! : preferred;
        if (first is { Length: > 0 } && !Is(first, "auto") && !Is(first, "gpu"))
        {
            yield return first.ToLowerInvariant();
        }

        yield return RuntimeProbe.Vulkan;
        yield return Rocm;
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static EngineSupervisor Create(string kind, string engineRoot, Func<string, string?> env, Func<string, TimeSpan?> idle,
        Action<string> log) => new(kind, new LlamaServerAdapter(), new EngineSupervisorOptions
        {
            IdleUnloadPolicy = () => idle(kind),
            Log = line => log("Portal AI Host: " + line),
            ResolveBinary = (spec, cpu) => Resolve(engineRoot, env(FlavourVariable), spec.Placement.Backend, spec.PreferredBackend, cpu),
        });
}
