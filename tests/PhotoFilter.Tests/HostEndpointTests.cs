using System.Net;
using System.Net.Sockets;
using Portal.AiHost.Contracts;

namespace PhotoFilter.Tests;

/// <summary>Which Host the tool talks to, the ping check, the approval wait and Host-side errors.</summary>
public class HostEndpointTests
{
    private const string Strict = HostConnector.StrictVariable;

    // ---- an address that was given is the only one that is tried ----------------------------------------------------------

    [Fact]
    public async Task A_dead_host_url_never_falls_back_to_the_installed_hosts_discovery_file()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var installed = new FakeHost(); // stands for the owner's real, installed Host
        using var _ = InstalledHostDiscovery(fx, installed);
        var dead = DeadUrl();

        var (code, text) = await Harness.RunAsync(CancellationToken.None, "index", "--photos", fx.Photos, "--cache", fx.Cache,
            "--host-url", dead, "--no-token-file");

        Assert.Equal(ExitCodes.RunFailed, code);
        Assert.Contains($"The Host at {dead}/ did not answer. Start the portable Host and try again.", text);
        Assert.Equal(0, installed.TotalRequests); // not even a ping
        Assert.Equal(0, installed.AuthRequests);
    }

    [Fact]
    public async Task The_client_library_tries_only_the_override_when_asked_to()
    {
        using var fx = new Fixture();
        using var installed = new FakeHost();
        using var _ = InstalledHostDiscovery(fx, installed);
        var discovery = new Portal.AiHost.Client.HostDiscoveryOptions { PackagesRoot = Path.Combine(fx.Root, "Packages"), PackageFamilyNames = ["FakePortalAIHost_x"] };
        var dead = new Uri(DeadUrl());

        // as before: a dead override falls through to the discovery file
        using (var loose = Portal.AiHost.Client.AiHostClient.Create(new Portal.AiHost.Client.AiHostClientOptions
        {
            AppId = "x.y", AppDisplayName = "x", TokenStore = new Portal.AiHost.Client.MemoryTokenStore(), DiscoveryOverride = dead, Discovery = discovery,
        }))
        {
            await loose.CheckAsync();
            Assert.Equal(new Uri(installed.Url + "/"), loose.BaseAddress);
        }

        var before = installed.TotalRequests;
        using var strict = Portal.AiHost.Client.AiHostClient.Create(new Portal.AiHost.Client.AiHostClientOptions
        {
            AppId = "x.y", AppDisplayName = "x", TokenStore = new Portal.AiHost.Client.MemoryTokenStore(), DiscoveryOverride = dead, OverrideOnly = true,
            Discovery = discovery,
        });
        var state = await strict.CheckAsync();
        var access = await strict.RequestAccessAsync(wait: false);

        Assert.Null(strict.BaseAddress);
        Assert.NotEqual(Portal.AiHost.Client.AiHostState.Ready, state);
        Assert.Equal("unavailable", access.Status);
        Assert.Equal(before, installed.TotalRequests); // nothing reached the other Host
        Assert.Equal(0, installed.AuthRequests);
    }

    [Fact]
    public async Task The_dead_url_check_covers_the_environment_variable_and_the_installed_host_stays_untouched()
    {
        using var fx = Fixture.Family();
        using var installed = new FakeHost();
        using var _ = InstalledHostDiscovery(fx, installed);
        var dead = DeadUrl();
        var old = Environment.GetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable);
        Environment.SetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable, dead);
        try
        {
            var (code, text) = await Harness.RunAsync(CancellationToken.None, "match", "--cache", fx.Cache, "--people", fx.People,
                "--out", fx.Out, "--no-token-file");

            Assert.Equal(ExitCodes.RunFailed, code);
            Assert.Contains("did not answer. Start the portable Host and try again.", text);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable, old);
        }

        Assert.Equal(0, installed.TotalRequests);
    }

    [Fact]
    public async Task Without_an_address_the_installed_host_is_found_through_its_discovery_file_and_named()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var installed = new FakeHost();
        using var _ = InstalledHostDiscovery(fx, installed);

        var (code, text) = await Harness.RunAsync(CancellationToken.None, "index", "--photos", fx.Photos, "--cache", fx.Cache,
            "--no-token-file", "--no-start");

        Assert.Equal(0, code);
        Assert.Contains($"Using the Host at {installed.Url}/ (version 9.9.9)", text);
        Assert.True(installed.TotalRequests > 0);
    }

    [Fact]
    public async Task The_first_line_says_which_host_is_used_and_the_access_question_comes_after_it()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost();

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        Assert.Equal($"Using the Host at {host.Url}/ (version 9.9.9). Approve \"Photo Filter\" in THAT Host's window.", lines[0]);
        Assert.True(text.IndexOf("will ask you to allow", StringComparison.Ordinal) > text.IndexOf("Using the Host at", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nothing_is_sent_to_something_that_is_not_a_portal_ai_host()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { PingService = "some-other-service" };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.RunFailed, code);
        Assert.Contains("did not answer", text);
        Assert.DoesNotContain("will ask you to allow", text);
        Assert.Equal(0, host.AuthRequests);
        Assert.Equal(1, host.TotalRequests); // only the ping
    }

    [Fact]
    public async Task With_the_strict_variable_set_the_tool_will_not_start_without_an_address()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var installed = new FakeHost();
        using var _ = InstalledHostDiscovery(fx, installed);
        var old = Environment.GetEnvironmentVariable(Strict);
        Environment.SetEnvironmentVariable(Strict, "1");
        try
        {
            var (code, text) = await Harness.RunAsync(CancellationToken.None, "index", "--photos", fx.Photos, "--cache", fx.Cache,
                "--no-token-file", "--no-start");

            Assert.Equal(ExitCodes.Usage, code);
            Assert.Contains("Nothing was contacted", text);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Strict, old);
        }

        Assert.Equal(0, installed.TotalRequests);
    }

    [Fact]
    public void A_host_other_than_the_one_asked_for_is_refused_before_anything_is_sent()
    {
        using var asked = new FakeHost();
        using var other = new FakeHost();
        var settings = new ConnectSettings { HostUrl = new Uri(asked.Url) };

        HostConnector.RequireChosenEndpoint(settings, new Uri(asked.Url)); // the same one is fine
        var ex = Assert.Throws<RunAbortedException>(() => HostConnector.RequireChosenEndpoint(settings, new Uri(other.Url)));

        Assert.Equal(ExitCodes.RunFailed, ex.ExitCode);
        Assert.Contains("only uses the address it was given", ex.Message);
        Assert.Equal(0, asked.TotalRequests + other.TotalRequests);
    }

    // ---- approval ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task An_access_request_that_is_already_waiting_is_explained()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { AlreadyPending = true };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.HostUnavailable, code);
        Assert.Contains("An access request from this tool is already waiting in the Host window: allow or deny it, then run again.", text);
        Assert.DoesNotContain("   at ", text);
    }

    [Fact]
    public async Task Waiting_for_the_approval_ends_after_the_approval_wait()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { PendingPolls = int.MaxValue };

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache, "--approval-wait", "1");

        Assert.Equal(ExitCodes.HostUnavailable, code);
        Assert.Contains("not answered within 1 seconds", text);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_host_error_while_asking_for_access_is_a_message_not_a_stack_trace()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { AuthFails = true };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.HostUnavailable, code);
        Assert.DoesNotContain("   at ", text);
        Assert.DoesNotContain("Exception", text);
        Assert.Contains("Portal AI Host", text);
    }

    [Fact]
    public void Access_errors_of_the_host_are_mapped_to_plain_messages()
    {
        var pending = HostConnector.MapAccessError(new Portal.AiHost.Client.AiHostException(ErrorCodes.RateLimited, "An access request for this app is already waiting for the user.", 429));
        var many = HostConnector.MapAccessError(new Portal.AiHost.Client.AiHostException(ErrorCodes.RateLimited, "Too many requests are waiting.", 429));
        var gone = HostConnector.MapAccessError(new Portal.AiHost.Client.AiHostUnavailableException("down"));
        var other = HostConnector.MapAccessError(new Portal.AiHost.Client.AiHostException(ErrorCodes.InternalError, "boom", 500));

        Assert.Contains("already waiting in the Host window", pending.Message);
        Assert.Contains("too many access questions", many.Message);
        Assert.Contains("stopped answering", gone.Message);
        Assert.Contains(ErrorCodes.InternalError, other.Message);
        Assert.All(new[] { pending, many, gone, other }, e => Assert.Equal(ExitCodes.HostUnavailable, e.ExitCode));
    }

    // ---- command line -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Status_and_cluster_do_not_list_or_accept_host_options()
    {
        var host = Cli.Usage[Cli.Usage.IndexOf("photofilter status", StringComparison.Ordinal)..];
        Assert.DoesNotContain("--host-url", host[..host.IndexOf("Host options", StringComparison.Ordinal)]);
        Assert.Contains("Host options (index and match only", Cli.Usage);

        using var fx = new Fixture();
        Directory.CreateDirectory(fx.Cache);
        var (code, text) = await Harness.RunAsync(CancellationToken.None, "status", "--cache", fx.Cache, "--host-url", "http://127.0.0.1:1");
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("Unknown option --host-url", text);
    }

    // ---- copy name collision ----------------------------------------------------------------------------------------

    [Fact]
    public void A_same_named_photo_of_the_same_size_and_nearly_the_same_time_but_other_content_gets_name_2()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;", size: 3_000);
        var folder = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "pic.jpg");
        File.WriteAllBytes(existing, FakeHost.MakePicture("PF:Dad;", "another photo", 3_000));
        File.SetLastWriteTimeUtc(existing, File.GetLastWriteTimeUtc(source).AddSeconds(1.5)); // within the 2 s tolerance

        var result = Copier.CopyUnique(source, folder, fx.Out);

        Assert.Equal(CopyStatus.Copied, result.Status);
        Assert.Equal(Path.Combine(folder, "pic (2).jpg"), result.Destination);
        Assert.NotEqual(File.ReadAllBytes(source), File.ReadAllBytes(existing)); // the other photo is untouched
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    /// <summary>Makes the installed Host's discovery file (in a fake Packages folder) point at <paramref name="installed"/>.</summary>
    private static IDisposable InstalledHostDiscovery(Fixture fx, FakeHost installed)
    {
        var root = Path.Combine(fx.Root, "Packages");
        var folder = Path.Combine(root, "FakePortalAIHost_x", "LocalState", "discovery");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "host.json"),
            AiHostJson.Serialize(new DiscoveryFile { BaseUrl = installed.Url + "/", InstanceId = "fake-1", HostVersion = "9.9.9" }, AiHostJsonContext.Default.DiscoveryFile));
        HostConnector.PackagesRootOverride = root;
        return new Reset(() => HostConnector.PackagesRootOverride = null);
    }

    private static string DeadUrl()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return $"http://127.0.0.1:{port}";
    }

    private sealed class Reset(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
