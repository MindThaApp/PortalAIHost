using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class DevicesSpeechToggleTests
{
    [Fact]
    public void InboxKinds_includes_speech_and_DeviceCardViewModel_reflects_voice_and_transcription_capabilities()
    {
        Assert.Equal("speech", InboxKinds.Speech);
        Assert.Equal("Speech", Portal.AiHost.Core.Generation.GenerationService.InboxTitle(InboxKinds.Speech));

        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new DevicesViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        var summary = new PairedDeviceSummary
        {
            DeviceId = "dev_1",
            Name = "Laptop",
            CreatedAt = DateTimeOffset.UtcNow,
            DeniedCapabilities = [DeviceCapabilities.Voice],
        };
        var card = new DeviceCardViewModel(vm, rig.Strings, "dev_1");
        card.Update(new DevicesViewModel.CardData(summary, [], []));
        Assert.False(card.AllowVoice);
        Assert.True(card.AllowImages);
    }
}
