using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Backends.SwarmUi;

namespace Portal.AiHost.Core.Tests.Backends.Hub;

public sealed class SwarmUiStateTests
{
    private static BackendStateCard Card(bool enabled, SwarmUiInstall install, SwarmUiProbeOutcome outcome, int models = 0) =>
        SwarmUiStateModel.Evaluate(new SwarmUiFacts(enabled, install, outcome, models));

    [Fact]
    public void Every_state_has_its_own_status_line_and_a_fix_only_when_not_usable()
    {
        var cards = new[]
        {
            Card(false, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.NotChecked),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.BadAddress),
            Card(true, SwarmUiInstall.Missing, SwarmUiProbeOutcome.NoAnswer),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.NoAnswer),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.WrongApp),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.AccessRefused),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.ModelListFailed),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.Answered, 0),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.Answered, 3),
            Card(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.NotChecked),
        };
        Assert.Equal(cards.Length, cards.Select(c => c.StatusLine).Distinct().Count());
        Assert.Equal(cards.Length, cards.Select(c => c.State).Distinct().Count());
        foreach (var c in cards)
        {
            Assert.Equal(c.CanUse, c.Fix == BackendFix.None);
            Assert.Equal(c.Fix != BackendFix.None, c.FixHelp.Length > 0 && c.FixLabel.Length > 0);
        }
    }

    [Theory]
    [InlineData(false, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.NotChecked, SwarmUiStates.Disabled, BackendFix.TurnOn)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.BadAddress, SwarmUiStates.BadAddress, BackendFix.ChangeAddress)]
    [InlineData(true, SwarmUiInstall.Missing, SwarmUiProbeOutcome.NoAnswer, SwarmUiStates.NotInstalled, BackendFix.OpenInstallPage)]
    [InlineData(true, SwarmUiInstall.Found, SwarmUiProbeOutcome.NoAnswer, SwarmUiStates.NotRunning, BackendFix.CheckAgain)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.WrongApp, SwarmUiStates.WrongApp, BackendFix.ChangeAddress)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.AccessRefused, SwarmUiStates.AccessRefused, BackendFix.OpenAppPage)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.ModelListFailed, SwarmUiStates.ModelListFailed, BackendFix.CheckAgain)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.Answered, SwarmUiStates.NoModels, BackendFix.OpenAppPage)]
    [InlineData(true, SwarmUiInstall.Unknown, SwarmUiProbeOutcome.NotChecked, SwarmUiStates.NotChecked, BackendFix.CheckAgain)]
    public void State_and_fix_for_facts(bool enabled, SwarmUiInstall install, SwarmUiProbeOutcome outcome, string state, BackendFix fix)
    {
        var card = Card(enabled, install, outcome);
        Assert.Equal(state, card.State);
        Assert.Equal(fix, card.Fix);
        Assert.False(card.CanUse);
    }

    [Fact]
    public void Ready_only_with_models()
    {
        var card = Card(true, SwarmUiInstall.Found, SwarmUiProbeOutcome.Answered, 2);
        Assert.Equal(SwarmUiStates.Ready, card.State);
        Assert.True(card.CanUse);
    }
}
