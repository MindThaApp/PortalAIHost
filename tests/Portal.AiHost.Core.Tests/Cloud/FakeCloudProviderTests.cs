using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.Tests.Backends;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class FakeCloudProviderTests
{
    private static string Mp4Frames(byte[] bytes)
    {
        // The clip is a real MP4 (an ftyp box near the start).
        Assert.True(bytes.Length > 1000);
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(bytes, 4, 4));
        return "ok";
    }

    private static CloudRenderRequest Req(string prompt, int frames = 17) =>
        new(null, [], prompt, 512, 320, frames, 16, 4);

    [Fact]
    public async Task The_fake_walks_queue_progress_completed_and_returns_a_real_mp4()
    {
        if (CloudRig.FindFfmpeg() is null)
        {
            return; // no ffmpeg on this PC: the clip cannot be made
        }

        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
        Assert.Equal("cloud:fake", rig.Service.ActiveId);
        var seen = new List<string>();
        var file = await rig.Service.RunAsync(new CloudRunInput(Req("a boat"), 0, null), u => seen.Add(u.RawState), CancellationToken.None);
        Assert.Equal("IN_QUEUE", seen.First());
        Assert.Contains("IN_PROGRESS", seen);
        Assert.Equal("COMPLETED", seen.Last());
        Assert.Equal("ok", Mp4Frames(file.Bytes));
        Assert.True(rig.Spend.SpentToday() > 0); // a made-up cost, so the cost paths get exercised
        Assert.Empty(rig.Handler.Calls); // the fake never touches the network
    }

    [Theory]
    [InlineData("failed", CloudFailureReasons.ProviderFailed)]
    [InlineData("timeout", CloudFailureReasons.TimedOut)]
    [InlineData("no_output", CloudFailureReasons.ProviderFailed)]
    [InlineData("unreachable", CloudFailureReasons.ProviderFailed)]
    public async Task A_failure_can_be_injected_with_a_prompt_word(string mode, string reason)
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req($"a boat [cloud-fail:{mode}]"), 0, null), _ => { }, CancellationToken.None));
        Assert.Equal(reason, ex.Reason);
    }

    [Fact]
    public async Task A_failure_can_be_injected_for_the_next_job_only()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        rig.Service.Fake.FailNext = "failed";
        await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req("a"), 0, null), _ => { }, CancellationToken.None));
        Assert.Null(rig.Service.Fake.FailNext);
    }

    [Fact]
    public async Task A_slow_fake_job_can_be_cancelled_and_the_fake_marks_it_cancelled()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Service.RunAsync(
            new CloudRunInput(Req("a [cloud-slow]"), 0, null), u => { if (u.RawState == "IN_PROGRESS") { cts.Cancel(); } }, cts.Token));
        var st = await rig.Service.Fake.GetStatusAsync("fake-1", CancellationToken.None);
        Assert.Equal(CloudJobState.Cancelled, st.State);
    }

    [Fact]
    public void The_fake_is_off_in_the_store_build_even_when_the_variable_is_set()
    {
        using var rig = new CloudRig(personal: false, fakeEnv: true);
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, rig.Service.State().State);
        Assert.Null(rig.Service.ActiveProvider());
    }

    [Fact]
    public void The_fake_can_also_be_switched_on_in_the_settings()
    {
        using var rig = new CloudRig(key: "", enable: false, tweak: s => s.FakeEnabled = true);
        Assert.Equal("cloud:fake", rig.Service.ActiveId);
        Assert.True(rig.Service.State().Available);
        Assert.Equal(0.0005, rig.Service.Backends(true, 241, 2048)[1].PricePerGpuSecondUsd);
    }

    [Fact]
    public async Task Missing_ffmpeg_fails_with_provider_failed_and_never_leaves_an_unresolved_cancel()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        var noFfmpeg = new FakeCloudProvider(() => null,
            new FakeCloudOptions { QueueDelay = TimeSpan.Zero, RunDelay = TimeSpan.Zero, Time = rig.Time });

        var id = await noFfmpeg.SubmitAsync(Req("a boat"), CancellationToken.None);
        var direct = await Assert.ThrowsAsync<CloudProviderException>(() => noFfmpeg.GetStatusAsync(id, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, direct.Reason);
        Assert.Contains("ffmpeg", direct.Message, StringComparison.OrdinalIgnoreCase);

        var missingPath = Path.Combine(rig.Root, "missing-ffmpeg.exe");
        var badPath = new FakeCloudProvider(() => missingPath,
            new FakeCloudOptions { QueueDelay = TimeSpan.Zero, RunDelay = TimeSpan.Zero, Time = rig.Time });
        var id2 = await badPath.SubmitAsync(Req("a boat"), CancellationToken.None);
        var direct2 = await Assert.ThrowsAsync<CloudProviderException>(() => badPath.GetStatusAsync(id2, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, direct2.Reason);
        Assert.Contains("ffmpeg", direct2.Message, StringComparison.OrdinalIgnoreCase);

        // Through CloudRenderService: failure cancels the fake job cleanly and counts toward ProviderFailing after 3 failures.
        var service = new CloudRenderService(rig.Store, rig.Spend, new BackendStore(rig.Root, new XorKeyProtector()), rig.Http, () => null,
            new CloudRenderOptions
            {
                Budget = rig.Budget,
                PersonalBuild = () => true,
                FakeFromEnvironment = () => true,
                PollInterval = TimeSpan.FromSeconds(1),
                Time = rig.Time,
                Fake = new FakeCloudOptions { QueueDelay = TimeSpan.FromSeconds(1), RunDelay = TimeSpan.FromSeconds(1), Time = rig.Time },
            });

        for (var i = 0; i < CloudBackendStateModel.FailingAfter; i++)
        {
            var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
                service.RunAsync(new CloudRunInput(Req("a boat"), 0, null), _ => { }, CancellationToken.None));
            Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
            Assert.Contains("ffmpeg", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(rig.Spend.UnresolvedCancels());
        Assert.Equal(CloudBackendState.ProviderFailing, service.State().State);
    }

    [Fact]
    public async Task Unknown_job_id_fails_status_and_ignores_cancel()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.Fake.GetStatusAsync("fake-999", CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, ex.Reason);
        Assert.False(ex.NotAccepted);
        Assert.Contains("does not know that job", ex.Message);

        await rig.Service.Fake.CancelAsync("fake-999", CancellationToken.None);
    }

    [Fact]
    public async Task Unreachable_sets_not_accepted_and_does_not_increment_submitted_or_hold_cancels()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);

        rig.Service.Fake.FailNext = "unreachable";
        var direct = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.Fake.SubmitAsync(Req("a boat"), CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, direct.Reason);
        Assert.True(direct.NotAccepted);
        Assert.Null(rig.Service.Fake.FailNext);
        Assert.Equal(0, rig.Service.Fake.Submitted);

        var serviceEx = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req("a boat [cloud-fail:unreachable]"), 0, null), _ => { }, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, serviceEx.Reason);
        Assert.Empty(rig.Spend.UnresolvedCancels());
        Assert.Equal(CloudBackendState.Ready, rig.Service.State().State);
    }

    [Theory]
    [InlineData("failed", CloudJobState.Failed, "FAILED", "The test provider was told to fail.")]
    [InlineData("timeout", CloudJobState.TimedOut, "TIMED_OUT", null)]
    [InlineData("no_output", CloudJobState.Failed, "COMPLETED", "The provider finished but sent no video.")]
    public async Task Status_failure_modes_report_expected_state_raw_state_and_error(string mode, CloudJobState state, string rawState, string? error)
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        var fake = new FakeCloudProvider(() => null,
            new FakeCloudOptions { QueueDelay = TimeSpan.Zero, RunDelay = TimeSpan.Zero, Time = rig.Time });

        var id = await fake.SubmitAsync(Req($"a boat [cloud-fail:{mode}]"), CancellationToken.None);
        var status = await fake.GetStatusAsync(id, CancellationToken.None);

        Assert.Equal(state, status.State);
        Assert.Equal(rawState, status.RawState);
        Assert.Null(status.Output);
        Assert.Equal(error, status.Error);
    }

    [Theory]
    [InlineData("timeout", CloudFailureReasons.TimedOut)]
    [InlineData("no_output", CloudFailureReasons.ProviderFailed)]
    [InlineData("unreachable", CloudFailureReasons.ProviderFailed)]
    public async Task FailNext_injects_each_failure_mode_once_and_clears(string mode, string reason)
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        rig.Service.Fake.FailNext = mode;

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req("a boat"), 0, null), _ => { }, CancellationToken.None));

        Assert.Equal(reason, ex.Reason);
        Assert.Null(rig.Service.Fake.FailNext);
    }

    [Fact]
    public async Task Prompt_failure_tag_wins_over_FailNext_without_consuming_FailNext()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        rig.Service.Fake.FailNext = "failed";

        var first = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req("a [CLOUD-FAIL: Timeout ]"), 0, null), _ => { }, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.TimedOut, first.Reason);
        Assert.Equal("failed", rig.Service.Fake.FailNext);

        var second = await Assert.ThrowsAsync<CloudProviderException>(() =>
            rig.Service.RunAsync(new CloudRunInput(Req("plain prompt"), 0, null), _ => { }, CancellationToken.None));
        Assert.Equal(CloudFailureReasons.ProviderFailed, second.Reason);
        Assert.Null(rig.Service.Fake.FailNext);
    }

    [Theory]
    [InlineData("unclosed [cloud-fail:unreachable")]
    [InlineData("unknown [cloud-fail:unknown]")]
    public async Task Unclosed_or_unknown_failure_tags_do_not_trigger_failure_at_submit_or_queue(string prompt)
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        var fake = new FakeCloudProvider(() => null,
            new FakeCloudOptions { QueueDelay = TimeSpan.FromMinutes(1), RunDelay = TimeSpan.FromMinutes(1), Time = rig.Time });

        var id = await fake.SubmitAsync(Req(prompt), CancellationToken.None);
        var status = await fake.GetStatusAsync(id, CancellationToken.None);

        Assert.Equal(1, fake.Submitted);
        Assert.Equal(CloudJobState.Queued, status.State);
        Assert.Equal("IN_QUEUE", status.RawState);
    }

    [Fact]
    public async Task FetchOutputAsync_returns_empty_mp4_when_output_bytes_are_null()
    {
        using var rig = new CloudRig(fakeEnv: true, key: "", enable: false);
        var file = await rig.Service.Fake.FetchOutputAsync(new CloudOutput(null, null, ".mp4"), CancellationToken.None);

        Assert.Empty(file.Bytes);
        Assert.Equal(".mp4", file.Extension);
        Assert.Equal("video/mp4", file.ContentType);
    }
}
