using System.Security;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Security;

namespace Portal.AiHost.Platform.Windows.Tests.Security;

public class SmartAppControlProbeTests
{
    [Theory]
    [InlineData(0, SmartAppControlState.Off)]
    [InlineData(1, SmartAppControlState.Enforced)]
    [InlineData(2, SmartAppControlState.Evaluation)]
    [InlineData(99, SmartAppControlState.Unknown)]
    [InlineData(null, SmartAppControlState.Unknown)]
    public void ProbeMapsRegistryPolicyValues(object? rawValue, SmartAppControlState expected)
    {
        string? seenKey = null;
        string? seenName = null;
        var probe = new WindowsSmartAppControlProbe((key, name) =>
        {
            seenKey = key;
            seenName = name;
            return rawValue;
        });

        var state = probe.GetState();

        Assert.Equal(expected, state);
        Assert.Equal(SmartAppControlPolicy.RegistryKeyPath, seenKey);
        Assert.Equal(SmartAppControlPolicy.RegistryValueName, seenName);
    }

    [Fact]
    public void ProbeReturnsUnknownWhenRegistryReadThrows()
    {
        var secProbe = new WindowsSmartAppControlProbe((_, _) => throw new SecurityException("denied"));
        var unauthProbe = new WindowsSmartAppControlProbe((_, _) => throw new UnauthorizedAccessException("denied"));

        Assert.Equal(SmartAppControlState.Unknown, secProbe.GetState());
        Assert.Equal(SmartAppControlState.Unknown, unauthProbe.GetState());
    }

    [Fact]
    public void LiveProbeReturnsKnownEnumValueWithoutThrowing()
    {
        var probe = new WindowsSmartAppControlProbe();
        var state = probe.GetState();
        Assert.True(Enum.IsDefined(state));
    }
}
