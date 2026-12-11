using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class A1111ViewModelTests
{
    private sealed class StubBackendDialogs : IBackendDialogs
    {
        public Task<bool> ShowAddAsync(BackendDraft draft) => Task.FromResult(false);
        public Task<bool> ShowPairPeerAsync(PeerHostDraft draft) => Task.FromResult(false);
    }

    [Fact]
    public async Task DefaultUrl_SaveLanAddress_TestOnlineAndOffline_UpdatesStatusAndModels()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        rig.Host.A1111Models.Add(new A1111ModelSummary { Title = "sdxl.safetensors [1234]", ModelName = "sdxl", EngineId = "a1111/sdxl" });
        rig.Host.A1111Models.Add(new A1111ModelSummary { Title = "v15.safetensors [5678]", ModelName = "v15", EngineId = "a1111/v15" });

        var ww = new WorksWithViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, new StubBackendDialogs());
        await ww.LoadAsync();

        var vm = ww.A1111;
        Assert.Equal("http://127.0.0.1:7860", vm.Url);
        Assert.False(vm.Enabled);
        Assert.Equal("Vm_A1111StatusDisabled", vm.StatusText);

        vm.Url = "http://192.168.1.50:7860";
        vm.Enabled = true;
        await Task.Delay(30);

        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.True(vm.IsOnline);
        Assert.False(vm.IsOffline);
        Assert.Equal("Vm_A1111StatusOnlineN:2", vm.StatusText);
        Assert.Equal(2, vm.Models.Count);
        Assert.Equal("a1111/sdxl", vm.Models[0].EngineId);

        rig.Host.A1111Reachable = false;
        await vm.TestConnectionCommand.ExecuteAsync(null);
        Assert.False(vm.IsOnline);
        Assert.True(vm.IsOffline);
        Assert.Equal("Vm_A1111StatusOffline", vm.StatusText);
        Assert.Empty(vm.Models);
    }

    [Fact]
    public async Task InvalidUrl_ShowsLocalizedError()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new A1111ViewModel(rig.Shell, rig.Ui, rig.Strings);

        vm.Url = "https://example.com";
        await vm.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        Assert.Equal("Vm_A1111InvalidUrl", vm.ErrorMessage);
    }

    [Fact]
    public void Every_A1111_key_exists_in_all_20_locales()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "PortalAIHost.App")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var appDir = Path.Combine(dir!.FullName, "src", "PortalAIHost.App");
        var codeKeys = Regex.Matches(File.ReadAllText(Path.Combine(appDir, "ViewModels", "A1111ViewModel.cs")), "\"(Vm_A1111[A-Za-z0-9]+)\"")
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .ToList();
        Assert.NotEmpty(codeKeys);

        var locales = Directory.GetDirectories(Path.Combine(appDir, "Strings"))
            .Select(Path.GetFileName)
            .Where(l => l is not null && !l.StartsWith("qps", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Equal(20, locales.Count);

        foreach (var locale in locales)
        {
            var keys = XDocument.Load(Path.Combine(appDir, "Strings", locale!, "Resources.resw")).Root!.Elements("data")
                .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");
            foreach (var key in codeKeys)
            {
                Assert.True(keys.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val), $"{locale}: missing {key}");
            }
        }
    }
}
