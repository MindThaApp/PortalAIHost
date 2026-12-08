using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Security;

namespace Portal.AiHost.Platform.Windows.Tests;

public sealed class LanNetworkProbeTests
{
    [Fact]
    public void EvaluatePrivateFirewallRules_returns_allowed_when_private_inbound_tcp_rule_matches_port()
    {
        var rules = new[]
        {
            "v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Private|LPort=48123|App=C:\\Apps\\PortalAIHost.Service.exe|",
        };

        var status = WindowsLanNetworkProbe.EvaluatePrivateFirewallRules(
            rules,
            privateFirewallEnabled: true,
            privateBlockInboundDefault: true,
            port: 48123,
            serviceExePath: @"D:\Custom\PortalAIHost.Service.exe");

        Assert.Equal(FirewallRuleStatuses.Allowed, status);
    }

    [Fact]
    public void EvaluatePrivateFirewallRules_returns_blocked_for_public_only_or_wrong_port_or_inactive_rules()
    {
        var rules = new[]
        {
            "v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Public|LPort=48123|App=C:\\Apps\\PortalAIHost.Service.exe|",
            "v2.31|Action=Allow|Active=FALSE|Dir=In|Protocol=6|Profile=Private|LPort=48123|App=C:\\Apps\\PortalAIHost.Service.exe|",
            "v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=6|Profile=Private|LPort=49999|App=C:\\Apps\\PortalAIHost.Service.exe|",
        };

        var status = WindowsLanNetworkProbe.EvaluatePrivateFirewallRules(
            rules,
            privateFirewallEnabled: true,
            privateBlockInboundDefault: true,
            port: 48123,
            serviceExePath: @"C:\Apps\PortalAIHost.Service.exe");

        Assert.Equal(FirewallRuleStatuses.Blocked, status);
    }

    [Fact]
    public void EvaluatePrivateFirewallRules_returns_allowed_when_private_firewall_disabled_or_default_allow()
    {
        Assert.Equal(FirewallRuleStatuses.Allowed, WindowsLanNetworkProbe.EvaluatePrivateFirewallRules(
            [], privateFirewallEnabled: false, privateBlockInboundDefault: true, port: 48123, serviceExePath: null));

        Assert.Equal(FirewallRuleStatuses.Allowed, WindowsLanNetworkProbe.EvaluatePrivateFirewallRules(
            [], privateFirewallEnabled: true, privateBlockInboundDefault: false, port: 48123, serviceExePath: null));
    }

    [Fact]
    public void EvaluatePrivateFirewallRules_supports_port_ranges_matching_msix_desktop2_firewall_rule()
    {
        var rules = new[]
        {
            "v2.31|Action=Allow|Active=TRUE|Dir=In|Protocol=TCP|Profile=Private|LPort=48123-48133|App=PortalAIHost.Service.exe|",
        };

        Assert.Equal(FirewallRuleStatuses.Allowed, WindowsLanNetworkProbe.EvaluatePrivateFirewallRules(
            rules, privateFirewallEnabled: true, privateBlockInboundDefault: true, port: 48125, serviceExePath: "PortalAIHost.Service.exe"));
    }
}
