using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Generation;

/// <summary>The "pause video jobs while gaming" decision: hysteresis (5 s to pause, 10 s to resume) and the off switch.</summary>
public sealed class GamingPauseTests
{
    private sealed class Rig
    {
        public bool Enabled = true;
        public bool Game;
        public int Reads;
        public int Changes;
        public ManualTimeProvider Clock { get; } = new();
        public GamingPause Pause { get; }

        public Rig()
        {
            Pause = new GamingPause(() => Enabled, () => { Reads++; return Game; }, Clock);
            Pause.Changed += () => Changes++;
        }

        public void Tick(double seconds)
        {
            Clock.Advance(TimeSpan.FromSeconds(seconds));
            Pause.Poll();
        }
    }

    [Fact]
    public void DefaultOffMeansNothingHappensAndTheDetectorIsNotRead()
    {
        var rig = new Rig { Enabled = false, Game = true };
        for (var i = 0; i < 30; i++)
        {
            rig.Tick(1);
        }

        Assert.False(rig.Pause.IsPaused);
        Assert.Equal(0, rig.Reads);
        Assert.Equal(0, rig.Changes);
        Assert.True(rig.Pause.WaitUntilClearAsync(CancellationToken.None).IsCompletedSuccessfully);
    }

    [Fact]
    public void ThePauseStartsAfterFiveSecondsOfGame()
    {
        var rig = new Rig { Game = true };
        rig.Tick(0);
        rig.Tick(4);
        Assert.False(rig.Pause.IsPaused);
        rig.Tick(1);
        Assert.True(rig.Pause.IsPaused);
        Assert.Equal(1, rig.Changes);
        Assert.False(rig.Pause.WaitUntilClearAsync(CancellationToken.None).IsCompleted);
    }

    [Fact]
    public void ThePauseEndsAfterTenSecondsWithoutAGame()
    {
        var rig = new Rig { Game = true };
        rig.Tick(0);
        rig.Tick(5);
        Assert.True(rig.Pause.IsPaused);
        var waiting = rig.Pause.WaitUntilClearAsync(CancellationToken.None);

        rig.Game = false;
        rig.Tick(0);
        rig.Tick(9);
        Assert.True(rig.Pause.IsPaused);
        Assert.False(waiting.IsCompleted);
        rig.Tick(1);
        Assert.False(rig.Pause.IsPaused);
        Assert.True(waiting.IsCompletedSuccessfully);
        Assert.Equal(2, rig.Changes);
    }

    [Fact]
    public void AShortBlipNeverPausesAndAShortGapNeverResumes()
    {
        var rig = new Rig { Game = true };
        rig.Tick(0);
        rig.Tick(3);
        rig.Game = false; // alt-tab back out before 5 s
        rig.Tick(1);
        rig.Game = true;
        rig.Tick(0);
        rig.Tick(4);
        Assert.False(rig.Pause.IsPaused); // the 5 s count began again

        rig.Tick(1);
        Assert.True(rig.Pause.IsPaused);
        rig.Game = false;
        rig.Tick(0);
        rig.Tick(8);
        rig.Game = true; // back in the game before 10 s
        rig.Tick(0);
        rig.Tick(30);
        Assert.True(rig.Pause.IsPaused);
        Assert.Equal(1, rig.Changes);
    }

    [Fact]
    public void FlappingDetectorNeverFlapsThePause()
    {
        var rig = new Rig();
        for (var i = 0; i < 40; i++)
        {
            rig.Game = i % 2 == 0;
            rig.Tick(2);
        }

        Assert.False(rig.Pause.IsPaused);
        Assert.Equal(0, rig.Changes);
    }

    [Fact]
    public void TurningTheSettingOffReleasesAtOnce()
    {
        var rig = new Rig { Game = true };
        rig.Tick(0);
        rig.Tick(5);
        Assert.True(rig.Pause.IsPaused);
        rig.Enabled = false;
        rig.Pause.Poll();
        Assert.False(rig.Pause.IsPaused);
        Assert.True(rig.Pause.WaitUntilClearAsync(CancellationToken.None).IsCompletedSuccessfully);
    }

    [Fact]
    public void ADetectorThatThrowsCountsAsNoGame()
    {
        var clock = new ManualTimeProvider();
        var pause = new GamingPause(() => true, () => throw new InvalidOperationException(), clock);
        clock.Advance(TimeSpan.FromSeconds(30));
        pause.Poll();
        Assert.False(pause.IsPaused);
    }

    [Fact]
    public async Task AWaitCanBeCancelled()
    {
        var rig = new Rig { Game = true };
        rig.Tick(0);
        rig.Tick(5);
        using var cts = new CancellationTokenSource();
        var wait = rig.Pause.WaitUntilClearAsync(cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }
}
