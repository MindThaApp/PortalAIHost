using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Tests;

public sealed class LoadProgressCancelTeardownTests
{
    private sealed class FakeClock : TimeProvider
    {
        private long _ticks;
        private readonly long _freq = TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public override long TimestampFrequency => _freq;

        public void Advance(TimeSpan delta) => Interlocked.Add(ref _ticks, delta.Ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            TimeProvider.System.CreateTimer(callback, state, dueTime, period);
    }

    [Fact]
    public void LlamaLoadProgressParser_extracts_layers_percent_and_byte_ratios()
    {
        const long total = 70L << 30;
        Assert.True(LlamaLoadProgressParser.TryParseProgress("load_tensors: offloaded 32/64 layers to GPU", total, out var f1, out var b1));
        Assert.InRange(f1, 0.49, 0.51);
        Assert.Equal(total / 2, b1);

        Assert.True(LlamaLoadProgressParser.TryParseProgress("model load progress: 75%", total, out var f2, out var b2));
        Assert.InRange(f2, 0.74, 0.76);
        Assert.Equal((long)(total * 0.75), b2);

        Assert.True(LlamaLoadProgressParser.TryParseProgress("loaded 35.65 / 71.30 GB", total, out var f3, out var b3));
        Assert.InRange(f3, 0.49, 0.51);
        Assert.Equal(total / 2, b3);
    }

    [Fact]
    public async Task EngineSupervisor_reports_byte_load_progress_and_cancels_cleanly()
    {
        var tempModel = Path.Combine(Path.GetTempPath(), "load-prog-" + Guid.NewGuid().ToString("N") + ".gguf");
        await File.WriteAllBytesAsync(tempModel, new byte[1024 * 1024]);
        try
        {
            long readCounter = 0;
            var adapter = new StubAdapter { Extra = _ => ["--load-ms", "5000"] };
            var opts = new EngineSupervisorOptions
            {
                ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
                HealthPollInterval = TimeSpan.FromMilliseconds(30),
                LoadTimeout = TimeSpan.FromSeconds(15),
                ReadProcessIoBytes = _ => Interlocked.Add(ref readCounter, 256 * 1024),
            };
            await using var sup = new EngineSupervisor(ModelKinds.Chat, adapter, opts);
            var progressUpdates = new List<EngineStateChange>();
            sup.StateChanged += (_, e) =>
            {
                if (e.State == EngineState.Loading)
                {
                    progressUpdates.Add(e);
                }
            };

            using var cts = new CancellationTokenSource();
            var spec = Stub.Spec() with { ModelFiles = [tempModel] };
            var startTask = sup.StartAsync(spec, cts.Token);

            await Stub.WaitFor(() => sup.State == EngineState.Loading && progressUpdates.Any(p => p.BytesRead > 0 && p.BytesTotal == 1024 * 1024));
            var pid = sup.ProcessId!.Value;
            Assert.Contains(progressUpdates, p => p.Progress > 0 && p.BytesRead > 0 && p.BytesTotal == 1024 * 1024);

            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startTask);
            Assert.Equal(EngineState.Stopped, sup.State);
            Assert.False(sup.TeardownStalled);
            await Stub.WaitFor(() => !Stub.Alive(pid));
        }
        finally
        {
            if (File.Exists(tempModel))
            {
                File.Delete(tempModel);
            }
        }
    }

    [Fact]
    public async Task EngineSupervisor_times_out_with_clear_message_using_clock_abstraction()
    {
        var clock = new FakeClock();
        var adapter = new StubAdapter { Extra = _ => ["--load-ms", "15000"] };
        var opts = new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
            TimeProvider = clock,
            HealthPollInterval = TimeSpan.FromMilliseconds(20),
            LoadTimeout = TimeSpan.FromSeconds(45),
        };
        await using var sup = new EngineSupervisor(ModelKinds.Chat, adapter, opts);

        var startTask = sup.StartAsync(Stub.Spec(), CancellationToken.None);
        await Stub.WaitFor(() => sup.State == EngineState.Loading);

        clock.Advance(TimeSpan.FromSeconds(46));
        var ex = await Assert.ThrowsAsync<EngineException>(() => startTask);
        Assert.Contains("timed out after 45s", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EngineState.Failed, sup.State);
    }

    [Fact]
    public async Task EngineSupervisor_detects_stalled_driver_teardown_after_30s_or_1_thread_without_sleeping_30s()
    {
        var clock = new FakeClock();
        var inspectCalls = 0;
        var adapter = new StubAdapter { Extra = _ => ["--load-ms", "5000"] };
        var opts = new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
            TimeProvider = clock,
            HealthPollInterval = TimeSpan.FromMilliseconds(20),
            TeardownTimeout = TimeSpan.FromSeconds(30),
            TeardownStalledThreadGrace = TimeSpan.FromSeconds(5),
            TeardownPollInterval = TimeSpan.FromMilliseconds(5),
            InspectProcess = _ =>
            {
                inspectCalls++;
                // Simulate unkillable process stuck at Threads.Count == 1 past 5s grace.
                if (inspectCalls >= 2)
                {
                    clock.Advance(TimeSpan.FromSeconds(6));
                }

                return (HasExited: false, ThreadCount: 1);
            },
        };
        await using var sup = new EngineSupervisor(ModelKinds.Chat, adapter, opts);
        using var cts = new CancellationTokenSource();
        var startTask = sup.StartAsync(Stub.Spec(), cts.Token);
        await Stub.WaitFor(() => sup.State == EngineState.Loading);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => startTask);

        Assert.True(sup.TeardownStalled);
        Assert.NotNull(sup.StalledTeardownPid);
        Assert.Equal(EngineState.Failed, sup.State);
        Assert.Contains(EngineSupervisor.StalledTeardownMessage, sup.LastErrorDetails ?? "", StringComparison.Ordinal);

        // Second check: 30s timeout even when thread count > 1.
        var clock30 = new FakeClock();
        var polls30 = 0;
        var opts30 = new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary("cpu", Stub.Exe),
            TimeProvider = clock30,
            HealthPollInterval = TimeSpan.FromMilliseconds(20),
            TeardownTimeout = TimeSpan.FromSeconds(30),
            TeardownStalledThreadGrace = TimeSpan.FromSeconds(5),
            TeardownPollInterval = TimeSpan.FromMilliseconds(5),
            InspectProcess = _ =>
            {
                if (++polls30 >= 2)
                {
                    clock30.Advance(TimeSpan.FromSeconds(31));
                }

                return (HasExited: false, ThreadCount: 4);
            },
        };
        await using var sup30 = new EngineSupervisor(ModelKinds.Chat, adapter, opts30);
        using var cts30 = new CancellationTokenSource();
        var start30 = sup30.StartAsync(Stub.Spec(), cts30.Token);
        await Stub.WaitFor(() => sup30.State == EngineState.Loading);
        cts30.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => start30);
        Assert.True(sup30.TeardownStalled);
        Assert.Equal(EngineState.Failed, sup30.State);
    }

    [Fact]
    public void LlamaServerArgs_defaults_to_load_mode_mmap_when_supported_and_MeasureLoadModes_dryrun_passes()
    {
        const string helpText = """
            --host HOST
            --port PORT
            -m, --model FNAME
            -c, --ctx-size N
            -np, --parallel N
            -ngl, --n-gpu-layers N
            -lm, --load-mode MODE
                                    - auto: mmap
                                    - none: no special loading mode
                                    - mmap: memory-map model
                                    - dio: DirectIO
            """;
        var caps = LlamaHelpParser.Parse(helpText);
        var spec = new EngineLaunchSpec
        {
            ModelFiles = [@"C:\models\uma-model.gguf"],
            Placement = new Placement
            {
                Backend = "vulkan",
                GpuLayers = 48,
                TotalLayers = 48,
                ContextTokens = 32768,
                ParallelSlots = 1,
                ContextIsTotal = true,
                NoMmap = false,
                LoadMode = "mmap",
            },
        };

        var args = LlamaServerArgs.Build(spec, new EngineEndpoint(45099, "k"), options: null, capabilities: caps);
        var lmIdx = args.ToList().IndexOf("--load-mode");
        Assert.True(lmIdx >= 0);
        Assert.Equal("mmap", args[lmIdx + 1]);
        Assert.DoesNotContain("--no-mmap", args);

        var script = FindMeasureLoadModesScript();
        Assert.True(File.Exists(script), $"Missing {script}");
        var psi = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add("-DryRun");

        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(15000));
        Assert.Equal(0, proc.ExitCode);
        Assert.Contains("DryRun OK:", stdout, StringComparison.Ordinal);
        Assert.Contains("Modes=mmap,none,dio", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    private static string FindMeasureLoadModesScript()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "scripts", "Measure-LoadModes.ps1");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("scripts/Measure-LoadModes.ps1 not found.");
    }
}
