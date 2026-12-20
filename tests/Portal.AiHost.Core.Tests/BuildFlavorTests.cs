using Portal.AiHost.Core;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class BuildFlavorTests
{
    [Fact]
    public void BuildFlavor_matches_compile_time_flag()
    {
#if PERSONAL_BUILD
        Assert.True(BuildFlavor.IsPersonalBuild);
        Assert.Equal("personal", BuildFlavor.Channel);
#else
        Assert.False(BuildFlavor.IsPersonalBuild);
        Assert.Equal("store", BuildFlavor.Channel);
#endif
    }

    [Fact]
    public void TrayTooltip_names_the_personal_build_only()
    {
#if PERSONAL_BUILD
        Assert.Equal("Portal AI Host (personal)", BuildFlavor.TrayTooltip("Portal AI Host"));
        Assert.False(string.IsNullOrEmpty(BuildFlavor.Commit));
#else
        Assert.Equal("Portal AI Host", BuildFlavor.TrayTooltip("Portal AI Host"));
        Assert.Equal("", BuildFlavor.Commit);
#endif
    }
}
