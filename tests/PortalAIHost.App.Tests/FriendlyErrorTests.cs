using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

internal sealed class ThrowingFolders : IFolderOpener
{
    public void Open(string path) => throw new IOException(@"Could not find a part of the path 'C:\secret\models'.");
    public void ShowFile(string filePath) => throw new IOException(@"Access to 'C:\secret\models\a.gguf' is denied.");
}

[Collection("FriendlyError log")]
public class FriendlyErrorTests
{
    private static List<Exception> Capture()
    {
        var seen = new List<Exception>();
        FriendlyError.Log = seen.Add;
        return seen;
    }

    [Fact]
    public void A_host_answer_keeps_its_own_message_and_is_not_logged()
    {
        var seen = Capture();
        try
        {
            var text = FriendlyError.For(new HostRequestException("busy", "The model is busy."), "fallback");
            Assert.Equal("The model is busy.", text);
            Assert.Empty(seen);
        }
        finally { FriendlyError.Log = static _ => { }; }
    }

    [Fact]
    public void Any_other_exception_is_logged_and_replaced_by_the_fallback()
    {
        var seen = Capture();
        try
        {
            var boom = new IOException(@"Access to 'C:\x' is denied.");
            var text = FriendlyError.For(boom, "fallback");
            Assert.Equal("fallback", text);
            Assert.Same(boom, Assert.Single(seen));
        }
        finally { FriendlyError.Log = static _ => { }; }
    }

    [Fact]
    public async Task Open_folder_failing_shows_the_friendly_line_not_the_system_text()
    {
        var seen = Capture();
        try
        {
            using var rig = new Rig(FakeScenario.Loaded);
            var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, new ThrowingFolders());
            await vm.LoadAsync();
            await vm.OpenFolderCommand.ExecuteAsync(null);
            Assert.Equal("Vm_FolderOpenFailed", vm.ErrorLine);
            Assert.DoesNotContain("secret", vm.ErrorLine);
            Assert.Single(seen);
        }
        finally { FriendlyError.Log = static _ => { }; }
    }
}
