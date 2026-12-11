using Portal.AiHost.Platform.Windows.Usage;

namespace Portal.AiHost.Platform.Windows.Tests;

public class IdleTimeProviderTests
{
    [Theory]
    [InlineData(10_000u, 4_000u, 6_000u)]
    [InlineData(500u, 4_294_966_796u, 1_000u)] // the tick count wrapped since the last input
    [InlineData(7u, 7u, 0u)]
    public void IdleMilliseconds_HandlesTheTickWraparound(uint now, uint last, uint expected) =>
        Assert.Equal(expected, Win32IdleTimeProvider.IdleMilliseconds(now, last));

    [Fact]
    public void GetIdleTime_ReadsWithoutError() =>
        Assert.True(new Win32IdleTimeProvider().GetIdleTime() >= TimeSpan.Zero);
}
