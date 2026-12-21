using System.Net;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class RunPodServerlessProviderTests
{
    private const string Key = "rpa_SECRETKEY_abcdef";

    private static (RunPodServerlessProvider P, ScriptedRunPod H) Make(string? key = Key, string endpoint = "ep123")
    {
        var h = new ScriptedRunPod();
        return (new RunPodServerlessProvider(new HttpClient(h), () => key, endpoint, 0.0008), h);
    }

    [Fact]
    public async Task Submit_posts_the_workflow_and_the_pictures_to_the_endpoint_with_a_bearer_key()
    {
        var (p, h) = Make();
        var req = CloudRig.Request() with { Images = [new CloudInputImage("start.png", [1, 2, 3])] };
        var id = await p.SubmitAsync(req, CancellationToken.None);
        Assert.Equal("job-1", id);
        var call = Assert.Single(h.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("/v2/ep123/run", call.Path);
        Assert.Equal("Bearer " + Key, call.Auth);
        using var doc = JsonDocument.Parse(call.Body);
        var input = doc.RootElement.GetProperty("input");
        Assert.Equal("KSampler", input.GetProperty("workflow").GetProperty("1").GetProperty("class_type").GetString());
        var image = input.GetProperty("images")[0];
        Assert.Equal("start.png", image.GetProperty("name").GetString());
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), image.GetProperty("image").GetString());
    }

    [Theory]
    [InlineData("IN_QUEUE", CloudJobState.Queued)]
    [InlineData("IN_PROGRESS", CloudJobState.Running)]
    [InlineData("FAILED", CloudJobState.Failed)]
    [InlineData("CANCELLED", CloudJobState.Cancelled)]
    [InlineData("TIMED_OUT", CloudJobState.TimedOut)]
    public async Task Status_maps_every_provider_state(string raw, CloudJobState expected)
    {
        var (p, h) = Make();
        h.Statuses.Enqueue(raw);
        var st = await p.GetStatusAsync("job-1", CancellationToken.None);
        Assert.Equal(expected, st.State);
        Assert.Equal(raw, st.RawState);
        Assert.Equal("/v2/ep123/status/job-1", h.Calls[0].Path);
    }

    [Fact]
    public async Task An_unknown_state_is_never_read_as_finished_or_as_success()
    {
        var (p, h) = Make();
        h.Statuses.Enqueue("EXPLODED");
        Assert.Equal(CloudJobState.Running, (await p.GetStatusAsync("job-1", CancellationToken.None)).State);
    }

    [Fact]
    public async Task Completed_with_inline_base64_video_is_read_and_typed_as_mp4()
    {
        var (p, h) = Make();
        var mp4 = new byte[64];
        Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);
        h.OutputJson = $$"""{"images":[{"filename":"clip.mp4","type":"base64","data":"{{Convert.ToBase64String(mp4)}}"}]}""";
        h.Statuses.Enqueue("COMPLETED");
        var st = await p.GetStatusAsync("job-1", CancellationToken.None);
        Assert.Equal(CloudJobState.Completed, st.State);
        Assert.Equal(1.0, st.ExecutionSeconds);
        var file = await p.FetchOutputAsync(st.Output!, CancellationToken.None);
        Assert.Equal(mp4, file.Bytes);
        Assert.Equal(".mp4", file.Extension);
        Assert.Equal("video/mp4", file.ContentType);
    }

    [Fact]
    public async Task Completed_with_a_video_and_a_picture_prefers_the_video()
    {
        var (p, h) = Make();
        var png = new byte[40];
        png[0] = 0x89;
        png[1] = (byte)'P';
        h.OutputJson = $$"""{"images":[{"filename":"a.png","data":"{{Convert.ToBase64String(png)}}"},{"filename":"b.mp4","data":"https://bucket.s3.amazonaws.com/b.mp4"}]}""";
        h.Statuses.Enqueue("COMPLETED");
        var st = await p.GetStatusAsync("job-1", CancellationToken.None);
        Assert.Equal(".mp4", st.Output!.Extension);
        Assert.Equal("https://bucket.s3.amazonaws.com/b.mp4", st.Output.Url);
    }

    [Fact]
    public async Task Completed_with_no_output_is_a_failure_with_an_honest_message()
    {
        var (p, h) = Make();
        h.OutputJson = "{}";
        h.Statuses.Enqueue("COMPLETED");
        var st = await p.GetStatusAsync("job-1", CancellationToken.None);
        Assert.Equal(CloudJobState.Failed, st.State);
        Assert.Contains("no video", st.Error);
    }

    [Fact]
    public async Task A_result_address_on_the_lan_is_never_fetched()
    {
        var (p, _) = Make();
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://192.168.1.5/x.mp4", ".mp4"), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
    }

    [Fact]
    public async Task Cancel_posts_to_the_cancel_path()
    {
        var (p, h) = Make();
        await p.CancelAsync("job-1", CancellationToken.None);
        Assert.Equal(HttpMethod.Post, h.Calls[0].Method);
        Assert.Equal("/v2/ep123/cancel/job-1", h.Calls[0].Path);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task No_key_means_no_call_at_all(string? key)
    {
        var (p, h) = Make(key);
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.NoKey, ex.Reason);
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_refused_key_is_reported_as_a_key_problem_and_never_echoed(HttpStatusCode code)
    {
        var (p, h) = Make();
        h.RunStatus = code;
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.NoKey, ex.Reason);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Fact]
    public async Task A_server_error_is_a_provider_failure_without_the_key()
    {
        var (p, h) = Make();
        h.RunStatus = HttpStatusCode.BadGateway;
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Contains("502", ex.Message);
        Assert.DoesNotContain(Key, ex.ToString());
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("a?x=1")]
    public async Task A_strange_endpoint_id_never_reaches_a_url(string endpoint)
    {
        var (p, h) = Make(endpoint: endpoint);
        await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Empty(h.Calls);
        Assert.False(RunPodServerlessProvider.IsValidEndpointId(endpoint));
    }

    [Fact]
    public async Task Fetch_output_follows_up_to_three_public_https_redirects()
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn1.example.com/hop1/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.TemporaryRedirect, "https://cdn2.example.com/hop2/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.PermanentRedirect, "/hop3/out.mp4"));

        var file = await p.FetchOutputAsync(new CloudOutput(null, "https://bucket.s3.amazonaws.com/out.mp4", ".mp4"), CancellationToken.None);

        Assert.Equal(64, file.Bytes.Length);
        Assert.Equal(4, h.RequestUris.Count);
        Assert.Equal("https://cdn2.example.com/hop3/out.mp4", h.RequestUris[3].AbsoluteUri);
    }

    [Fact]
    public async Task Fetch_output_refuses_fourth_redirect_hop_without_extra_request()
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn1.example.com/hop1/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn2.example.com/hop2/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn3.example.com/hop3/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn4.example.com/hop4/out.mp4"));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://bucket.s3.amazonaws.com/out.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Contains("too many", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, h.RequestUris.Count);
    }

    [Theory]
    [InlineData("https://127.0.0.1/x.mp4")]
    [InlineData("https://192.168.1.5/x.mp4")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://localhost/x.mp4")]
    [InlineData("https://printer.local/x.mp4")]
    [InlineData("http://bucket.s3.amazonaws.com/x.mp4")]
    [InlineData("https://bucket.s3.amazonaws.com:8443/x.mp4")]
    [InlineData("//127.0.0.1/x.mp4")]
    public async Task Fetch_output_refuses_redirect_to_private_or_non_https_target_with_zero_requests_to_it(string target)
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, target));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://bucket.s3.amazonaws.com/out.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.DoesNotContain("HTTP 302", ex.Message, StringComparison.Ordinal);
        var only = Assert.Single(h.RequestUris);
        Assert.Equal("bucket.s3.amazonaws.com", only.Host);
    }

    [Fact]
    public async Task Fetch_output_refuses_second_hop_redirect_to_lan_host_without_requesting_it()
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn1.example.com/hop1/out.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.TemporaryRedirect, "https://10.0.0.5/out.mp4"));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://bucket.s3.amazonaws.com/out.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.DoesNotContain("HTTP 307", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, h.RequestUris.Count);
        Assert.DoesNotContain(h.RequestUris, u => u.Host == "10.0.0.5");
    }

    private static HttpResponseMessage Redirect(HttpStatusCode status, string location) =>
        new(status) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };
}
