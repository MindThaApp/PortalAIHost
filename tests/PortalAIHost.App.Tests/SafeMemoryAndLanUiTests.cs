using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class SafeMemoryAndLanUiTests
{
    [Fact]
    public async Task DevicesViewModel_shows_public_network_warning_and_opens_ms_settings_only_then_clears_on_change()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var monitor = new LanNetworkMonitor(subscribe: false);
        var launched = new List<string>();
        var vm = new DevicesViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, monitor,
            uri => { launched.Add(uri.OriginalString); return Task.FromResult(true); });

        rig.Host.RemoteNetworkProfile = NetworkProfileNames.Public;
        rig.Host.RemoteNetworkAdapterKind = NetworkAdapterKinds.Wifi;
        var s = await rig.Host.GetSettingsAsync();
        s.Remote.Enabled = true;
        await rig.Host.SetSettingsAsync(s);

        await vm.RefreshAsync(CancellationToken.None);
        Assert.True(vm.HasPublicNetworkWarning);
        Assert.Equal("Vm_LanPublicNetworkWarning", vm.PublicNetworkWarningText);

        await vm.OpenNetworkSettingsCommand.ExecuteAsync(null);
        Assert.Equal(["ms-settings:network-wifi"], launched);

        // Switching to Private and notifying via monitor clears the warning immediately.
        rig.Host.RemoteNetworkProfile = NetworkProfileNames.Private;
        rig.Host.RemoteNetworkAdapterKind = NetworkAdapterKinds.Ethernet;
        monitor.RaiseNetworkChanged();
        for (var i = 0; i < 80 && vm.HasPublicNetworkWarning; i++)
        {
            await Task.Delay(25);
        }

        Assert.False(vm.HasPublicNetworkWarning);
        Assert.Equal("", vm.PublicNetworkWarningText);

        vm.Dispose();
        monitor.Dispose();
    }

    [Fact]
    public async Task SettingsRemote_and_HealthViewModel_expose_public_warning_readonly_firewall_status_and_network_settings_fix()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var launched = new List<string>();
        using var monitor = new LanNetworkMonitor(subscribe: false);
        var settingsVm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs, networkMonitor: monitor)
        {
            UriLauncher = uri => { launched.Add(uri.OriginalString); return Task.FromResult(true); },
        };

        rig.Host.RemoteNetworkProfile = NetworkProfileNames.Public;
        rig.Host.RemoteNetworkAdapterKind = NetworkAdapterKinds.Ethernet;
        rig.Host.RemoteFirewallStatus = FirewallRuleStatuses.Blocked;
        var hostSettings = await rig.Host.GetSettingsAsync();
        hostSettings.Remote.Enabled = true;
        await rig.Host.SetSettingsAsync(hostSettings);

        await settingsVm.LoadAsync();
        Assert.True(settingsVm.HasPublicNetworkWarning);
        Assert.True(settingsVm.HasFirewallStatus);
        Assert.Equal("Vm_RemoteFirewallPublic", settingsVm.FirewallStatusText);

        await settingsVm.OpenNetworkSettingsCommand.ExecuteAsync(null);
        Assert.Equal(["ms-settings:network-ethernet"], launched);

        // On Private with Blocked firewall, shows read-only explanation without modifying anything.
        rig.Host.RemoteNetworkProfile = NetworkProfileNames.Private;
        rig.Host.RemoteFirewallStatus = FirewallRuleStatuses.Blocked;
        await settingsVm.LoadAsync();
        Assert.False(settingsVm.HasPublicNetworkWarning);
        Assert.Contains("Vm_RemoteFirewallBlocked", settingsVm.FirewallStatusText);

        // Health fix launches ms-settings:network-wifi only.
        var healthLaunched = new List<string>();
        var healthVm = new HealthViewModel(rig.Host, rig.Ui, rig.Strings)
        {
            LaunchUri = uri => { healthLaunched.Add(uri.OriginalString); return Task.FromResult(true); },
        };
        await healthVm.FixAsync(new HealthCheck
        {
            Id = HealthIds.LanNetwork,
            Status = HealthStatuses.Warn,
            Title = "Network",
            Detail = "Public",
            FixAction = HealthFixes.OpenNetworkSettings,
            FixTarget = LanNetworkMonitor.WifiSettingsUri,
        });
        Assert.Equal(["ms-settings:network-wifi"], healthLaunched);
    }

    [Fact]
    public async Task ModelsViewModel_requires_explicit_opt_in_on_shared_spill_and_load_anyway_enables_model()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new ModelsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        await vm.LoadAsync();

        var spillSummary = new CatalogueModelSummary
        {
            Id = "spill-model-test",
            DisplayName = "Spill Model Test",
            Kind = ModelKinds.Chat,
            SizeBytes = 85L << 30,
            Installed = true,
            FitsThisPc = false,
            UsesSharedMemory = true,
            SharedSpillBytes = 8L << 30,
            Quality = 90,
        };
        var row = new ModelRowViewModel(vm, rig.Strings, spillSummary, existingCopy: false);

        Assert.False(string.IsNullOrEmpty(row.FitBadgeTooltip));
        Assert.NotEqual("Vm_UsesSharedMemoryWarning", row.FitBadgeTooltip);

        await vm.ActivateAsync(row);
        Assert.True(vm.HasSpillPrompt);
        Assert.Equal("Vm_SpillWarnTitle", vm.SpillPromptTitle);
        Assert.Contains("Vm_SpillWarnBody:8|", vm.SpillPromptMessage);

        // Pick a smaller option dismisses prompt without opting in.
        vm.PickSmallerOptionCommand.Execute(null);
        Assert.False(vm.HasSpillPrompt);

        // Trigger again and click Load anyway -> adds model ID to SharedMemoryOptInModels.
        await vm.ActivateAsync(row);
        Assert.True(vm.HasSpillPrompt);
        await vm.LoadWithSpillAnywayCommand.ExecuteAsync(null);
        Assert.False(vm.HasSpillPrompt);
        var saved = await rig.Host.GetSettingsAsync();
        Assert.NotNull(saved.SharedMemoryOptInModels);
        Assert.Contains("spill-model-test", saved.SharedMemoryOptInModels!);
    }

    [Fact]
    public async Task SettingsPerformance_warns_below_desktop_reserve_and_use_safe_settings_recovers()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();

        Assert.Equal(0, vm.ContextChoiceIndex);
        Assert.Equal(0, vm.ParallelChoiceIndex);
        Assert.False(vm.HasDesktopReserveWarning);

        // Selecting 128k context triggers desktop reserve warning in FakeHostControl.
        vm.ContextChoiceIndex = 5; // 131072
        await Task.Delay(50);
        Assert.True(vm.HasDesktopReserveWarning);
        Assert.Contains("Vm_DesktopReserveWarning", vm.DesktopReserveWarningText);

        await vm.UseSafeSettingsCommand.ExecuteAsync(null);
        Assert.Equal(0, vm.ContextChoiceIndex);
        Assert.Equal(0, vm.ParallelChoiceIndex);
        Assert.False(vm.HasDesktopReserveWarning);
        var saved = await rig.Host.GetSettingsAsync();
        Assert.Null(saved.ContextTokensOverride);
        Assert.Null(saved.ParallelSlotsOverride);
    }
}
