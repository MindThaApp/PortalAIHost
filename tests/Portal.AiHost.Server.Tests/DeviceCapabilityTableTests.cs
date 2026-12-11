using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Platform.Windows.Pipes;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// The shared route table against every route the real host maps, and the control message that switches a capability.
/// </summary>
public sealed class DeviceCapabilityTableTests
{
    private static readonly RemoteAccessTestOptions Loopback = new()
    {
        BindAddress = IPAddress.Loopback,
        AllowSource = _ => true,
        Port = 0,
        Addresses = () => ["192.168.1.20"],
    };

    /// <summary>
    /// Every route of the host and its class. A new route must be added here and in <see cref="RouteCapabilities"/>;
    /// until it is, paired devices and tools are refused on it (fail closed).
    /// </summary>
    private static readonly Dictionary<string, RouteClass> Expected = new(StringComparer.Ordinal)
    {
        ["GET /host/ping"] = RouteClass.Status,
        ["GET /host/status"] = RouteClass.Status,
        ["GET /host/capabilities"] = RouteClass.Status,
        ["GET /v1/models"] = RouteClass.Status,
        ["GET /host/performance"] = RouteClass.Status,
        ["GET /host/models/loaded"] = RouteClass.Status,
        ["GET /host/health"] = RouteClass.Status,
        ["GET /host/backends"] = RouteClass.HostControl,
        ["POST /host/ease-off"] = RouteClass.HostControl,
        ["DELETE /host/ease-off"] = RouteClass.HostControl,
        ["POST /host/warmup"] = RouteClass.Chat,
        ["POST /host/tokenize"] = RouteClass.Chat,
        ["POST /v1/chat/completions"] = RouteClass.Chat,
        ["POST /v1/embeddings"] = RouteClass.Embeddings,
        ["POST /v1/rerank"] = RouteClass.Embeddings,
        ["POST /host/auth/requests"] = RouteClass.Auth,
        ["GET /host/auth/requests/{id}"] = RouteClass.Auth,
        ["DELETE /host/auth/token"] = RouteClass.Auth,
        ["GET /v1/events/feed"] = RouteClass.Feeds,
        ["GET /host/inbox"] = RouteClass.Feeds,
        ["POST /v1/audio/transcriptions"] = RouteClass.Transcription,
        ["GET /host/models"] = RouteClass.ModelControl,
        ["POST /host/models/load"] = RouteClass.ModelControl,
        ["POST /host/models/unload"] = RouteClass.ModelControl,
        ["GET /host/placement"] = RouteClass.ModelControl,
        ["POST /host/models/negotiate"] = RouteClass.ModelNegotiation,
        ["GET /host/models/negotiate/{id}"] = RouteClass.ModelNegotiation,
        ["DELETE /host/models/negotiate/{id}"] = RouteClass.ModelNegotiation,
        ["POST /host/models/negotiate/{id}/download"] = RouteClass.ModelNegotiation,
        ["GET /host/models/leases"] = RouteClass.ModelNegotiation,
        ["POST /host/models/leases/{id}/heartbeat"] = RouteClass.ModelNegotiation,
        ["DELETE /host/models/leases/{id}"] = RouteClass.ModelNegotiation,
        ["POST /host/placement"] = RouteClass.ModelControl,
        ["GET /host/media/encoders"] = RouteClass.Media,
        ["POST /host/uploads"] = RouteClass.Media,
        ["GET /host/uploads/{id}"] = RouteClass.Media,
        ["DELETE /host/uploads/{id}"] = RouteClass.Media,
        ["GET /host/vision/models"] = RouteClass.Vision,
        ["POST /host/vision/embed"] = RouteClass.Vision,
        ["POST /host/vision/caption"] = RouteClass.Vision,
        ["POST /host/vision/ocr"] = RouteClass.Vision,
        ["POST /host/faces/analyse"] = RouteClass.Vision,
        ["POST /host/faces/embed"] = RouteClass.Vision,
        ["GET /host/voices"] = RouteClass.Voice,
        ["POST /host/voices"] = RouteClass.Voice,
        ["PATCH /host/voices/{id}"] = RouteClass.Voice,
        ["DELETE /host/voices/{id}"] = RouteClass.Voice,
        ["POST /host/speech/jobs"] = RouteClass.Voice,
        ["GET /host/speech/jobs/{id}"] = RouteClass.Voice,
        ["GET /host/speech/jobs/{id}/audio"] = RouteClass.Voice,
        ["DELETE /host/speech/jobs/{id}"] = RouteClass.Voice,
    };

    private static RouteClass ClassOf(string method, string template) =>
        RouteCapabilities.Classify(method, string.Join('/', template.Split('/').Select(s => s.StartsWith('{') ? "x1" : s)));

    private static RouteClass? ExpectedFor(string method, string template)
    {
        if (Expected.TryGetValue($"{method} {template}", out var known))
        {
            return known;
        }

        // Whole families whose members all share one class.
        return template switch
        {
            _ when template.StartsWith("/host/image/", StringComparison.Ordinal) => RouteClass.Images,
            _ when template.StartsWith("/host/video/", StringComparison.Ordinal) => RouteClass.Video,
            _ when template.StartsWith("/host/music/", StringComparison.Ordinal) || template.StartsWith("/host/stems/", StringComparison.Ordinal) => RouteClass.Music,
            _ => null,
        };
    }

    [Fact]
    public async Task EveryRouteOfTheHostIsInTheTableWithItsExpectedClass()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, Loopback);
        var routes = harness.Shell.Runtime.Pipeline.RouteTemplates;
        Assert.True(routes.Count > 60, $"only {routes.Count} routes mapped");

        List<string> problems = [];
        foreach (var (method, template) in routes)
        {
            var actual = ClassOf(method, template);
            var expected = ExpectedFor(method, template);
            if (actual == RouteClass.Unlisted || expected is null || expected != actual)
            {
                problems.Add($"{method} {template}: table {actual}, expected {expected?.ToString() ?? "(not listed in this test)"}");
            }
        }

        Assert.True(problems.Count == 0, "Routes missing from the shared route table:\n" + string.Join('\n', problems));

        // Every class that needs a capability names one, and every listed route is reachable for an unrestricted device.
        foreach (var (method, template) in routes)
        {
            var route = ClassOf(method, template);
            var needs = RouteCapabilities.DeviceNeeds(route);
            Assert.All(needs, c => Assert.True(DeviceCapabilities.IsValid(c)));
            Assert.Null(RouteCapabilities.DeviceLacks(route, []));
            if (needs.Count > 0)
            {
                Assert.NotNull(RouteCapabilities.DeviceLacks(route, DeviceCapabilities.All.ToList()));
            }
        }
    }

    [Fact]
    public async Task TheControlMessageSwitchesACapabilityAndSavesIt()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, Loopback);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var device = harness.Shell.Remote.Devices.Add("Phone", System.Security.Cryptography.RandomNumberGenerator.GetBytes(91));

        static JsonElement Payload(string id, string capability, bool allowed) => JsonSerializer.SerializeToElement(
            new SetDeviceCapabilityCommand { DeviceId = id, Capability = capability, Allowed = allowed },
            AiHostJsonContext.Default.SetDeviceCapabilityCommand);

        var answer = await client.ExchangeAsync(ControlTypes.RemoteSetDeviceCapability, Payload(device.Id, DeviceCapabilities.Video, false));
        var status = answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.RemoteStatus)!;
        Assert.Equal([DeviceCapabilities.Video], status.Devices.Single().DeniedCapabilities);
        Assert.Equal([DeviceCapabilities.Video], (await client.GetRemoteAsync()).Devices.Single().DeniedCapabilities);
        Assert.Equal([DeviceCapabilities.Video], harness.Shell.Remote.Devices.Find(device.Id)!.DeniedCapabilities);

        answer = await client.ExchangeAsync(ControlTypes.RemoteSetDeviceCapability, Payload(device.Id, DeviceCapabilities.Video, true));
        Assert.Empty(answer.Payload!.Value.Deserialize(AiHostJsonContext.Default.RemoteStatus)!.Devices.Single().DeniedCapabilities);

        var invalid = await Assert.ThrowsAsync<ControlPipeException>(() =>
            client.ExchangeAsync(ControlTypes.RemoteSetDeviceCapability, Payload(device.Id, "music", false)));
        Assert.Equal(ErrorCodes.InvalidRequest, invalid.Code);
        var unknown = await Assert.ThrowsAsync<ControlPipeException>(() =>
            client.ExchangeAsync(ControlTypes.RemoteSetDeviceCapability, Payload("dev_missing", DeviceCapabilities.Chat, false)));
        Assert.Equal(ErrorCodes.NotFound, unknown.Code);
    }
}
