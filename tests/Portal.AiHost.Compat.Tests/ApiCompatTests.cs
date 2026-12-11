using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Linux;

namespace Portal.AiHost.Compat.Tests;

/// <summary>The HTTP API as a client sees it (docs/api-v1.md), against the Linux host.</summary>
public sealed class ApiCompatTests : IAsyncLifetime
{
    private LinuxCompatHost _host = null!;
    private HttpClient _http = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await LinuxCompatHost.StartAsync(new FakeEngineOptions { Reply = "Hello from the fake engine" });
        _http = new HttpClient { BaseAddress = new Uri(_host.ApiBaseUrl), Timeout = TimeSpan.FromSeconds(30) };
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _host.DisposeAsync();
    }

    [LinuxFact]
    public async Task Ping_names_the_service_and_the_api_version()
    {
        using var response = await _http.GetAsync("/host/ping");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(ApiInfo.ServiceName, root.GetProperty("service").GetString());
        Assert.Equal("1", root.GetProperty("api_version").GetString());
        Assert.False(string.IsNullOrEmpty(root.GetProperty("instance_id").GetString()));
    }

    [LinuxFact]
    public async Task Discovery_file_names_this_host_and_port()
    {
        var file = Portal.AiHost.Server.DiscoveryFileWriter.TryRead(_host.DiscoveryPath);
        Assert.NotNull(file);
        Assert.Equal(ApiInfo.ServiceName, file!.Service);
        using var response = await _http.GetAsync("/host/ping");
        var ping = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(ping.GetProperty("instance_id").GetString(), file.InstanceId);
        Assert.EndsWith(":" + file.Port, _host.ApiBaseUrl);
    }

    [LinuxFact]
    public async Task Calls_without_a_token_are_refused_with_the_error_envelope()
    {
        using var response = await _http.GetAsync(Routes.Models);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error");
        Assert.False(string.IsNullOrEmpty(error.GetProperty("code").GetString()));
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
    }

    [LinuxFact]
    public async Task A_foreign_host_header_is_refused()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/host/ping");
        request.Headers.Host = "evil.example.test";
        using var response = await _http.SendAsync(request);
        Assert.True(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest, response.StatusCode.ToString());
    }

    [LinuxFact]
    public async Task Access_flow_gives_a_token_that_lists_models_and_chats()
    {
        var token = await ClientCalls.GetTokenAsync(_host, _http);
        Assert.StartsWith(ApiInfo.TokenPrefix, token, StringComparison.Ordinal);

        using var models = await _http.SendAsync(ClientCalls.Authed(HttpMethod.Get, Routes.Models, token));
        Assert.Equal(HttpStatusCode.OK, models.StatusCode);
        Assert.Contains("qwen3-30b-a3b-q4km", await models.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var chat = await _http.SendAsync(ClientCalls.Authed(HttpMethod.Post, Routes.ChatCompletions, token,
            """{ "messages": [ { "role": "user", "content": "Hi" } ] }"""));
        Assert.Equal(HttpStatusCode.OK, chat.StatusCode);
        var content = JsonDocument.Parse(await chat.Content.ReadAsStringAsync()).RootElement
            .GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        Assert.Equal("Hello from the fake engine", content);
    }

    [LinuxFact]
    public async Task Streaming_chat_ends_with_done()
    {
        var token = await ClientCalls.GetTokenAsync(_host, _http);
        using var response = await _http.SendAsync(ClientCalls.Authed(HttpMethod.Post, Routes.ChatCompletions, token,
            """{ "messages": [ { "role": "user", "content": "Hi" } ], "stream": true }"""), HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("data: ", body, StringComparison.Ordinal);
        Assert.EndsWith("data: [DONE]", body.TrimEnd(), StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task A_revoked_or_made_up_token_is_refused()
    {
        using var response = await _http.SendAsync(ClientCalls.Authed(HttpMethod.Get, Routes.Models, ApiInfo.TokenPrefix + new string('A', 43)));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [LinuxFact]
    public void The_real_linux_resolver_identifies_this_process_as_the_same_user()
    {
        // A loopback connection from this process to the host's listener: the resolver must find us through /proc.
        using var client = new System.Net.Sockets.TcpClient();
        var port = new Uri(_host.ApiBaseUrl).Port;
        client.Connect(IPAddress.Loopback, port);
        var local = (IPEndPoint)client.Client.LocalEndPoint!;
        var remote = (IPEndPoint)client.Client.RemoteEndPoint!;
        var identity = new LinuxCallerIdentityResolver().Resolve(local, remote);
        Assert.NotNull(identity);
        Assert.Equal(Environment.ProcessId, identity!.ProcessId);
        Assert.True(identity.SameUser);
        Assert.False(identity.Verified);
    }
}
