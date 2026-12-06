using Portal.AiHost.Client;
using Portal.AiHost.Contracts;

namespace PhotoFilter;

/// <summary>How to reach the Host.</summary>
internal sealed class ConnectSettings
{
    /// <summary>Host address to use instead of discovery (also read from <c>PORTAL_AI_HOST_URL</c> by the client library).</summary>
    public Uri? HostUrl { get; init; }

    /// <summary>Keep the access token (encrypted for this Windows user) between runs. Off: memory only.</summary>
    public bool PersistToken { get; init; } = true;

    /// <summary>Open the Host if it is installed but not running.</summary>
    public bool StartHost { get; init; } = true;

    public HostAnalyserOptions? AnalyserOptions { get; init; }

    /// <summary>Use this face model of the Host (<c>--face-model</c>). Null: the cache's model if the Host still has it, else the Host's first.</summary>
    public string? FaceModelId { get; init; }

    /// <summary>The <c>id|version</c> of the model the cache was made with.</summary>
    public string? PreferredModelKey { get; set; }
}

/// <summary>A connected Host: its analyser and the client that owns discovery and the token.</summary>
internal sealed class HostConnection(AiHostClient client, HostFaceAnalyser analyser) : IDisposable
{
    public AiHostClient Client { get; } = client;

    public HostFaceAnalyser Analyser { get; } = analyser;

    public void Dispose()
    {
        Analyser.Dispose();
        Client.Dispose();
    }
}

/// <summary>Finds the Host, gets the user's approval if needed, and checks that face analysis works.</summary>
internal static class HostConnector
{
    public const string AppId = "com.mindthaapp.photofilter";
    public const string AppName = "Photo Filter";

    public static string TokenFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalPhotoFilter");

    /// <summary>Refuses a Host address that is not on this PC, before any network call is made.</summary>
    public static void RequireLoopbackOverride()
    {
        var env = Environment.GetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(env))
        {
            return;
        }

        if (!Uri.TryCreate(env, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !HostFaceAnalyser.IsLoopback(uri))
        {
            throw new RunAbortedException(
                $"The environment variable {ApiInfo.UrlOverrideEnvironmentVariable} does not point to this PC (127.0.0.1). Photo Filter only talks to a Host on this PC, so it stopped before contacting anything. Remove the variable or set it to http://127.0.0.1:<port>.",
                ExitCodes.Usage);
        }
    }

    public static async Task<HostConnection> ConnectAsync(ConnectSettings settings, TextWriter log, CancellationToken ct)
    {
        RequireLoopbackOverride();
        var client = AiHostClient.Create(new AiHostClientOptions
        {
            AppId = AppId,
            AppDisplayName = AppName,
            AppVersion = typeof(HostConnector).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
            AccessReason = "Find your family photos among recovered pictures. Everything stays on this PC.",
            TokenStore = CreateTokenStore(settings.PersistToken),
            DiscoveryOverride = settings.HostUrl,
            Discovery = new HostDiscoveryOptions { PackageFamilyNames = HostPackageNames() },
            HostLauncher = settings.StartHost ? null : (_ => Task.FromResult(false)),
        });
        try
        {
            await EnsureReadyAsync(client, log, ct).ConfigureAwait(false);
            if (client.BaseAddress is not { } address || client.GetBearerToken() is null)
            {
                throw new RunAbortedException("Portal AI Host did not give access.", ExitCodes.HostUnavailable);
            }

            await CheckCapabilitiesAsync(client, ct).ConfigureAwait(false);
            var analyser = new HostFaceAnalyser(address, client.GetBearerToken, settings.AnalyserOptions);
            try
            {
                await analyser.ResolveModelAsync(settings.FaceModelId, settings.PreferredModelKey, ct).ConfigureAwait(false);
            }
            catch
            {
                analyser.Dispose();
                throw;
            }

            return new HostConnection(client, analyser);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static ITokenStore CreateTokenStore(bool persist)
    {
        if (persist && OperatingSystem.IsWindows())
        {
            // Encrypted for the current Windows user; the file is only this tool's own.
            return new DpapiTokenStore(TokenFolder, AppId);
        }

        return new MemoryTokenStore();
    }

    /// <summary>The Host's package folders under %LOCALAPPDATA%\Packages (names only), then the library's defaults.</summary>
    private static List<string> HostPackageNames()
    {
        var names = new List<string>();
        try
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            if (Directory.Exists(root))
            {
                foreach (var dir in Directory.EnumerateDirectories(root, "*PortalAIHost*"))
                {
                    names.Add(Path.GetFileName(dir));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // fall back to the defaults
        }

        names.AddRange(new HostDiscoveryOptions().PackageFamilyNames);
        return names;
    }

    private static async Task EnsureReadyAsync(AiHostClient client, TextWriter log, CancellationToken ct)
    {
        var state = await client.CheckAsync(ct).ConfigureAwait(false);
        if (state is AiHostState.NotInstalled or AiHostState.NotRunning)
        {
            if (state == AiHostState.NotRunning)
            {
                await log.WriteLineAsync("Portal AI Host is not running. Trying to open it...").ConfigureAwait(false);
                if (await client.TryStartHostAsync(ct).ConfigureAwait(false))
                {
                    state = client.State;
                }
            }

            if (state is AiHostState.NotInstalled or AiHostState.NotRunning)
            {
                throw new RunAbortedException(
                    "Portal AI Host is not running. Open Portal AI Host from the Start menu, wait until its window is ready, and run the command again.",
                    ExitCodes.HostUnavailable);
            }
        }

        if (state is AiHostState.NeedsAccess or AiHostState.Denied or AiHostState.Revoked or AiHostState.Unknown)
        {
            await log.WriteLineAsync(
                "Portal AI Host will ask you to allow \"Photo Filter\". Look for the question in the Host window and choose Allow. Waiting...")
                .ConfigureAwait(false);
            var approved = false;
            for (var round = 0; round < 3 && !approved; round++)
            {
                var result = await client.RequestAccessAsync(wait: true, ct).ConfigureAwait(false);
                if (result.Status == AuthStatuses.Approved)
                {
                    approved = true;
                }
                else if (result.Status == AuthStatuses.Denied)
                {
                    throw new RunAbortedException(
                        "Access was denied in Portal AI Host. Open the Host, go to Apps, allow \"Photo Filter\" and run again. Nothing was changed.",
                        ExitCodes.HostUnavailable);
                }
                else if (result.Status == "unavailable")
                {
                    throw new RunAbortedException("Portal AI Host stopped answering while waiting for approval.", ExitCodes.HostUnavailable);
                }
            }

            if (!approved)
            {
                throw new RunAbortedException(
                    "The access question in Portal AI Host was not answered in time. Run the command again and choose Allow in the Host window.",
                    ExitCodes.HostUnavailable);
            }

            await log.WriteLineAsync("Access allowed.").ConfigureAwait(false);
            state = client.State;
        }

        if (state is not (AiHostState.Ready or AiHostState.NoModel))
        {
            throw new RunAbortedException($"Portal AI Host is not ready (state: {state}).", ExitCodes.HostUnavailable);
        }
    }

    private static async Task CheckCapabilitiesAsync(AiHostClient client, CancellationToken ct)
    {
        HostCapabilities caps;
        try
        {
            caps = await client.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        }
        catch (AiHostException ex)
        {
            throw new RunAbortedException(
                $"Could not read what Portal AI Host can do ({ex.Code}). Check the Host window, then run again.", ExitCodes.HostUnavailable);
        }

        if (!caps.Endpoints.Contains(EndpointNames.FacesAnalyse))
        {
            throw new RunAbortedException(
                "Portal AI Host does not offer face analysis yet (\"faces.analyse\" is not listed). It needs its vision helper, ffmpeg and the face models. "
                + "Open the Host window, install the face models, wait until it says they are ready, then run the command again.",
                ExitCodes.FacesUnavailable);
        }

        if (!caps.Endpoints.Contains(EndpointNames.Uploads))
        {
            throw new RunAbortedException("Portal AI Host does not accept picture uploads (\"uploads\" is not listed).", ExitCodes.FacesUnavailable);
        }
    }
}
