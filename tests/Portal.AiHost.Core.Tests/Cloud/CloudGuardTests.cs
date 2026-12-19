using Portal.AiHost.Core.Backends.ComfyUi;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class CloudGuardTests
{
    [Fact]
    public void The_api_address_is_https_and_only_the_configured_host()
    {
        Assert.NotNull(CloudGuard.ParseApi("https://api.runpod.ai/v2/abc/run", "api.runpod.ai", out _));
        Assert.Null(CloudGuard.ParseApi("http://api.runpod.ai/v2/abc/run", "api.runpod.ai", out var e1));
        Assert.Contains("https", e1);
        Assert.Null(CloudGuard.ParseApi("https://evil.example.com/v2/abc/run", "api.runpod.ai", out _));
        Assert.Null(CloudGuard.ParseApi("https://api.runpod.ai.evil.com/", "api.runpod.ai", out _));
        Assert.Null(CloudGuard.ParseApi("https://user:pw@api.runpod.ai/", "api.runpod.ai", out _));
        Assert.Null(CloudGuard.ParseApi("https://api.runpod.ai:8443/", "api.runpod.ai", out _));
        Assert.Null(CloudGuard.ParseApi("", "api.runpod.ai", out _));
    }

    [Theory]
    [InlineData("https://bucket.s3.amazonaws.com/out.mp4")]
    [InlineData("https://203.0.113.9/out.mp4")]
    public void A_public_https_result_address_is_allowed(string url) => Assert.NotNull(CloudGuard.ParseDownload(url, out _));

    [Theory]
    [InlineData("http://bucket.s3.amazonaws.com/out.mp4")]
    [InlineData("https://127.0.0.1/out.mp4")]
    [InlineData("https://192.168.1.20/out.mp4")]
    [InlineData("https://10.0.0.5/out.mp4")]
    [InlineData("https://172.16.4.4/out.mp4")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://[::1]/out.mp4")]
    [InlineData("https://localhost/out.mp4")]
    [InlineData("https://nas/out.mp4")]
    [InlineData("https://printer.local/out.mp4")]
    public void A_result_address_that_reaches_the_lan_or_this_pc_is_refused(string url) => Assert.Null(CloudGuard.ParseDownload(url, out _));

    [Fact]
    public void The_local_guards_stay_strict_for_https_and_public_addresses()
    {
        Assert.Null(ComfyUiGuard.Parse("https://api.runpod.ai", out _));
        Assert.Null(Portal.AiHost.Core.Backends.LoopbackGuard.Parse("https://api.runpod.ai", out _));
    }
}
