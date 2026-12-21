using System.Net;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class ReplicateProviderTests
{
    private const string DummyKey = "r8_DUMMY_TEST_KEY_1234";
    private const string DefaultVersion = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static (ReplicateProvider Provider, ScriptedReplicate Handler) Make(
        string? key = DummyKey,
        string modelOrVersion = DefaultVersion,
        double? pricePerGpuSecondUsd = null,
        string? apiAddress = null)
    {
        var handler = new ScriptedReplicate();
        var provider = new ReplicateProvider(new HttpClient(handler), () => key, modelOrVersion, pricePerGpuSecondUsd, apiAddress);
        return (provider, handler);
    }

    [Fact]
    public async Task Submit_with_version_sends_bearer_header_and_returns_prediction_id()
    {
        var (p, h) = Make();
        var req = CloudRig.Request("a neon lighthouse") with
        {
            Images = [new CloudInputImage("start.png", [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2])],
        };

        var id = await p.SubmitAsync(req, CancellationToken.None);

        Assert.Equal("pred-1", id);
        Assert.Equal(CloudBackendIds.Replicate, p.Id);
        var call = Assert.Single(h.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("/v1/predictions", call.Path);
        Assert.Equal("Bearer " + DummyKey, call.Auth);

        using var doc = JsonDocument.Parse(call.Body);
        Assert.Equal(DefaultVersion, doc.RootElement.GetProperty("version").GetString());
        var input = doc.RootElement.GetProperty("input");
        Assert.Equal("a neon lighthouse", input.GetProperty("prompt").GetString());
        Assert.Equal(512, input.GetProperty("width").GetInt32());
        Assert.Equal(320, input.GetProperty("height").GetInt32());
        Assert.Equal(33, input.GetProperty("num_frames").GetInt32());
        Assert.Equal(16, input.GetProperty("fps").GetInt32());
        Assert.Equal(8, input.GetProperty("num_inference_steps").GetInt32());
        Assert.StartsWith("data:image/png;base64,", input.GetProperty("image").GetString());
    }

    [Fact]
    public async Task Submit_with_owner_model_posts_to_models_predictions_endpoint()
    {
        var (p, h) = Make(modelOrVersion: "wan-video/wan-2.2");

        var id = await p.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        Assert.Equal("pred-1", id);
        var call = Assert.Single(h.Calls);
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal("/v1/models/wan-video/wan-2.2/predictions", call.Path);
        Assert.Equal("Bearer " + DummyKey, call.Auth);
        using var doc = JsonDocument.Parse(call.Body);
        Assert.False(doc.RootElement.TryGetProperty("version", out _));
    }

    [Theory]
    [InlineData("starting", CloudJobState.Queued)]
    [InlineData("processing", CloudJobState.Running)]
    [InlineData("succeeded", CloudJobState.Completed)]
    [InlineData("failed", CloudJobState.Failed)]
    [InlineData("canceled", CloudJobState.Cancelled)]
    public async Task Status_maps_every_replicate_state(string raw, CloudJobState expected)
    {
        var (p, h) = Make();
        h.Statuses.Enqueue(raw);
        if (raw == "succeeded")
        {
            h.OutputJson = "\"https://replicate.delivery/pbxt/abc/clip.mp4\"";
        }

        var st = await p.GetStatusAsync("pred-1", CancellationToken.None);

        Assert.Equal(expected, st.State);
        Assert.Equal(raw, st.RawState);
        Assert.Equal("/v1/predictions/pred-1", h.Calls[0].Path);
        Assert.Equal("Bearer " + DummyKey, h.Calls[0].Auth);
    }

    [Fact]
    public async Task Unknown_status_is_never_treated_as_finished()
    {
        var (p, h) = Make();
        h.Statuses.Enqueue("warming_up");

        var st = await p.GetStatusAsync("pred-1", CancellationToken.None);

        Assert.Equal(CloudJobState.Running, st.State);
    }

    [Fact]
    public async Task Succeeded_without_output_is_reported_as_failed()
    {
        var (p, h) = Make();
        h.Statuses.Enqueue("succeeded");
        h.OutputJson = "null";

        var st = await p.GetStatusAsync("pred-1", CancellationToken.None);

        Assert.Equal(CloudJobState.Failed, st.State);
        Assert.Contains("no video", st.Error);
    }

    [Fact]
    public void Price_is_null_when_unknown_and_never_guessed()
    {
        var (unknownPrice, _) = Make();
        Assert.Null(unknownPrice.PricePerGpuSecondUsd);

        var (nanPrice, _) = Make(pricePerGpuSecondUsd: double.NaN);
        Assert.Null(nanPrice.PricePerGpuSecondUsd);

        var (negativePrice, _) = Make(pricePerGpuSecondUsd: -0.01);
        Assert.Null(negativePrice.PricePerGpuSecondUsd);

        var (knownPrice, _) = Make(pricePerGpuSecondUsd: 0.0012);
        Assert.Equal(0.0012, knownPrice.PricePerGpuSecondUsd);
    }

    [Fact]
    public async Task Execution_seconds_comes_from_predict_time_and_is_null_when_absent()
    {
        var (p, h) = Make();
        h.Statuses.Enqueue("processing");
        var missing = await p.GetStatusAsync("pred-1", CancellationToken.None);
        Assert.Null(missing.ExecutionSeconds);

        h.PredictTimeSeconds = 4.25;
        h.OutputJson = "\"https://replicate.delivery/pbxt/abc/out.mp4\"";
        h.Statuses.Enqueue("succeeded");
        var present = await p.GetStatusAsync("pred-1", CancellationToken.None);
        Assert.Equal(4.25, present.ExecutionSeconds);
    }

    [Fact]
    public async Task Cancel_posts_to_cancel_endpoint_and_failing_cancel_throws()
    {
        var (p, h) = Make();
        await p.CancelAsync("pred-1", CancellationToken.None);
        Assert.Equal(HttpMethod.Post, h.Calls[0].Method);
        Assert.Equal("/v1/predictions/pred-1/cancel", h.Calls[0].Path);

        h.CancelStatus = HttpStatusCode.InternalServerError;
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.CancelAsync("pred-1", CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.DoesNotContain(DummyKey, ex.ToString());
    }

    [Theory]
    [InlineData("http://api.replicate.com")]
    [InlineData("https://evil.example.com")]
    [InlineData("https://api.replicate.com.evil.com")]
    [InlineData("https://user:pass@api.replicate.com")]
    [InlineData("https://api.replicate.com:8443")]
    [InlineData("https://api.replicate.com/v1")]
    [InlineData("")]
    public async Task Non_https_or_non_allowlisted_api_address_is_refused_without_http_calls(string address)
    {
        var (p, h) = Make(apiAddress: address);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.True(ex.NotAccepted);
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("a/b/c")]
    [InlineData("a b")]
    [InlineData("a?x=1")]
    [InlineData("")]
    public async Task Invalid_model_or_version_never_reaches_http(string modelOrVersion)
    {
        var (p, h) = Make(modelOrVersion: modelOrVersion);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.NoEndpoint, ex.Reason);
        Assert.True(ex.NotAccepted);
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Missing_key_makes_no_call(string? key)
    {
        var (p, h) = Make(key: key);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.NoKey, ex.Reason);
        Assert.True(ex.NotAccepted);
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Key_never_appears_in_any_exception_text(HttpStatusCode status)
    {
        var (p, h) = Make();
        h.CreateStatus = status;
        h.GetStatus = status;
        h.CancelStatus = status;

        var submitEx = await Assert.ThrowsAsync<CloudProviderException>(() => p.SubmitAsync(CloudRig.Request(), CancellationToken.None));
        Assert.DoesNotContain(DummyKey, submitEx.ToString());

        var getEx = await Assert.ThrowsAsync<CloudProviderException>(() => p.GetStatusAsync("pred-1", CancellationToken.None));
        Assert.DoesNotContain(DummyKey, getEx.ToString());

        var cancelEx = await Assert.ThrowsAsync<CloudProviderException>(() => p.CancelAsync("pred-1", CancellationToken.None));
        Assert.DoesNotContain(DummyKey, cancelEx.ToString());
    }

    [Fact]
    public async Task Fetch_output_downloads_valid_video_from_replicate_delivery()
    {
        var (p, h) = Make();
        var mp4 = new byte[64];
        Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);
        h.DownloadBytes = mp4;
        h.OutputJson = "[\"https://pbxt.replicate.delivery/abc/clip.mp4\"]";
        h.Statuses.Enqueue("succeeded");

        var st = await p.GetStatusAsync("pred-1", CancellationToken.None);
        var file = await p.FetchOutputAsync(st.Output!, CancellationToken.None);

        Assert.Equal(mp4, file.Bytes);
        Assert.Equal(".mp4", file.Extension);
        Assert.Equal("video/mp4", file.ContentType);
    }

    [Theory]
    [InlineData("https://evil.example.com/clip.mp4")]
    [InlineData("https://bucket.s3.amazonaws.com/clip.mp4")]
    [InlineData("https://replicate.delivery.evil.com/clip.mp4")]
    [InlineData("http://replicate.delivery/clip.mp4")]
    [InlineData("https://192.168.1.5/clip.mp4")]
    [InlineData("https://127.0.0.1/clip.mp4")]
    public async Task Fetch_output_refuses_host_outside_allowlist(string url)
    {
        var (p, h) = Make();

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, url, ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Empty(h.Calls);
    }

    [Theory]
    [InlineData("text/html", "<html>not a video</html>")]
    [InlineData("application/json", "{\"error\":\"oops\"}")]
    [InlineData("video/mp4", "not really mp4 bytes at all")]
    public async Task Fetch_output_refuses_non_video_body(string contentType, string bodyText)
    {
        var (p, h) = Make();
        h.DownloadContentType = contentType;
        h.DownloadBytes = Encoding.UTF8.GetBytes(bodyText);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/clip.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
    }

    [Fact]
    public async Task Fetch_output_refuses_png_image_body_even_with_octet_stream_header()
    {
        var (p, h) = Make();
        h.DownloadContentType = "application/octet-stream";
        h.DownloadBytes = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0, 0, 0, 0, 0];

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/out.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
    }

    [Fact]
    public async Task Fetch_output_accepts_webm_and_refuses_inline_non_video_bytes()
    {
        var (p, h) = Make();
        var webm = new byte[] { 0x1A, 0x45, 0xDF, 0xA3, 0x01, 0x02, 0x03, 0x04 };
        h.DownloadBytes = webm;
        h.DownloadContentType = "application/octet-stream";

        var file = await p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/out.webm", ".webm"), CancellationToken.None);
        Assert.Equal(".webm", file.Extension);
        Assert.Equal("video/webm", file.ContentType);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(Encoding.UTF8.GetBytes("not a video"), null, ".mp4"), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
    }

    [Fact]
    public async Task Submit_with_owner_model_colon_version_sends_version_to_predictions_endpoint()
    {
        var (p, h) = Make(modelOrVersion: $"wan-video/wan-2.2:{DefaultVersion}");

        var id = await p.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        Assert.Equal("pred-1", id);
        var call = Assert.Single(h.Calls);
        Assert.Equal("/v1/predictions", call.Path);
        using var doc = JsonDocument.Parse(call.Body);
        Assert.Equal(DefaultVersion, doc.RootElement.GetProperty("version").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Cancel_already_finished_prediction_4xx_throws_provider_failed_without_crash(HttpStatusCode status)
    {
        var (p, h) = Make();
        h.CancelStatus = status;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => p.CancelAsync("pred-1", CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.True(ex.NotAccepted);
        Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message);
        Assert.DoesNotContain(DummyKey, ex.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Body_read_timeout_throws_cloud_provider_exception_did_not_answer(bool bareOperationCanceled)
    {
        var handler = new SlowBodyHandler(bareOperationCanceled);
        var provider = new ReplicateProvider(
            new HttpClient(handler),
            () => DummyKey,
            DefaultVersion,
            requestTimeout: TimeSpan.FromMilliseconds(30));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            provider.SubmitAsync(CloudRig.Request(), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Contains("did not answer", ex.Message);
        Assert.False(ex.NotAccepted);
        Assert.DoesNotContain(DummyKey, ex.ToString());
    }

    [Fact]
    public async Task Body_read_caller_cancellation_still_propagates_operation_canceled()
    {
        var handler = new SlowBodyHandler(bareOperationCanceled: true);
        var provider = new ReplicateProvider(
            new HttpClient(handler),
            () => DummyKey,
            DefaultVersion,
            requestTimeout: TimeSpan.FromSeconds(10));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            provider.SubmitAsync(CloudRig.Request(), cts.Token));
    }

    [Fact]
    public async Task Fetch_output_follows_up_to_three_allowed_redirects()
    {
        var (p, h) = Make();
        var mp4 = new byte[64];
        Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);
        h.DownloadBytes = mp4;
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://pbxt.replicate.delivery/hop1/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.TemporaryRedirect, "https://cdn.replicate.delivery/hop2/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.PermanentRedirect, "/hop3/clip.mp4"));

        var file = await p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/clip.mp4", ".mp4"), CancellationToken.None);

        Assert.Equal(mp4, file.Bytes);
        Assert.Equal(4, h.RequestUris.Count);
        Assert.Equal("https://cdn.replicate.delivery/hop3/clip.mp4", h.RequestUris[3].AbsoluteUri);
    }

    [Fact]
    public async Task Fetch_output_refuses_fourth_redirect_hop_without_extra_request()
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://pbxt.replicate.delivery/hop1/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://cdn.replicate.delivery/hop2/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://api.replicate.com/v1/files/hop3/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://replicate.delivery/hop4/clip.mp4"));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/clip.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.Contains("too many", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, h.RequestUris.Count);
    }

    [Theory]
    [InlineData("https://evil.example.com/clip.mp4")]
    [InlineData("https://bucket.s3.amazonaws.com/clip.mp4")]
    [InlineData("https://replicate.delivery.evil.com/clip.mp4")]
    [InlineData("https://127.0.0.1/clip.mp4")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("http://replicate.delivery/clip.mp4")]
    [InlineData("https://replicate.delivery:8443/clip.mp4")]
    [InlineData("//evil.example.com/clip.mp4")]
    public async Task Fetch_output_refuses_redirect_to_disallowed_target_with_zero_requests_to_it(string target)
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, target));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/clip.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.DoesNotContain("HTTP 302", ex.Message, StringComparison.Ordinal);
        var only = Assert.Single(h.RequestUris);
        Assert.Equal("replicate.delivery", only.Host);
    }

    [Fact]
    public async Task Fetch_output_refuses_second_hop_redirect_to_disallowed_host_without_requesting_it()
    {
        var (p, h) = Make();
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.Found, "https://pbxt.replicate.delivery/hop1/clip.mp4"));
        h.DownloadResponses.Enqueue(Redirect(HttpStatusCode.TemporaryRedirect, "https://evil.example.com/clip.mp4"));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            p.FetchOutputAsync(new CloudOutput(null, "https://replicate.delivery/pbxt/abc/clip.mp4", ".mp4"), CancellationToken.None));

        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.DoesNotContain("HTTP 307", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, h.RequestUris.Count);
        Assert.DoesNotContain(h.RequestUris, u => u.Host.Equals("evil.example.com", StringComparison.OrdinalIgnoreCase));
    }

    private static HttpResponseMessage Redirect(HttpStatusCode status, string location) =>
        new(status) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    [Theory]
    [InlineData("wavespeedai/wan-2.1-t2v-480p", "num_frames", "frames_per_second", "sample_steps")]
    [InlineData("wavespeedai/wan-2.1-i2v-480p", "num_frames", "frames_per_second", "sample_steps")]
    [InlineData("wan-video/wan-2.2-5b-fast", "num_frames", "frames_per_second", "num_inference_steps")]
    [InlineData("wan-video/wan-2.2-t2v-fast", "num_frames", "frames_per_second", "num_inference_steps")]
    [InlineData("wan-video/wan-2.2-i2v-fast", "num_frames", "frames_per_second", "num_inference_steps")]
    [InlineData("lightricks/ltx-video", "length", "fps", "steps")]
    [InlineData("cuuupid/cogvideox-5b", "num_frames", "fps", "steps")]
    public async Task Submit_maps_input_field_names_per_model_slug(
        string modelSlug,
        string expectedFramesKey,
        string expectedFpsKey,
        string expectedStepsKey)
    {
        var (p, h) = Make(modelOrVersion: modelSlug);

        await p.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        var call = Assert.Single(h.Calls);
        Assert.Equal($"/v1/models/{modelSlug}/predictions", call.Path);
        using var doc = JsonDocument.Parse(call.Body);
        var input = doc.RootElement.GetProperty("input");

        Assert.Equal(33, input.GetProperty(expectedFramesKey).GetInt32());
        Assert.Equal(16, input.GetProperty(expectedFpsKey).GetInt32());
        Assert.Equal(8, input.GetProperty(expectedStepsKey).GetInt32());

        if (expectedFramesKey != "num_frames")
        {
            Assert.False(input.TryGetProperty("num_frames", out _));
        }

        if (expectedFpsKey != "fps")
        {
            Assert.False(input.TryGetProperty("fps", out _));
        }

        if (expectedStepsKey != "num_inference_steps")
        {
            Assert.False(input.TryGetProperty("num_inference_steps", out _));
        }
    }

    [Fact]
    public async Task Unknown_model_slug_uses_default_input_field_names()
    {
        var (p, h) = Make(modelOrVersion: "example/custom-video-model");

        await p.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        var call = Assert.Single(h.Calls);
        Assert.Equal("/v1/models/example/custom-video-model/predictions", call.Path);
        using var doc = JsonDocument.Parse(call.Body);
        var input = doc.RootElement.GetProperty("input");
        Assert.Equal(33, input.GetProperty("num_frames").GetInt32());
        Assert.Equal(16, input.GetProperty("fps").GetInt32());
        Assert.Equal(8, input.GetProperty("num_inference_steps").GetInt32());
    }

    [Fact]
    public async Task Model_slug_mapping_is_case_insensitive_and_applies_with_version_suffix()
    {
        var (modelProvider, modelHandler) = Make(modelOrVersion: "Lightricks/LTX-Video");
        await modelProvider.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        var modelCall = Assert.Single(modelHandler.Calls);
        Assert.Equal("/v1/models/Lightricks/LTX-Video/predictions", modelCall.Path);
        using (var doc = JsonDocument.Parse(modelCall.Body))
        {
            var input = doc.RootElement.GetProperty("input");
            Assert.Equal(33, input.GetProperty("length").GetInt32());
            Assert.Equal(16, input.GetProperty("fps").GetInt32());
            Assert.Equal(8, input.GetProperty("steps").GetInt32());
        }

        var (versionProvider, versionHandler) = Make(modelOrVersion: $"lightricks/ltx-video:{DefaultVersion}");
        await versionProvider.SubmitAsync(CloudRig.Request(), CancellationToken.None);

        var versionCall = Assert.Single(versionHandler.Calls);
        Assert.Equal("/v1/predictions", versionCall.Path);
        using (var doc = JsonDocument.Parse(versionCall.Body))
        {
            Assert.Equal(DefaultVersion, doc.RootElement.GetProperty("version").GetString());
            var input = doc.RootElement.GetProperty("input");
            Assert.Equal(33, input.GetProperty("length").GetInt32());
            Assert.Equal(16, input.GetProperty("fps").GetInt32());
            Assert.Equal(8, input.GetProperty("steps").GetInt32());
        }
    }

    private sealed class SlowBodyHandler(bool bareOperationCanceled) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new SlowBodyContent(bareOperationCanceled),
            });
    }

    private sealed class SlowBodyContent(bool bareOperationCanceled) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            await Task.Delay(Timeout.InfiniteTimeSpan);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            if (bareOperationCanceled)
            {
                var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using var reg = cancellationToken.Register(() => tcs.TrySetException(new OperationCanceledException(cancellationToken)));
                await tcs.Task;
                return;
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
