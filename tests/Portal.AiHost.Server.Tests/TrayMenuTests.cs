using Portal.AiHost.Contracts;
using PortalAIHost.Service;

namespace Portal.AiHost.Server.Tests;

/// <summary>The tray's right-click menu offers Load or Unload for the chat model only when it makes sense.</summary>
public sealed class TrayMenuTests
{
    private static HostStatus WithChat(string? state)
    {
        var status = new HostStatus();
        if (state is not null) status.Models[ModelKinds.Chat] = new ModelStatus { State = state };
        return status;
    }

    [Theory]
    [InlineData(ModelStates.Loaded, "unload")]
    [InlineData(ModelStates.Unloaded, "load")]
    [InlineData(ModelStates.Failed, "load")]
    [InlineData(ModelStates.Loading, null)]
    [InlineData(ModelStates.NotInstalled, null)]
    [InlineData(null, null)]
    public void The_menu_row_follows_the_chat_model_state(string? state, string? expected) =>
        Assert.Equal(expected, HostShell.TrayModelAction(WithChat(state)));

    [Fact]
    public void No_status_means_no_row() => Assert.Null(HostShell.TrayModelAction(null));
}
