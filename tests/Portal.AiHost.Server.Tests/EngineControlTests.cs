using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Engine.Flavours;
using Portal.AiHost.Engine.Hardware;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Windows.Pipes;
using PortalAIHost.Service;
using SmartAppControlState = Portal.AiHost.Engine.Hardware.SmartAppControlState;

namespace Portal.AiHost.Server.Tests;

/// <summary>The Engine downloads list and engine downloads over the real control pipe.</summary>
public sealed class EngineControlTests
{
    private static readonly Dictionary<string, byte[]> Files = new()
    {
        ["llama-server.exe"] = Encoding.UTF8.GetBytes(new string('x', 5000)),
        ["licenses/LICENSE"] = Encoding.UTF8.GetBytes("MIT"),
    };

    private sealed class ZipHandler(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            r.Content.Headers.ContentLength = body.Length;
            return Task.FromResult(r);
        }
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static byte[] Zip()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in Files)
            {
                using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                s.Write(bytes);
            }
        }

        return ms.ToArray();
    }

    private static FlavourEntry Entry(string id, byte[] zip, bool placeholder = false) => new()
    {
        Id = id, Engine = "llama", Tag = "b100", Asset = id + ".zip", Urls = ["https://upstream.test/" + id + ".zip"],
        Sha256 = Sha(zip), Size = zip.Length, UnpackedSize = Files.Values.Sum(v => (long)v.Length) + 10,
        Files = [.. Files.Select(kv => new FlavourFile { Path = kv.Key, Sha256 = Sha(kv.Value), Size = kv.Value.Length })],
        Placeholder = placeholder,
    };

    private static async Task<HostShell> StartAsync(TestRoot root, byte[] zip, SmartAppControlState sac)
    {
        return await HostShell.StartAsync(new HostShellOptions
        {
            Paths = HostPaths.Resolve(n => n == HostPaths.TestRootVariable ? root.Path : null)!,
            Supervisors = new Dictionary<string, IEngineSupervisor>
            {
                [ModelKinds.Chat] = new FakeEngineSupervisor(ModelKinds.Chat),
                [ModelKinds.Embedding] = new FakeEngineSupervisor(ModelKinds.Embedding),
            },
            KeyProtector = new TestKeyProtector(),
            CallerResolver = new SameUserResolver(),
            QuitGrace = TimeSpan.FromMilliseconds(200),
            EngineManifest = [Entry("llama-vulkan", zip), Entry("llama-cuda12", zip), Entry("upscale-best", zip, placeholder: true)],
            EngineHttp = new HttpClient(new ZipHandler(zip)),
            EngineDownloadOptions = new FlavourDownloadOptions { AttemptsPerUrl = 1, Delay = (_, _) => Task.CompletedTask },
            SmartAppControl = () => sac,
        }) ?? throw new InvalidOperationException("pipe already owned");
    }

    [Fact(Timeout = 30000)]
    public async Task The_list_marks_blocked_and_unpublished_engines_with_a_reason()
    {
        using var root = new TestRoot();
        await using var shell = await StartAsync(root, Zip(), SmartAppControlState.On);
        await using var client = await ControlPipeClient.ConnectAsync(shell.Paths().PipeName);
        var list = await client.ListEnginesAsync();

        Assert.StartsWith(root.Path, list.Folder!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(EngineFlavourStates.Available, list.Engines.Single(e => e.Id == "llama-vulkan").State);
        var cuda = list.Engines.Single(e => e.Id == "llama-cuda12");
        Assert.Equal(EngineFlavourStates.Blocked, cuda.State);
        Assert.Contains("Blocked by Windows", cuda.Reason);
        Assert.Equal(EngineFlavourStates.Unavailable, list.Engines.Single(e => e.Id == "upscale-best").State);

        var ex = await Assert.ThrowsAsync<ControlPipeException>(() => client.DownloadEngineAsync("llama-cuda12"));
        Assert.Equal(ErrorCodes.FeatureDisabled, ex.Code);
        ex = await Assert.ThrowsAsync<ControlPipeException>(() => client.DownloadEngineAsync("nope"));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
    }

    [Fact(Timeout = 30000)]
    public async Task Without_Smart_App_Control_the_cuda_engine_downloads_into_the_engines_folder_and_is_listed_installed()
    {
        using var root = new TestRoot();
        await using var shell = await StartAsync(root, Zip(), SmartAppControlState.Off);
        await using var client = await ControlPipeClient.ConnectAsync(shell.Paths().PipeName);
        var done = new TaskCompletionSource<EngineDownloadEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.EventReceived += (_, env) =>
        {
            if (env.Type == ControlTypes.EventEngineDownload && env.Payload is { } p
                && System.Text.Json.JsonSerializer.Deserialize(p, AiHostJsonContext.Default.EngineDownloadEvent) is { State: EngineFlavourStates.Installed or EngineFlavourStates.Failed } e)
            {
                done.TrySetResult(e);
            }
        };

        await client.DownloadEngineAsync("llama-cuda12");
        var result = await done.Task;
        Assert.Equal(EngineFlavourStates.Installed, result.State);

        var list = await client.ListEnginesAsync();
        Assert.Equal(EngineFlavourStates.Installed, list.Engines.Single(e => e.Id == "llama-cuda12").State);
        Assert.True(Directory.Exists(Path.Combine(root.Path, "engines", "llama-cuda12")));
        Assert.Empty(Directory.GetFiles(Path.Combine(root.Path, "engines", "llama-cuda12"), "*.part"));
    }

    private sealed class StubProbe : Portal.AiHost.Core.Abstractions.IHardwareProbe
    {
        public string Vendor = "nvidia";
        public string Fingerprint = "fp-1";
        public int Probes;

        public Task<Portal.AiHost.Core.Abstractions.HardwareProfile> ProbeAsync(CancellationToken ct)
        {
            Probes++;
            return Task.FromResult(new Portal.AiHost.Core.Abstractions.HardwareProfile("windows", "x64", 8, 1L << 34,
                [new Portal.AiHost.Core.Abstractions.GpuProfile("GPU", Vendor, "0", "1.0", 1L << 33, 1L << 33)], [], Fingerprint));
        }

        public Portal.AiHost.Core.Abstractions.MemorySnapshot GetMemory() => new(1, 1, []);

        public bool IsOnBattery => false;
    }

    [Fact(Timeout = 30000)]
    public async Task A_changed_hardware_fingerprint_is_picked_up_and_an_NVIDIA_card_suggests_the_cuda_engine()
    {
        using var root = new TestRoot();
        var zip = Zip();
        var store = new FlavourStore(Path.Combine(root.Path, "engines"));
        var probe = new StubProbe { Vendor = "amd" };
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var center = new EngineCenter([Entry("llama-vulkan", zip), Entry("llama-cuda12", zip)], store,
            new FlavourDownloader(new HttpClient(new ZipHandler(zip)), store), () => SmartAppControlState.Off,
            _ => Task.CompletedTask, probe, TimeSpan.FromSeconds(30), () => now);

        await center.RefreshHardwareAsync(CancellationToken.None);
        var first = center.List();
        Assert.Equal("fp-1", first.Fingerprint);
        Assert.False(first.NvidiaFound);
        Assert.Null(first.SuggestedEngine);

        // Within the interval nothing is probed again.
        probe.Vendor = "nvidia";
        probe.Fingerprint = "fp-2";
        await center.RefreshHardwareAsync(CancellationToken.None);
        Assert.Equal(1, probe.Probes);
        Assert.Equal("fp-1", center.List().Fingerprint);

        now += TimeSpan.FromMinutes(1);
        await center.RefreshHardwareAsync(CancellationToken.None);
        var second = center.List();
        Assert.Equal(2, probe.Probes);
        Assert.Equal("fp-2", second.Fingerprint);
        Assert.True(second.NvidiaFound);
        Assert.Equal("llama-cuda12", second.SuggestedEngine);

        // Forced reprobe bypasses the interval.
        probe.Fingerprint = "fp-3";
        await center.RefreshHardwareAsync(CancellationToken.None, force: true);
        Assert.Equal(3, probe.Probes);
        Assert.Equal("fp-3", center.List().Fingerprint);
    }

    [Fact(Timeout = 30000)]
    public async Task No_suggestion_when_Windows_blocks_the_cuda_engine()
    {
        using var root = new TestRoot();
        var zip = Zip();
        var store = new FlavourStore(Path.Combine(root.Path, "engines"));
        var center = new EngineCenter([Entry("llama-cuda12", zip)], store,
            new FlavourDownloader(new HttpClient(new ZipHandler(zip)), store), () => SmartAppControlState.On,
            _ => Task.CompletedTask, new StubProbe());
        await center.RefreshHardwareAsync(CancellationToken.None);
        var list = center.List();
        Assert.True(list.NvidiaFound);
        Assert.Null(list.SuggestedEngine);
    }
}
