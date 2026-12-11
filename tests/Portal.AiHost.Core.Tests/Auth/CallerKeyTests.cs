using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;

namespace Portal.AiHost.Core.Tests.Auth;

/// <summary>Caller keys: Windows exe paths compare without case, Linux exe paths keep their case.</summary>
public sealed class CallerKeyTests
{
    [Fact]
    public void Windows_exe_paths_are_case_insensitive()
    {
        Assert.Equal(
            ClientRegistry.CallerKey(new CallerIdentity(1, null, @"C:\Apps\Tool.exe", false, true)),
            ClientRegistry.CallerKey(new CallerIdentity(2, null, @"c:\apps\TOOL.EXE", false, true)));
        Assert.Equal(@"exe:C:\APPS\TOOL.EXE", ClientRegistry.CallerKey(new CallerIdentity(1, null, @"C:\Apps\Tool.exe", false, true)));
    }

    [Fact]
    public void Linux_exe_paths_keep_their_case()
    {
        var lower = ClientRegistry.CallerKey(new CallerIdentity(1, null, "/usr/bin/tool", false, true));
        var upper = ClientRegistry.CallerKey(new CallerIdentity(1, null, "/usr/bin/Tool", false, true));
        Assert.Equal("exe:/usr/bin/tool", lower);
        Assert.Equal("exe:/usr/bin/Tool", upper);
        Assert.NotEqual(lower, upper);
    }
}
