using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Linux;
using PortalAIHost.LinuxService;

namespace Portal.AiHost.Compat.Tests;

/// <summary>
/// The host under test, seen only through what a client may rely on: the API address, the discovery file, the access
/// flow and the paired-device listener. The protocol tests use this interface only, so a second implementation (the Windows
/// host) can run the same tests.
/// </summary>
public interface ICompatHost : IAsyncDisposable
{
    string ApiBaseUrl { get; }

    string DiscoveryPath { get; }

    /// <summary>Opens a pairing code on the host and returns the QR text a device would scan, plus the LAN port.</summary>
    (string QrText, string Code, int Port, string Fingerprint) OpenPairing();

    /// <summary>Runs on the host: approves the next pending access request (the owner's click).</summary>
    Task ApproveAsync(string requestId);

    Task<int> PairedDeviceCountAsync();

    /// <summary>Waits for an access request and returns its id.</summary>
    Task<string> NextPendingRequestAsync();
}

public sealed class TempFolder : IDisposable
{
    public TempFolder() => Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pah-compat-" + Guid.NewGuid().ToString("N"));

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>An in-process Linux host with the shared fake engines, the real Linux key protector and caller resolver.</summary>
public sealed class LinuxCompatHost : ICompatHost
{
    private readonly TempFolder _folder = new();

    private LinuxCompatHost()
    {
    }

    public LinuxHost Host { get; private set; } = null!;

    public FakeEngineSupervisor Chat { get; private set; } = null!;

    public string RootPath => _folder.Path;

    public string ApiBaseUrl => Host.Server.BaseUrl;

    public string DiscoveryPath => Portal.AiHost.Server.DiscoveryFileWriter.PathFor(Host.Options.Paths.DataRoot);

    public static async Task<LinuxCompatHost> StartAsync(FakeEngineOptions? chat = null)
    {
        var fixture = new LinuxCompatHost();
        var paths = LinuxPaths.Resolve(k => k == LinuxPaths.RootVariable ? fixture._folder.Path : null);
        var protector = new LinuxFileSecretProtector(paths.SecretsFolder);
        fixture.Chat = new FakeEngineSupervisor(ModelKinds.Chat, chat);
        var supervisors = new Dictionary<string, IEngineSupervisor>
        {
            [ModelKinds.Chat] = fixture.Chat,
            [ModelKinds.Embedding] = new FakeEngineSupervisor(ModelKinds.Embedding),
        };
        fixture.Host = (await LinuxHost.StartAsync(new LinuxHostOptions
        {
            Paths = paths,
            KeyProtector = protector,
            SecretProtector = protector.ForPurpose("client-secret"),
            CallerResolver = new LinuxCallerIdentityResolver(),
            Hardware = new LinuxHardwareProbe([paths.DataRoot]),
            Supervisors = supervisors,
            TestMode = true,
            ApiPorts = [0],
            StatusPort = 0,
            RemoteTest = new LinuxRemoteTestOptions { Addresses = () => ["192.0.2.20"], AllowSource = _ => true },
        }))!;
        await fixture.Host.Runtime.SetActiveAsync(ModelKinds.Chat, new ActiveModel(ModelKinds.Chat, "qwen3-30b-a3b-q4km",
            "Qwen3 30B A3B", ["/models/fake.gguf"], ContextTokens: 32768, SupportsTools: true), default);
        await fixture.Host.Remote.ApplyAsync(new Portal.AiHost.Contracts.Control.RemoteSettings { Enabled = true });
        return fixture;
    }

    public (string QrText, string Code, int Port, string Fingerprint) OpenPairing()
    {
        var offer = Host.Remote.StartPairing();
        var text = Portal.AiHost.Core.Remote.RemoteNetwork.QrText("127.0.0.1", Host.Remote.Port, offer.Fingerprint,
            Portal.AiHost.Core.Remote.PairingCrypto.Normalize(offer.Code)!, "Linux PC");
        return (text, offer.Code, Host.Remote.Port, offer.Fingerprint);
    }

    public Task ApproveAsync(string requestId) => Host.Registry.ApproveAsync(requestId, default);

    public Task<int> PairedDeviceCountAsync() => Task.FromResult(Host.Remote.Snapshot().Devices.Count);

    public async Task<string> NextPendingRequestAsync()
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (Host.Registry.PendingRequests.Count == 0)
        {
            if (DateTime.UtcNow > until)
            {
                throw new TimeoutException("No access request arrived.");
            }

            await Task.Delay(10);
        }

        return Host.Registry.PendingRequests[0].RequestId;
    }

    public async ValueTask DisposeAsync()
    {
        await Host.DisposeAsync();
        _folder.Dispose();
    }
}

/// <summary>Client-side helpers: plain HTTP against the API, the way an app does it.</summary>
public static class ClientCalls
{
    public static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    public static async Task<string> GetTokenAsync(ICompatHost host, HttpClient http, string appId = "com.example.testapp")
    {
        using var create = await http.PostAsync(Routes.AuthRequests, Json(
            $$"""{ "app_id": "{{appId}}", "app_name": "Test App", "app_version": "1.0.0", "reason": "Compatibility test" }"""));
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        var id = JsonDocument.Parse(await create.Content.ReadAsStringAsync()).RootElement.GetProperty("request_id").GetString()!;
        await host.ApproveAsync(id);
        using var poll = await http.GetAsync($"{Routes.AuthRequests}/{id}?wait_ms=1000");
        var token = JsonDocument.Parse(await poll.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString();
        Assert.NotNull(token);
        return token!;
    }

    public static HttpRequestMessage Authed(HttpMethod method, string path, string token, string? json = null)
    {
        var msg = new HttpRequestMessage(method, path);
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (json is not null)
        {
            msg.Content = Json(json);
        }

        return msg;
    }
}
