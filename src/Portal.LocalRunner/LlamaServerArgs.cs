using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;

namespace Portal.Gpu;

/// <summary>Everything the argument builder needs to start llama-server.</summary>
public sealed record LlamaServerLaunch(
    string ModelPath,
    int Port,
    int ContextSize,
    int GpuLayers,
    bool FlashAttention = false,
    int Slots = 1,
    string? MmprojPath = null,
    bool Jinja = false,
    string Host = LlamaServerLaunch.LoopbackHost)
{
    public const string LoopbackHost = "127.0.0.1";

    /// <summary>GpuLayers value that means every layer goes on the card.</summary>
    public const int AllLayers = 99;

    /// <summary>
    /// Builds a launch from the runner choice and the model class. The CPU runner always gets 0 layers. A full offload gets all layers;
    /// otherwise the layers are the share of <paramref name="totalLayers"/> that fits in <paramref name="vramShare"/> (0..1, the
    /// fraction of the model that fits on the card), rounded down, and 0 when the layer count is unknown.
    /// </summary>
    public static LlamaServerLaunch ForAdapter(
        GpuRunnerChoice choice,
        GpuModelSize size,
        string modelPath,
        int port,
        int totalLayers = 0,
        double vramShare = 1.0,
        int? contextSize = null,
        bool flashAttention = false,
        int slots = 1,
        string? mmprojPath = null,
        bool jinja = false)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(size);

        int layers;
        if (choice.Runner == GpuRunner.Cpu)
        {
            layers = 0;
        }
        else if (size.FullOffload)
        {
            layers = AllLayers;
        }
        else if (totalLayers > 0)
        {
            var share = double.IsNaN(vramShare) ? 0 : Math.Clamp(vramShare, 0, 1);
            layers = (int)Math.Floor(totalLayers * share);
        }
        else
        {
            layers = 0;
        }

        return new LlamaServerLaunch(
            modelPath, port, contextSize ?? size.SuggestedContext, layers,
            flashAttention && choice.Runner != GpuRunner.Cpu, slots, mmprojPath, jinja);
    }
}

/// <summary>Pure builder for the llama-server command line. It starts nothing.</summary>
public static class LlamaServerArgs
{
    public const int MinContext = 512;
    public const int MaxContext = 262144;

    public static IReadOnlyList<string> Build(LlamaServerLaunch launch)
    {
        ArgumentNullException.ThrowIfNull(launch);
        Validate(launch);

        var args = new List<string>
        {
            "--host", launch.Host,
            "--port", launch.Port.ToString(CultureInfo.InvariantCulture),
            "-m", launch.ModelPath,
            "-c", launch.ContextSize.ToString(CultureInfo.InvariantCulture),
            "-ngl", launch.GpuLayers.ToString(CultureInfo.InvariantCulture),
            "-np", launch.Slots.ToString(CultureInfo.InvariantCulture),
        };

        if (launch.FlashAttention)
        {
            args.Add("--flash-attn");
        }

        if (!string.IsNullOrEmpty(launch.MmprojPath))
        {
            args.Add("--mmproj");
            args.Add(launch.MmprojPath);
        }

        if (launch.Jinja)
        {
            args.Add("--jinja");
        }

        return args;
    }

    private static void Validate(LlamaServerLaunch l)
    {
        if (l.Port is < 1 or > 65535)
        {
            throw new ArgumentException($"The port must be between 1 and 65535 (got {l.Port}).", nameof(l));
        }

        if (!IsLoopback(l.Host))
        {
            throw new ArgumentException("The server may only listen on the loopback address (127.0.0.1, ::1 or localhost).", nameof(l));
        }

        if (l.ContextSize < MinContext || l.ContextSize > MaxContext)
        {
            throw new ArgumentException($"The context size must be between {MinContext} and {MaxContext} (got {l.ContextSize}).", nameof(l));
        }

        if (l.GpuLayers < 0)
        {
            throw new ArgumentException("The GPU layer count cannot be negative.", nameof(l));
        }

        if (l.Slots < 1)
        {
            throw new ArgumentException("There must be at least one slot.", nameof(l));
        }

        CheckPath(l.ModelPath, "model path", required: true);
        CheckPath(l.MmprojPath, "mmproj path", required: false);
    }

    private static void CheckPath(string? path, string what, bool required)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            if (required)
            {
                throw new ArgumentException($"The {what} cannot be empty.");
            }

            return;
        }

        foreach (var ch in path)
        {
            if (char.IsControl(ch))
            {
                throw new ArgumentException($"The {what} contains a control character.");
            }
        }
    }

    private static bool IsLoopback(string? host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
    }
}

/// <summary>Supervisor contract: one running llama-server. The implementation lives in the app.</summary>
public interface ILlamaServerProcess
{
    bool IsRunning { get; }

    /// <summary>Exit code of the last run, or null while running or before the first start.</summary>
    int? ExitCode { get; }

    event EventHandler? Started;

    event EventHandler<int>? Exited;

    void Start(string executablePath, IReadOnlyList<string> arguments);

    void Stop();
}

/// <summary>Finds the llama-server executable for a runner, or null when that build is not installed.</summary>
public interface ILlamaServerLocator
{
    string? Locate(GpuRunner runner);
}
