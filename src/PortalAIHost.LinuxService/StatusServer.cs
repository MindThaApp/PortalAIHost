using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Platform.Linux;

namespace PortalAIHost.LinuxService;

/// <summary>
/// The optional local status page: <c>127.0.0.1</c> only, separate from the API port. <c>GET /</c> and
/// <c>GET /status.json</c> are read-only and carry no token or pairing code. The few admin actions (open a pairing code,
/// approve an access request, turn other devices on or off, choose a model) need the admin token file under the state folder
/// (<c>0600</c>, so only the host's own user can read it). Requests with a foreign Host or any Origin header are refused, so a
/// web page in a browser cannot drive it.
/// </summary>
public sealed class StatusServer : IAsyncDisposable
{
    public const int DefaultPort = 41880;
    public const string AdminTokenFileName = "admin.token";

    private readonly WebApplication _app;
    private readonly LinuxHost _host;
    private readonly byte[] _adminToken;

    private StatusServer(WebApplication app, LinuxHost host, byte[] adminToken)
    {
        _app = app;
        _host = host;
        _adminToken = adminToken;
    }

    public int Port { get; private set; }

    public string BaseUrl => "http://127.0.0.1:" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static async Task<StatusServer> StartAsync(LinuxHost host, CancellationToken ct)
    {
        var token = LoadOrCreateToken(host.AdminTokenPath);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 4096;
            k.Listen(IPAddress.Loopback, host.Options.StatusPort);
        });
        var app = builder.Build();
        var server = new StatusServer(app, host, token);
        server.Map();
        await app.StartAsync(ct).ConfigureAwait(false);
        server.Port = new Uri(app.Urls.First()).Port;
        return server;
    }

    private void Map()
    {
        _app.Use(async (ctx, next) =>
        {
            if (!HostAllowed(ctx.Request) || ctx.Request.Headers.ContainsKey("Origin"))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["Content-Security-Policy"] = "default-src 'none'; style-src 'unsafe-inline'";
            await next().ConfigureAwait(false);
        });
        _app.MapGet("/", async ctx =>
        {
            ctx.Response.ContentType = "text/html; charset=utf-8";
            await ctx.Response.WriteAsync(StatusPage.Html(await BuildStatusAsync(ctx.RequestAborted).ConfigureAwait(false)), ctx.RequestAborted)
                .ConfigureAwait(false);
        });
        _app.MapGet("/status.json", async ctx =>
        {
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync((await BuildStatusAsync(ctx.RequestAborted).ConfigureAwait(false)).ToJsonString(), ctx.RequestAborted)
                .ConfigureAwait(false);
        });
        _app.MapGet("/admin/requests", ctx => Admin(ctx, async () =>
            await Task.FromResult(new JsonObject
            {
                ["requests"] = new JsonArray([.. _host.Registry.PendingRequests.Select(r => (JsonNode?)new JsonObject
                {
                    ["id"] = r.RequestId, ["app_id"] = r.AppId, ["app_name"] = r.AppName, ["reason"] = r.Reason,
                    ["exe"] = r.Caller.ExePath, ["expires_at"] = r.ExpiresAt,
                })]),
            }).ConfigureAwait(false)));
        _app.MapPost("/admin/approve/{id}", ctx => Admin(ctx, async () =>
        {
            await _host.Registry.ApproveAsync((string)ctx.Request.RouteValues["id"]!, ctx.RequestAborted).ConfigureAwait(false);
            return new JsonObject { ["ok"] = true };
        }));
        _app.MapPost("/admin/deny/{id}", ctx => Admin(ctx, async () =>
        {
            await _host.Registry.DenyAsync((string)ctx.Request.RouteValues["id"]!, ctx.RequestAborted).ConfigureAwait(false);
            return new JsonObject { ["ok"] = true };
        }));
        _app.MapPost("/admin/pair", ctx => Admin(ctx, async () =>
        {
            var offer = _host.Remote.StartPairing();
            return await Task.FromResult(new JsonObject
            {
                ["code"] = offer.Code, ["expires_at"] = offer.ExpiresAt, ["host_name"] = offer.HostName, ["address"] = offer.Address,
                ["port"] = offer.Port, ["qr_text"] = offer.QrText, ["link_text"] = offer.LinkText,
            }).ConfigureAwait(false);
        }));
        _app.MapPost("/admin/remote/{state}", ctx => Admin(ctx, async () =>
        {
            var me = this;
            var enable = string.Equals((string)ctx.Request.RouteValues["state"]!, "on", StringComparison.Ordinal);
            var next = _host.Settings.Current;
            next.Remote.Enabled = enable;
            if (int.TryParse(ctx.Request.Query["port"], out var port) && port is >= RemoteApi.DefaultPort and <= RemoteApi.LastPort)
            {
                next.Remote.Port = port;
            }

            _host.Settings.Save(next);
            await _host.Remote.ApplyAsync(next.Remote, ctx.RequestAborted).ConfigureAwait(false);
            return new JsonObject { ["enabled"] = next.Remote.Enabled, ["port"] = next.Remote.Port };
        }));
        _app.MapPost("/admin/activate/{id}", ctx => Admin(ctx, async () =>
        {
            await _host.ActivateAsync((string)ctx.Request.RouteValues["id"]!, ctx.RequestAborted).ConfigureAwait(false);
            return new JsonObject { ["ok"] = true };
        }));
    }

    private async Task Admin(HttpContext ctx, Func<Task<JsonObject>> action)
    {
        var me = this;
        if (!me.TokenOk(ctx.Request))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        try
        {
            var result = await action().ConfigureAwait(false);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(result.ToJsonString(), ctx.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            ctx.Response.StatusCode = StatusCodes.Status409Conflict;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(new JsonObject { ["error"] = ex.Message }.ToJsonString(), ctx.RequestAborted).ConfigureAwait(false);
        }
    }

    private bool TokenOk(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var given = Encoding.UTF8.GetBytes(header[prefix.Length..].Trim());
        return CryptographicOperations.FixedTimeEquals(given.Length == _adminToken.Length ? given : new byte[_adminToken.Length], _adminToken)
            && given.Length == _adminToken.Length;
    }

    /// <summary>Only the loopback names with this server's own port: a rebinding page uses another Host.</summary>
    private bool HostAllowed(HttpRequest request)
    {
        var port = Port;
        var host = request.Host;
        return host.Port == port && (host.Host is "127.0.0.1" or "localhost" or "[::1]");
    }

    internal async Task<JsonObject> BuildStatusAsync(CancellationToken ct)
    {
        var rt = _host.Runtime;
        var remote = _host.Remote.Snapshot();
        var engines = new JsonObject();
        foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding })
        {
            engines[kind] = new JsonObject
            {
                ["state"] = rt.EngineStateOf(kind)?.ToString().ToLowerInvariant() ?? "none",
                ["model"] = rt.GetActive(kind)?.ModelId,
            };
        }

        var models = await _host.Store.ListAsync(ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["service"] = ApiInfo.ServiceName,
            ["platform"] = "linux",
            ["version"] = _host.Options.HostVersion,
            ["api_url"] = _host.Server.BaseUrl,
            ["engines"] = engines,
            ["engine_files"] = new JsonObject(LinuxEngines.Files(_host.Options.EngineRoot ?? Path.Combine(AppContext.BaseDirectory, "engine"))
                .Select(f => KeyValuePair.Create(f.Flavour, (JsonNode?)f.Present))),
            ["installed_models"] = new JsonArray([.. models.Where(m => m.IsComplete).Select(m => (JsonNode?)new JsonObject
            {
                ["id"] = m.Id, ["name"] = m.DisplayName, ["kind"] = m.Kind, ["size_bytes"] = m.TotalBytes,
            })]),
            ["remote"] = new JsonObject
            {
                ["enabled"] = remote.Enabled,
                ["listening"] = remote.Listening,
                ["port"] = remote.Port,
                ["addresses"] = new JsonArray([.. remote.Addresses.Select(a => (JsonNode?)a)]),
                ["fingerprint"] = remote.Fingerprint,
                ["relay"] = remote.Relay,
                ["problem"] = remote.Problem,
                ["paired_devices"] = remote.Devices.Count,
            },
            ["pending_access_requests"] = _host.Registry.PendingRequests.Count,
        };
    }

    private static byte[] LoadOrCreateToken(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        LinuxFileSecretProtector.CreateOwnerOnlyFolder(folder);
        if (File.Exists(path))
        {
            var existing = Encoding.UTF8.GetBytes(File.ReadAllText(path).Trim());
            if (existing.Length >= 32)
            {
                return existing;
            }
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        using (var stream = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        }))
        {
            stream.Write(Encoding.UTF8.GetBytes(token));
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return Encoding.UTF8.GetBytes(token);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
