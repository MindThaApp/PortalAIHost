using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Store;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Windows.Pipes;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

public sealed class DownloadsQueueAndSafetyTests
{
    private const long GiB = 1L << 30;

    private sealed class Probe : IHardwareProbe
    {
        public Task<HardwareProfile> ProbeAsync(CancellationToken ct) => Task.FromResult(new HardwareProfile("windows", "x64", 12,
            64 * GiB, [new GpuProfile("Test GPU", "amd", "0x1", "31.0", 8 * GiB, 0)], [], "fp"));

        public MemorySnapshot GetMemory() => new(64 * GiB, 50 * GiB, [(long)(7.5 * GiB)]);

        public bool IsOnBattery => false;
    }

    private sealed class GatedBytesHandler(byte[] body, TaskCompletionSource? firstStart = null, TaskCompletionSource? releaseFirst = null) : HttpMessageHandler
    {
        private int _calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Interlocked.Increment(ref _calls) == 1 && firstStart is not null && releaseFirst is not null)
            {
                firstStart.TrySetResult();
                await releaseFirst.Task.WaitAsync(ct).ConfigureAwait(false);
            }

            var from = request.Headers.Range?.Ranges.FirstOrDefault()?.From ?? 0;
            var part = body.AsSpan((int)from).ToArray();
            var r = new HttpResponseMessage(from > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new ByteArrayContent(part) };
            r.Content.Headers.ContentLength = part.Length;
            if (from > 0)
            {
                r.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, body.Length - 1, body.Length);
            }

            return r;
        }
    }

    private static CatalogueEntry Entry(string id, byte[] body) => new()
    {
        Id = id, DisplayName = id, Kind = ModelKinds.Chat, Quality = 3, HfRepo = "test/" + id,
        HfCommit = new string('a', 40), ContextMax = 8192, ContextDefault = 4096,
        Memory = new ModelMemory { WeightsBytes = GiB, NonExpertBytes = GiB, NLayers = 24, KvBytesPer1kCtx = 64L << 20, ComputeOverheadBytes = 256L << 20 },
        Files = [new CatalogueFile { Name = id + ".gguf", Size = body.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(body)), Urls = ["https://example.invalid/" + id + ".gguf"] }],
    };

    private static async Task<(HostShell Shell, ModelStore Store)> StartAsync(TestRoot root, IReadOnlyList<CatalogueEntry> catalogue,
        HttpMessageHandler handler)
    {
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"));
        var shell = await HostShell.StartAsync(new HostShellOptions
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
            Hardware = new Probe(),
            Store = store,
            Catalogue = catalogue,
            CreateDownloader = w => new ModelDownloader(new HttpClient(handler), w,
                options: new DownloadOptions { FixedHeadroomBytes = 0, PreventSleep = false, MaxAttempts = 1 }),
        }) ?? throw new InvalidOperationException("pipe already owned");
        return (shell, store);
    }

    [Fact(Timeout = 30000)]
    public async Task DownloadQueue_QueuesSecond_ReorderPromotesQueuedItem_AndPauseAllResumeAllWork()
    {
        using var root = new TestRoot();
        var body = RandomNumberGenerator.GetBytes(8192);
        var e1 = Entry("model-one", body);
        var e2 = Entry("model-two", body);
        var e3 = Entry("model-three", body);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (shell, _) = await StartAsync(root, [e1, e2, e3], new GatedBytesHandler(body, started, gate));
        await using var _s = shell;
        await using var client = await ControlPipeClient.ConnectAsync(shell.Paths().PipeName);

        await client.StartDownloadAsync("model-one");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await client.StartDownloadAsync("model-two");
        await client.StartDownloadAsync("model-three");

        var listing = await client.ListModelsAsync();
        Assert.Equal("downloading", listing.Models.Single(m => m.Id == "model-one").DownloadState);
        Assert.Equal(0, listing.Models.Single(m => m.Id == "model-one").QueuePosition);
        Assert.Equal("queued", listing.Models.Single(m => m.Id == "model-two").DownloadState);
        Assert.Equal(1, listing.Models.Single(m => m.Id == "model-two").QueuePosition);
        Assert.Equal("queued", listing.Models.Single(m => m.Id == "model-three").DownloadState);
        Assert.Equal(2, listing.Models.Single(m => m.Id == "model-three").QueuePosition);

        // Move model-three ahead of model-two (still queued)
        await client.ReorderDownloadAsync("model-three", 1);
        listing = await client.ListModelsAsync();
        Assert.Equal(1, listing.Models.Single(m => m.Id == "model-three").QueuePosition);
        Assert.Equal(2, listing.Models.Single(m => m.Id == "model-two").QueuePosition);

        // Pause all pauses active + queued
        await client.PauseAllDownloadsAsync();
        listing = await client.ListModelsAsync();
        Assert.All(listing.Models, m => Assert.Equal("paused", m.DownloadState));

        // Release gate and resume all -> all 3 complete!
        gate.SetResult();
        await client.ResumeAllDownloadsAsync();
        for (var i = 0; i < 100; i++)
        {
            listing = await client.ListModelsAsync();
            if (listing.Models.All(m => m.Installed)) break;
            await Task.Delay(50);
        }

        Assert.All((await client.ListModelsAsync()).Models, m => Assert.True(m.Installed));
    }

    [Fact(Timeout = 30000)]
    public async Task CancelDownload_KeepPartialPreservesFile_DeletePartialRemovesIt()
    {
        using var root = new TestRoot();
        var body = RandomNumberGenerator.GetBytes(8192);
        var e1 = Entry("model-one", body);

        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (shell, store) = await StartAsync(root, [e1], new GatedBytesHandler(body, started, gate));
        await using var _s = shell;
        await using var client = await ControlPipeClient.ConnectAsync(shell.Paths().PipeName);

        await client.StartDownloadAsync("model-one");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Cancel with Keep (deletePartial: false)
        await client.CancelDownloadAsync("model-one", deletePartial: false);
        var stored = await store.GetAsync("model-one", CancellationToken.None);
        Assert.NotNull(stored);
        Assert.False(stored!.IsComplete);
        Assert.True(File.Exists(stored.Files[0].Path));
        var listed = (await client.ListModelsAsync()).Models.Single(m => m.Id == "model-one");
        Assert.Equal("cancelled", listed.DownloadState);

        // Now cancel with Delete (deletePartial: true)
        await client.CancelDownloadAsync("model-one", deletePartial: true);
        Assert.Null(await store.GetAsync("model-one", CancellationToken.None));
        Assert.False(File.Exists(stored.Files[0].Path));
    }

    [Fact(Timeout = 30000)]
    public async Task ExternalModel_PassedToCancelOrRemove_NeverDeletesFileOnDisk()
    {
        using var root = new TestRoot();
        var body = RandomNumberGenerator.GetBytes(4096);
        var (shell, store) = await StartAsync(root, [], new GatedBytesHandler(body));
        await using var _s = shell;
        await using var client = await ControlPipeClient.ConnectAsync(shell.Paths().PipeName);

        var externalDir = Path.Combine(root.Path, "other-app");
        Directory.CreateDirectory(externalDir);
        var externalFile = Path.Combine(externalDir, "user-model.gguf");
        await File.WriteAllBytesAsync(externalFile, body);
        var ext = await store.AddExternalAsync(externalFile, ModelKinds.Chat, EngineKinds.LlamaServer, CancellationToken.None);

        // Passing external model id to downloads.cancel (deletePartial: true) MUST be refused and never touch disk.
        await Assert.ThrowsAsync<ControlPipeException>(() => client.CancelDownloadAsync(ext.Id, deletePartial: true));
        Assert.True(File.Exists(externalFile));

        // Removing external model ("Stop using") only forgets the reference and leaves the file intact on disk.
        await client.ExchangeAsync(ControlTypes.RemoveModel, JsonSerializer.SerializeToElement(
            new RemoveModelCommand { CatalogueId = ext.Id }, AiHostJsonContext.Default.RemoveModelCommand));
        Assert.Null(await store.GetAsync(ext.Id, CancellationToken.None));
        Assert.True(File.Exists(externalFile));
        Assert.Equal(body, await File.ReadAllBytesAsync(externalFile));
    }
}
