using System.Net;
using System.Net.Http;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Server.Tests;

/// <summary>Tool tokens over the real loopback server (docs/design/tool-tokens.md).</summary>
public sealed class ToolTokenHostTests : IAsyncLifetime
{
    private TestHost _host = null!;

    public async ValueTask InitializeAsync() => _host = await TestHost.StartAsync();

    public async ValueTask DisposeAsync() => await _host.DisposeAsync();

    private static string Code(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    [Fact]
    public async Task No_http_route_mints_or_revokes_tool_tokens()
    {
        var appToken = await _host.GetTokenAsync();
        string[] paths = ["/host/tools", "/host/tool-tokens", "/host/tools/tokens", "/host/auth/tools", "/host/auth/tool-tokens"];
        foreach (var path in paths)
        {
            foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post, HttpMethod.Delete })
            {
                using var request = _host.Authed(method, path, appToken, method == HttpMethod.Post ? "{}" : null);
                using var response = await _host.Http.SendAsync(request);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal(ErrorCodes.NotFound, Code(await response.Content.ReadAsStringAsync()));
            }
        }

        Assert.False(_host.Registry.ToolAccessEnabled);
        Assert.Empty(_host.Registry.ListToolTokens().Tokens);
    }

    [Fact]
    public async Task A_tool_token_works_within_its_scopes_and_is_refused_at_once_after_revoke()
    {
        await _host.Registry.SetToolAccessAsync(true, CancellationToken.None);
        var created = await _host.Registry.CreateToolTokenAsync(new ToolTokenCreate
        {
            Name = "Build script", Scopes = [ToolScopes.Chat], RequestsPerMinute = 10, MaxConcurrent = 1,
        }, CancellationToken.None);

        using (var chat = _host.Authed(HttpMethod.Post, Routes.ChatCompletions, created.Token,
                   """{ "messages": [ { "role": "user", "content": "Hi" } ] }"""))
        using (var response = await _host.Http.SendAsync(chat))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var embed = _host.Authed(HttpMethod.Post, Routes.Embeddings, created.Token, """{ "input": "x" }"""))
        using (var response = await _host.Http.SendAsync(embed))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal(ErrorCodes.ToolScopeDenied, Code(await response.Content.ReadAsStringAsync()));
        }

        await _host.Registry.RevokeToolTokenAsync(created.Summary.TokenId, CancellationToken.None);
        using (var status = _host.Authed(HttpMethod.Get, Routes.Status, created.Token))
        using (var response = await _host.Http.SendAsync(status))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal(ErrorCodes.TokenRevoked, Code(await response.Content.ReadAsStringAsync()));
        }
    }
}
