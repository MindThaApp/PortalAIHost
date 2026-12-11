using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Portal.AiHost.Engine;
using Portal.AiHost.FakeEngine;
using PortalAIHost.LinuxService;

namespace Portal.AiHost.Compat.Tests;

public sealed class EngineSelectionTests : IDisposable
{
    private readonly TempFolder _root = new();

    public EngineSelectionTests()
    {
        foreach (var flavour in new[] { "vulkan", "rocm", "cpu" })
        {
            var dir = Path.Combine(_root.Path, flavour);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, RuntimeProbe.ExeName), "x");
        }
    }

    public void Dispose() => _root.Dispose();

    [LinuxFact]
    public void Auto_uses_vulkan_and_a_cpu_request_uses_cpu()
    {
        Assert.Equal("vulkan", LinuxEngines.Resolve(_root.Path, null, null, "auto", forceCpu: false).Flavour);
        Assert.Equal("vulkan", LinuxEngines.Resolve(_root.Path, null, null, null, forceCpu: false).Flavour);
        Assert.Equal("cpu", LinuxEngines.Resolve(_root.Path, null, null, "cpu", forceCpu: false).Flavour);
        Assert.Equal("cpu", LinuxEngines.Resolve(_root.Path, null, "cpu", null, forceCpu: false).Flavour);
        Assert.Equal("cpu", LinuxEngines.Resolve(_root.Path, null, null, null, forceCpu: true).Flavour);
    }

    [LinuxFact]
    public void An_explicit_flavour_wins_and_a_missing_one_falls_back()
    {
        Assert.Equal("rocm", LinuxEngines.Resolve(_root.Path, "rocm", null, null, forceCpu: false).Flavour);
        File.Delete(Path.Combine(_root.Path, "rocm", RuntimeProbe.ExeName));
        Assert.Equal("vulkan", LinuxEngines.Resolve(_root.Path, "rocm", null, null, forceCpu: false).Flavour);
        File.Delete(Path.Combine(_root.Path, "vulkan", RuntimeProbe.ExeName));
        var cpu = LinuxEngines.Resolve(_root.Path, null, null, null, forceCpu: false);
        Assert.Equal("cpu", cpu.Flavour);
        Assert.Equal(Path.Combine(_root.Path, "cpu", RuntimeProbe.ExeName), cpu.ExePath);
    }

    [LinuxFact]
    public void The_engine_file_name_has_no_exe_suffix_off_windows()
    {
        Assert.Equal(OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server", RuntimeProbe.ExeName);
    }
}

public sealed class StatusServerTests : IAsyncLifetime
{
    private LinuxCompatHost _host = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await LinuxCompatHost.StartAsync();
        _http = new HttpClient { BaseAddress = new Uri(_host.Host.Status.BaseUrl), Timeout = TimeSpan.FromSeconds(15) };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _host.DisposeAsync();
    }

    private string AdminToken() => File.ReadAllText(_host.Host.AdminTokenPath).Trim();

    private HttpRequestMessage Admin(HttpMethod method, string path, string? token = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token ?? AdminToken());
        return request;
    }

    [LinuxFact]
    public async Task Status_json_and_page_are_served_on_loopback_without_secrets()
    {
        Assert.StartsWith("http://127.0.0.1:", _host.Host.Status.BaseUrl, StringComparison.Ordinal);
        using var json = await _http.GetAsync("/status.json");
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        var text = await json.Content.ReadAsStringAsync();
        var root = JsonDocument.Parse(text).RootElement;
        Assert.Equal("linux", root.GetProperty("platform").GetString());
        Assert.Equal("portal-ai-host", root.GetProperty("service").GetString());
        Assert.Equal("qwen3-30b-a3b-q4km", root.GetProperty("engines").GetProperty("chat").GetProperty("model").GetString());
        Assert.DoesNotContain("pah_", text, StringComparison.Ordinal);
        Assert.DoesNotContain(AdminToken(), text, StringComparison.Ordinal);

        using var page = await _http.GetAsync("/");
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Portal AI Host", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task A_browser_origin_or_a_foreign_host_name_is_refused()
    {
        using var origin = new HttpRequestMessage(HttpMethod.Get, "/status.json");
        origin.Headers.Add("Origin", "http://evil.example.test");
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(origin)).StatusCode);

        using var rebind = new HttpRequestMessage(HttpMethod.Get, "/status.json");
        rebind.Headers.Host = "evil.example.test:" + new Uri(_http.BaseAddress!.ToString()).Port;
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(rebind)).StatusCode);
    }

    [LinuxFact]
    public async Task Admin_calls_need_the_token_file_secret()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsync("/admin/pair", null)).StatusCode);
        using var wrong = Admin(HttpMethod.Post, "/admin/pair", "not-the-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(wrong)).StatusCode);
        using var wrongLong = Admin(HttpMethod.Post, "/admin/pair", new string('x', AdminToken().Length));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.SendAsync(wrongLong)).StatusCode);

        using var ok = Admin(HttpMethod.Post, "/admin/pair");
        using var response = await _http.SendAsync(ok);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var offer = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.StartsWith("portalai://pair", offer.GetProperty("link_text").GetString(), StringComparison.Ordinal);
    }

    [LinuxFact]
    public void The_admin_token_file_is_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_host.Host.AdminTokenPath));
    }

    [LinuxFact]
    public async Task An_access_request_can_be_listed_and_approved_through_the_admin_api()
    {
        using var api = new HttpClient { BaseAddress = new Uri(_host.ApiBaseUrl) };
        using var create = await api.PostAsync(Portal.AiHost.Contracts.Routes.AuthRequests, ClientCalls.Json(
            """{ "app_id": "com.example.cli", "app_name": "Cli App", "app_version": "1.0.0", "reason": "test" }"""));
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        var id = JsonDocument.Parse(await create.Content.ReadAsStringAsync()).RootElement.GetProperty("request_id").GetString()!;

        using var list = await _http.SendAsync(Admin(HttpMethod.Get, "/admin/requests"));
        Assert.Contains(id, await list.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var approve = await _http.SendAsync(Admin(HttpMethod.Post, "/admin/approve/" + id));
        Assert.Equal(HttpStatusCode.OK, approve.StatusCode);
        using var poll = await api.GetAsync($"{Portal.AiHost.Contracts.Routes.AuthRequests}/{id}?wait_ms=1000");
        Assert.NotNull(JsonDocument.Parse(await poll.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString());
    }

    [LinuxFact]
    public async Task A_second_host_on_the_same_folders_does_not_start()
    {
        var protector = new Portal.AiHost.Platform.Linux.LinuxFileSecretProtector(_host.Host.Options.Paths.SecretsFolder);
        var second = await LinuxHost.StartAsync(new LinuxHostOptions
        {
            Paths = _host.Host.Options.Paths,
            KeyProtector = protector,
            SecretProtector = protector,
            Supervisors = new Dictionary<string, Portal.AiHost.Core.Abstractions.IEngineSupervisor>(),
            TestMode = true,
            ApiPorts = [0],
            StatusPort = 0,
        });
        Assert.Null(second);
    }

    [LinuxFact]
    public async Task The_host_key_is_stored_protected_and_survives_a_restart()
    {
        var keyFile = Path.Combine(_host.Host.Options.Paths.DataRoot, "host.key");
        Assert.True(File.Exists(keyFile));
        var before = File.ReadAllBytes(keyFile);
        var token = await ClientCalls.GetTokenAsync(_host, new HttpClient { BaseAddress = new Uri(_host.ApiBaseUrl) });
        await _host.Host.DisposeAsync();

        var protector = new Portal.AiHost.Platform.Linux.LinuxFileSecretProtector(_host.Host.Options.Paths.SecretsFolder);
        await using var again = await LinuxHost.StartAsync(new LinuxHostOptions
        {
            Paths = _host.Host.Options.Paths,
            KeyProtector = protector,
            SecretProtector = protector,
            Supervisors = new Dictionary<string, Portal.AiHost.Core.Abstractions.IEngineSupervisor>
            {
                [Portal.AiHost.Contracts.ModelKinds.Chat] = new FakeEngineSupervisor(),
            },
            CallerResolver = new Portal.AiHost.Platform.Linux.LinuxCallerIdentityResolver(),
            TestMode = true,
            ApiPorts = [0],
            StatusPort = 0,
        });
        Assert.NotNull(again);
        Assert.Equal(before, File.ReadAllBytes(keyFile));
        using var api = new HttpClient { BaseAddress = new Uri(again!.Server.BaseUrl) };
        using var request = ClientCalls.Authed(HttpMethod.Get, Portal.AiHost.Contracts.Routes.Models, token);
        Assert.Equal(HttpStatusCode.OK, (await api.SendAsync(request)).StatusCode);
    }
}
