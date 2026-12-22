using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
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
        Assert.SkipWhen(CloudRig.FindFfmpeg() is null, "ffmpeg is not installed on this PC."); // no ffmpeg on this PC: the clip cannot be made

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
}
