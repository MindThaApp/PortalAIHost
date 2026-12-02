using System.ComponentModel;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Tests.Runtime;

public class SmartAppControlTests
{
    [Theory]
    [InlineData(0, SmartAppControlState.Off)]
    [InlineData(1, SmartAppControlState.Enforced)]
    [InlineData(2, SmartAppControlState.Evaluation)]
    [InlineData(-1, SmartAppControlState.Unknown)]
    [InlineData("invalid", SmartAppControlState.Unknown)]
    [InlineData(null, SmartAppControlState.Unknown)]
    public void ParseRegistryValueHandlesAllInputs(object? raw, SmartAppControlState expected)
    {
        Assert.Equal(expected, SmartAppControlPolicy.ParseRegistryValue(raw));
    }

    [Theory]
    [InlineData(SmartAppControlPolicy.ErrorAccessDisabledByPolicy, true)]
    [InlineData(SmartAppControlPolicy.ErrorSystemIntegrityPolicyViolation, true)]
    [InlineData(SmartAppControlPolicy.ErrorInvalidImageHash, true)]
    [InlineData(2, false)] // File not found
    [InlineData(SmartAppControlPolicy.ErrorAccessDenied, false)]
    public void IsBlockedByPolicyErrorMatchesKnownWin32Codes(int nativeError, bool expected)
    {
        var ex = new Win32Exception(nativeError);
        Assert.Equal(expected, SmartAppControlPolicy.IsBlockedByPolicyError(ex));
        Assert.Equal(expected, SmartAppControlPolicy.IsBlockedByPolicyError(new InvalidOperationException("outer", ex)));
    }

    [Theory]
    [InlineData(SmartAppControlPolicy.StatusInvalidImageHash, true)]
    [InlineData(SmartAppControlPolicy.StatusSystemIntegrityPolicyViolation, true)]
    [InlineData(SmartAppControlPolicy.ErrorSystemIntegrityPolicyViolation, true)]
    [InlineData(SmartAppControlPolicy.ErrorAccessDisabledByPolicy, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void IsBlockedByPolicyExitCodeMatchesPolicyStatuses(int exitCode, bool expected)
    {
        Assert.Equal(expected, SmartAppControlPolicy.IsBlockedByPolicyExitCode(exitCode));
    }

    [Fact]
    public void AccessDeniedMatchesOnlyWhenSmartAppControlIsEnforced()
    {
        var accessDenied = new Win32Exception(SmartAppControlPolicy.ErrorAccessDenied);
        Assert.True(SmartAppControlPolicy.IsBlockedByWindows(accessDenied, null, SmartAppControlState.Enforced));
        Assert.False(SmartAppControlPolicy.IsBlockedByWindows(accessDenied, null, SmartAppControlState.Off));
        Assert.False(SmartAppControlPolicy.IsBlockedByWindows(accessDenied, null, SmartAppControlState.Evaluation));
        Assert.False(SmartAppControlPolicy.IsBlockedByWindows(accessDenied, null, SmartAppControlState.Unknown));
    }

    [Fact]
    public void GuidanceExplainsFallbackAndRecovery()
    {
        var withFallback = SmartAppControlPolicy.BlockedByWindowsGuidance("The CUDA engine", hasFallback: true);
        var withoutFallback = SmartAppControlPolicy.BlockedByWindowsGuidance("The upscale helper", hasFallback: false);

        Assert.Contains("Smart App Control", withFallback, StringComparison.Ordinal);
        Assert.Contains("built-in signed engine", withFallback, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Smart App Control", withoutFallback, StringComparison.Ordinal);
        Assert.Contains("Microsoft Store", withoutFallback, StringComparison.Ordinal);
    }

    [Fact]
    public void HealthCheckerSurfacesBlockedByWindowsWarning()
    {
        var report = HealthChecker.Evaluate(new HealthInputs
        {
            BlockedByWindowsReason = SmartAppControlPolicy.ShortBlockedReason,
        });

        var engineCheck = Assert.Single(report.Checks, c => c.Id == HealthIds.Engine);
        Assert.Equal(HealthStatuses.Warn, engineCheck.Status);
        Assert.Equal(SmartAppControlPolicy.ShortBlockedReason, engineCheck.Detail);
    }
}
