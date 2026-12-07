using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class RemoteBackendTests
{
    [Fact]
    public void RemoteAddressIsDistinguishedFromLoopback()
    {
        Assert.False(LoopbackGuard.Parse("http://127.0.0.1:11434", out _)!.IsRemote);
        Assert.False(LoopbackGuard.Parse("http://localhost:11434", out _)!.IsRemote);
        Assert.False(LoopbackGuard.Parse("http://[::1]:11434", out _)!.IsRemote);
        Assert.True(LoopbackGuard.Parse("http://192.168.1.50:11434", out _)!.IsRemote);
        Assert.True(LoopbackGuard.Parse("http://10.0.0.25:8080", out _)!.IsRemote);
        Assert.True(LoopbackGuard.Parse("http://aimax.local:11434", out _)!.IsRemote);
    }

    [Fact]
    public async Task HealthCheckTracksRemoteServerGoingDownAndComingBackUp()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Models.Clear();
            s.Models.Add("llama3");
        });
        var resolver = new MapResolver();
        resolver.Map["aimax.local"] = [IPAddress.Loopback];

        var dir = Path.Combine(Path.GetTempPath(), "pah-remote-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new BackendStore(dir, null);
            using var hub = new ExternalBackendHub(store, new ExternalBackendHubOptions
            {
                Resolver = resolver,
                HealthCheckInterval = TimeSpan.FromMilliseconds(40),
                ConnectTimeout = TimeSpan.FromMilliseconds(200),
                ListTimeout = TimeSpan.FromMilliseconds(500),
                DetailTimeout = TimeSpan.FromMilliseconds(200),
            });

            await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);
            var added = await hub.AddAsync(new BackendAddCommand
            {
                ProfileId = BuiltInProfiles.Generic.Id,
                Name = "AI Max Linux",
                Address = $"http://aimax.local:{server.Port}",
            }, CancellationToken.None);

            var backend = Assert.Single(added.Backends);
            Assert.True(backend.IsRemote);
            Assert.Equal(BackendStatuses.Running, backend.Status);
            Assert.Single(backend.Models);
            Assert.Single(hub.ListForApps());

            // Simulate remote server going unreachable; background health check transitions it offline,
            // removes it from ListForApps(), and preserves Models in GetListing() for greyed-out UI display.
            resolver.Map["aimax.local"] = [];

            var wentOffline = await WaitUntilAsync(() =>
                hub.GetListing().Backends.FirstOrDefault(b => b.Id == backend.Id)?.Status != BackendStatuses.Running);
            Assert.True(wentOffline, "Remote backend should transition to offline when server is unreachable.");

            var offlineListing = hub.GetListing();
            var offlineBackend = Assert.Single(offlineListing.Backends);
            Assert.NotEqual(BackendStatuses.Running, offlineBackend.Status);
            Assert.Single(offlineBackend.Models);
            Assert.Empty(hub.ListForApps());

            // Bring remote server back online; health check transitions it back to Running.
            resolver.Map["aimax.local"] = [IPAddress.Loopback];
            var cameBack = await WaitUntilAsync(() =>
                hub.GetListing().Backends.FirstOrDefault(b => b.Id == backend.Id)?.Status == BackendStatuses.Running);
            Assert.True(cameBack, "Remote backend should transition back to Running when server recovers.");
            Assert.Single(hub.ListForApps());

            // Now actually stop the fake HTTP server; health check transitions it to NotRunning.
            await server.DisposeAsync();
            var stopped = await WaitUntilAsync(() =>
                hub.GetListing().Backends.FirstOrDefault(b => b.Id == backend.Id)?.Status == BackendStatuses.NotRunning);
            Assert.True(stopped, "Remote backend should transition to NotRunning when server stops.");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FallbackToLocalPersistsInStoreAndListing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pah-remote-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new BackendStore(dir, null);
            using var hub = new ExternalBackendHub(store, new ExternalBackendHubOptions
            {
                HealthCheckInterval = TimeSpan.Zero,
            });

            Assert.False(hub.FallbackToLocal);
            Assert.False(hub.GetListing().FallbackToLocal);

            var updated = hub.SetFallbackToLocal(true);
            Assert.True(updated.FallbackToLocal);
            Assert.True(hub.FallbackToLocal);

            // Reload from disk to verify persistence.
            var reloaded = new BackendStore(dir, null);
            Assert.True(reloaded.Snapshot().FallbackToLocal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs = 4000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(30);
        }

        return condition();
    }
}
