using System.Text.RegularExpressions;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// Fails when a test source file gains a pattern that opens a listener on every interface. Such a listener raises a
/// Windows Firewall prompt each time a new test executable runs. Tests bind 127.0.0.1 on port 0.
/// </summary>
public sealed class NoAnyAddressBindTests
{
    // Files that only assert an any-address bind (or an engine argument) is REFUSED or rejected; nothing binds.
    private static readonly string[] AllowedFiles =
    [
        "RelayBridgeTests.cs",          // ATestListenerCanOnlyBindLoopback: the constructor throws
        "SecurityTests.cs",             // a Kestrel endpoint variable naming every interface must be ignored
        "NetworkAndCertificateTests.cs",// address classification data
        "ArgsGgufProbeTests.cs",        // engine argument rejection data
        "VoiceEngineTests.cs",          // engine argument rejection data
        "ParsingAndChunkingTests.cs",   // voice server argument rejection data
        "NoAnyAddressBindTests.cs",
    ];

    private static readonly Regex[] Banned =
    [
        new(@"IPAddress\.Any\b"),
        new(@"IPAddress\.IPv6Any\b"),
        new(@"\b0\.0\.0\.0\b"),
        new(@"http://\+:"),
        new(@"https?://\*:"),
        new(@"ListenAnyIP"),
        new(@"UseUrls\s*\("),
        new(@"new\s+(System\.Net\.Sockets\.)?TcpListener\(\s*(System\.Net\.)?IPAddress\.(Any|IPv6Any)"),
        new(@"new\s+(System\.Net\.Sockets\.)?UdpClient\("),
    ];

    [Fact]
    public void NoTestBindsEveryInterface()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tests")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(dir!.FullName, "tests"), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(dir.FullName, file);
            if (rel.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                || rel.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                || AllowedFiles.Contains(Path.GetFileName(file)))
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (Banned.Any(r => r.IsMatch(lines[i])))
                {
                    hits.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.True(hits.Count == 0, "Any-address bind in tests (use IPAddress.Loopback, port 0):\n" + string.Join('\n', hits));
    }

    [Fact]
    public void TheListenerRefusesAnyAddressUnderTest()
    {
        Assert.True(LoopbackOnlyGuard.Enabled);
        Assert.Throws<InvalidOperationException>(() => LoopbackOnlyGuard.Check(null));
        Assert.Throws<InvalidOperationException>(() => LoopbackOnlyGuard.Check(System.Net.IPAddress.Any));
        LoopbackOnlyGuard.Check(System.Net.IPAddress.Loopback);
    }
}
