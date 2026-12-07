using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Remote;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class GpuBusyDeciderAndTokenCryptoTests
{
    private sealed class StubBusyDetector(bool busy) : IBusyDetector
    {
        public bool IsBusy() => busy;
    }

    // --- GpuBusyDecider ---

    [Fact]
    public void Update_NoDataMarker_LeavesStateUnchanged()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var decider = new GpuBusyDecider(new GpuBusyOptions(), _ => false, () => now);
        Assert.False(decider.Update(GpuSamples.NoData));
        Assert.False(decider.Busy);
    }

    [Fact]
    public void Update_NullSamples_CountsAsQuiet()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var decider = new GpuBusyDecider(new GpuBusyOptions(), _ => false, () => now);
        for (var i = 0; i < 5; i++)
        {
            Assert.False(decider.Update(null));
            now = now.AddSeconds(3);
        }
    }

    [Fact]
    public void Update_OwnProcessAboveThreshold_NeverMarksBusy()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var decider = new GpuBusyDecider(new GpuBusyOptions(), pid => pid == 42, () => now);
        for (var i = 0; i < 6; i++)
        {
            Assert.False(decider.Update([new GpuProcessLoad(42, 95)]));
            now = now.AddSeconds(3);
        }
    }

    [Fact]
    public void Update_ForeignProcessSustainedAboveThreshold_MarksBusy()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var opts = new GpuBusyOptions
        {
            ThresholdPercent = 40,
            SustainedFor = TimeSpan.FromSeconds(10),
            CoolDown = TimeSpan.FromSeconds(30),
            MinAboveFraction = 0.7,
            MinSamples = 3,
        };
        var decider = new GpuBusyDecider(opts, _ => false, () => now);

        Assert.False(decider.Update([new GpuProcessLoad(100, 60)]));
        now = now.AddSeconds(4);
        Assert.False(decider.Update([new GpuProcessLoad(100, 65)]));
        now = now.AddSeconds(5);
        Assert.True(decider.Update([new GpuProcessLoad(100, 70)]));
        Assert.True(decider.Busy);
    }

    [Fact]
    public void Update_BelowThreshold_NeverMarksBusy()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var decider = new GpuBusyDecider(new GpuBusyOptions { ThresholdPercent = 50 }, _ => false, () => now);
        for (var i = 0; i < 6; i++)
        {
            Assert.False(decider.Update([new GpuProcessLoad(100, 49.9)]));
            now = now.AddSeconds(3);
        }
    }

    [Fact]
    public void Update_StaysBusyUntilCoolDownElapses()
    {
        var now = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
        var opts = new GpuBusyOptions
        {
            ThresholdPercent = 40,
            SustainedFor = TimeSpan.FromSeconds(10),
            CoolDown = TimeSpan.FromSeconds(20),
            MinSamples = 3,
        };
        var decider = new GpuBusyDecider(opts, _ => false, () => now);

        decider.Update([new GpuProcessLoad(100, 80)]);
        now = now.AddSeconds(4);
        decider.Update([new GpuProcessLoad(100, 80)]);
        now = now.AddSeconds(5);
        Assert.True(decider.Update([new GpuProcessLoad(100, 80)]));

        now = now.AddSeconds(19);
        Assert.True(decider.Update([]));

        now = now.AddSeconds(1);
        Assert.False(decider.Update([]));
    }

    [Fact]
    public void CompositeBusyDetector_EmptyDetectors_ReturnsFalse()
    {
        Assert.False(new CompositeBusyDetector().IsBusy());
    }

    [Fact]
    public void CompositeBusyDetector_AnyBusy_ReturnsTrue()
    {
        var composite = new CompositeBusyDetector(new StubBusyDetector(false), new StubBusyDetector(true));
        Assert.True(composite.IsBusy());
    }

    [Fact]
    public void CompositeBusyDetector_AllQuiet_ReturnsFalse()
    {
        var composite = new CompositeBusyDetector(new StubBusyDetector(false), new StubBusyDetector(false));
        Assert.False(composite.IsBusy());
    }

    // --- TokenFormat ---

    [Fact]
    public void NewToken_ProducesWellFormedUniqueTokens()
    {
        var t1 = TokenFormat.NewToken();
        var t2 = TokenFormat.NewToken();
        Assert.True(TokenFormat.IsWellFormed(t1));
        Assert.True(TokenFormat.IsWellFormed(t2));
        Assert.NotEqual(t1, t2);
        Assert.Equal(TokenFormat.TotalLength, t1.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pah_short")]
    [InlineData("wrong_prefix_12345678901234567890123456789012345")]
    public void IsWellFormed_InvalidTokens_ReturnFalse(string? token)
    {
        Assert.False(TokenFormat.IsWellFormed(token));
    }

    [Fact]
    public void IsWellFormed_IllegalCharacterInPayload_ReturnsFalse()
    {
        var valid = TokenFormat.NewToken();
        var bad = valid[..^1] + "+";
        Assert.False(TokenFormat.IsWellFormed(bad));
    }

    [Fact]
    public void NewId_HasExpectedPrefixAndHexLength()
    {
        var id = TokenFormat.NewId("tk_", 8);
        Assert.StartsWith("tk_", id);
        Assert.Equal(3 + 16, id.Length);
    }

    // --- TokenHasher ---

    [Fact]
    public void TokenHasher_ShortKey_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new TokenHasher(new byte[16]));
    }

    [Fact]
    public void TokenHasher_SameTokenAndKey_ProducesIdentical32ByteDigest()
    {
        var key = Enumerable.Range(0, TokenHasher.KeyBytes).Select(i => (byte)i).ToArray();
        using var hasher = new TokenHasher(key);
        var d1 = hasher.Hash("pah_example");
        var d2 = hasher.Hash("pah_example");
        Assert.Equal(32, d1.Length);
        Assert.True(TokenHasher.DigestEquals(d1, d2));
    }

    [Fact]
    public void TokenHasher_DifferentTokens_ProduceDifferentDigests()
    {
        var key = Enumerable.Range(0, TokenHasher.KeyBytes).Select(i => (byte)i).ToArray();
        using var hasher = new TokenHasher(key);
        var d1 = hasher.Hash("pah_one");
        var d2 = hasher.Hash("pah_two");
        Assert.False(TokenHasher.DigestEquals(d1, d2));
    }

    [Fact]
    public void TokenHasher_AfterDispose_ThrowsObjectDisposedException()
    {
        var key = new byte[TokenHasher.KeyBytes];
        var hasher = new TokenHasher(key);
        hasher.Dispose();
        Assert.Throws<ObjectDisposedException>(() => hasher.Hash("pah_after"));
    }

    [Fact]
    public void TokenHasher_DoubleDispose_DoesNotThrow()
    {
        var hasher = new TokenHasher(new byte[TokenHasher.KeyBytes]);
        hasher.Dispose();
        hasher.Dispose();
    }
}
