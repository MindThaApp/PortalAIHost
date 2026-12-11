using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Linux;
using PortalAIHost.Service;

namespace PortalAIHost.LinuxService;

internal static class Program
{
    public const int StartFailedExitCode = 4;
    public const int AlreadyRunningExitCode = 5;
    private const string Usage = """
        portal-ai-host [run]                     run the host (default)
        portal-ai-host status                    show the running host's status
        portal-ai-host pair                      open a pairing code (prints the QR text and link)
        portal-ai-host remote on|off [port]      let other devices use this PC's AI (LAN listener and relay)
        portal-ai-host requests                  list pending app access requests
        portal-ai-host approve|deny <id>         decide an app access request
        portal-ai-host models list               list installed models (host stopped or running)
        portal-ai-host models add <file.gguf>    register a model file where it is (never copied, moved or deleted)
        portal-ai-host models use <id>           make an installed model the active chat or embedding model
        portal-ai-host version

        Folders: PORTALAIHOST_DATA_ROOT (one folder with data, config and state) or the XDG variables.
        Status port: PORTALAIHOST_STATUS_PORT (default 41880, loopback only).
        Engines: PORTALAIHOST_ENGINE_ROOT (default: the engine folder beside the executable), PORTALAIHOST_ENGINE_FLAVOUR.
        """;

    private static async Task<int> Main(string[] args)
    {
        var command = args.Length == 0 ? "run" : args[0];
        try
        {
            return command switch
            {
                "run" => await RunAsync().ConfigureAwait(false),
                "version" => Print(Version()),
                "help" or "--help" or "-h" => Print(Usage),
                "status" => await Admin(HttpMethod.Get, "/status.json", auth: false, args).ConfigureAwait(false),
                "pair" => await Admin(HttpMethod.Post, "/admin/pair", auth: true, args, Pair).ConfigureAwait(false),
                "requests" => await Admin(HttpMethod.Get, "/admin/requests", auth: true, args).ConfigureAwait(false),
                "approve" when args.Length == 2 => await Admin(HttpMethod.Post, "/admin/approve/" + Uri.EscapeDataString(args[1]), true, args).ConfigureAwait(false),
                "deny" when args.Length == 2 => await Admin(HttpMethod.Post, "/admin/deny/" + Uri.EscapeDataString(args[1]), true, args).ConfigureAwait(false),
                "remote" when args.Length >= 2 && args[1] is "on" or "off" =>
                    await Admin(HttpMethod.Post, "/admin/remote/" + args[1] + (args.Length > 2 ? "?port=" + Uri.EscapeDataString(args[2]) : ""), true, args).ConfigureAwait(false),
                "models" => await ModelsAsync(args).ConfigureAwait(false),
                _ => Fail(Usage),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Fail("portal-ai-host: " + ex.Message);
        }
    }

    private static string Version() => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    private static int Print(string text)
    {
        Console.Out.WriteLine(text);
        return 0;
    }

    private static int Fail(string text)
    {
        Console.Error.WriteLine(text);
        return 2;
    }

    private static LinuxPaths Paths() => LinuxPaths.Resolve(Environment.GetEnvironmentVariable);

    private static int StatusPort() =>
        int.TryParse(Environment.GetEnvironmentVariable("PORTALAIHOST_STATUS_PORT"), out var p) && p is > 0 and < 65536 ? p : StatusServer.DefaultPort;

    private static async Task<int> RunAsync()
    {
        var paths = Paths();
        Directory.CreateDirectory(paths.StateRoot);
        var protector = new LinuxFileSecretProtector(paths.SecretsFolder);
        var catalogue = CatalogueSource.Load(AppContext.BaseDirectory, Environment.GetEnvironmentVariable);
        LinuxHost? host;
        try
        {
            host = await LinuxHost.StartAsync(new LinuxHostOptions
            {
                Paths = paths,
                KeyProtector = protector,
                SecretProtector = protector.ForPurpose("client-secret"),
                CallerResolver = new LinuxCallerIdentityResolver(),
                Hardware = new LinuxHardwareProbe([paths.DataRoot]),
                UsageProbe = new LinuxProcessUsageProbe(),
                EaseOffSensors = new LinuxEaseOffSensors(),
                Catalogue = catalogue,
                EngineRoot = Environment.GetEnvironmentVariable("PORTALAIHOST_ENGINE_ROOT") is { Length: > 0 } engineRoot && Path.IsPathFullyQualified(engineRoot) ? engineRoot : null,
                HostVersion = Version(),
                StatusPort = StatusPort(),
                Log = line => Console.Out.WriteLine(line),
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await Console.Error.WriteLineAsync("Portal AI Host could not start: " + ex.GetType().Name + ": " + ex.Message).ConfigureAwait(false);
            return StartFailedExitCode;
        }

        if (host is null)
        {
            await Console.Error.WriteLineAsync("Portal AI Host is already running for this user (lock " + paths.LockFile + ").").ConfigureAwait(false);
            return AlreadyRunningExitCode;
        }

        await using (host)
        {
            using var term = System.Runtime.InteropServices.PosixSignalRegistration.Create(
                System.Runtime.InteropServices.PosixSignal.SIGTERM, c => { c.Cancel = true; host.RequestStop(); });
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; host.RequestStop(); };
            Console.Out.WriteLine($"Portal AI Host {Version()} serving {host.Server.BaseUrl}; status page {host.Status.BaseUrl}");
            await host.Completion.ConfigureAwait(false);
            Console.Out.WriteLine("Portal AI Host stopping.");
        }

        return 0;
    }

    private static async Task<int> Admin(HttpMethod method, string path, bool auth, string[] args, Func<JsonObject, string>? format = null)
    {
        _ = args;
        var paths = Paths();
        var port = StatusPort();

        // The admin token goes to whatever listens on the port, so first make sure that is this user's host and not a
        // program another local user started on the same port while the host was down.
        if (ProcNet.CurrentUid() is not { } uid)
        {
            return Fail("Cannot read this process's user id from /proc; refusing to talk to the host.");
        }

        switch (ProcNet.LoopbackListenerOwner(ProcNet.ReadTcpRows(), port, uid))
        {
            case ProcNet.ListenerOwner.None:
                return Fail($"Nothing listens on 127.0.0.1:{port}; is the host running as this user?");
            case ProcNet.ListenerOwner.OtherUser:
                return Fail($"127.0.0.1:{port} is held by a program of another user, not by this user's host; refusing to send it anything.");
        }

        using var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = (context, ct) => ConnectToOwnListenerAsync(context.DnsEndPoint.Port, uid, ct),
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(method, "http://127.0.0.1:" + port + path);
        if (auth)
        {
            var tokenFile = Path.Combine(paths.SecretsFolder, StatusServer.AdminTokenFileName);
            if (!File.Exists(tokenFile))
            {
                return Fail("The admin token file does not exist; is the host running as this user? (" + tokenFile + ")");
            }

            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", File.ReadAllText(tokenFile).Trim());
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.InnerException is IOException inner)
        {
            return Fail("portal-ai-host: " + inner.Message);
        }

        using var ownedResponse = response;
        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return Fail($"The host answered {(int)response.StatusCode}. {body}");
        }

        Console.Out.WriteLine(format is not null && JsonNode.Parse(body) is JsonObject o ? format(o) : body);
        return 0;
    }

    /// <summary>
    /// Connects to the status port and checks, before any byte is sent, that the accepted end of this very connection
    /// belongs to <paramref name="uid"/> (an accepted socket carries its listener's user id in <c>/proc/net/tcp</c>).
    /// This closes the gap between the listener check above and the connection.
    /// </summary>
    private static async ValueTask<Stream> ConnectToOwnListenerAsync(int port, int uid, CancellationToken ct)
    {
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), ct).ConfigureAwait(false);
            if (socket.RemoteEndPoint is not IPEndPoint server || socket.LocalEndPoint is not IPEndPoint client ||
                ProcNet.ServerSideUid(ProcNet.ReadTcpRows(), server, client) != uid)
            {
                throw new IOException($"The program on 127.0.0.1:{port} does not run as this user; refusing to send it anything.");
            }

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static string Pair(JsonObject o) =>
        $"Pairing code: {o["code"]} (expires {o["expires_at"]})\nHost: {o["host_name"]} at {o["address"]}:{o["port"]}\nLink: {o["link_text"]}\nQR text: {o["qr_text"]}";

    private static async Task<int> ModelsAsync(string[] args)
    {
        if (args.Length < 2)
        {
            return Fail(Usage);
        }

        if (args[1] == "use" && args.Length == 3)
        {
            return await Admin(HttpMethod.Post, "/admin/activate/" + Uri.EscapeDataString(args[2]), true, args).ConfigureAwait(false);
        }

        // list and add work on the store directly; the store lock means the host must not be running for add.
        var paths = Paths();
        using var store = ModelStore.OpenOrCreate(Path.Combine(paths.DataRoot, "models"));
        if (args[1] == "list")
        {
            foreach (var m in await store.ListAsync(CancellationToken.None).ConfigureAwait(false))
            {
                Console.Out.WriteLine($"{m.Id}\t{m.Kind}\t{(m.IsComplete ? "ready" : "incomplete")}\t{m.DisplayName}");
            }

            return 0;
        }

        if (args[1] == "add" && args.Length == 3)
        {
            var file = Path.GetFullPath(args[2]);
            if (!File.Exists(file) || !file.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("Give the path of an existing .gguf file.");
            }

            var model = await store.AddExternalAsync(file, ModelKinds.Chat, EngineKinds.LlamaServer, CancellationToken.None).ConfigureAwait(false);
            Console.Out.WriteLine($"Registered {model.Id} ({model.DisplayName}); the file stays where it is.");
            return 0;
        }

        return Fail(Usage);
    }
}
