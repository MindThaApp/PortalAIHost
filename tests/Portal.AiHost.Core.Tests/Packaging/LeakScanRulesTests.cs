using System.Text;
using Xunit;

namespace Portal.AiHost.Core.Tests.Packaging;

/// <summary>
/// Planted-trace tests for the package leak scan. The banned words are assembled from fragments at runtime so this
/// source file does not itself contain a literal the scan rejects.
/// </summary>
public sealed class LeakScanRulesTests : IDisposable
{
    private static readonly string ProviderId = "anthr" + "opic";
    private static readonly string ProviderMember = "Anthr" + "opic";
    private static readonly string ToolFolder = ".cla" + "ude";
    private static readonly string ToolName = "Cla" + "ude";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "leakscan-" + Guid.NewGuid().ToString("N"));

    public LeakScanRulesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private List<string> Scan(string fileName, byte[] bytes)
    {
        var d = Path.Combine(_dir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        File.WriteAllBytes(Path.Combine(d, fileName), bytes);
        return PackagingContractTests.ScanDirectoryForLeaks(d, @"Z:\no-such-repo-root", allowPdb: true);
    }

    private static byte[] Heap(string s) => Encoding.ASCII.GetBytes("\0Foo\0" + s + "\0Bar\0");

    private static byte[] UserString(string s)
    {
        var body = Encoding.Unicode.GetBytes(s);
        return [0x00, (byte)(body.Length + 1), .. body, 0x00, 0x00];
    }

    public static TheoryData<string> PlantedTraces() =>
    [
        @"C:\x\" + ToolFolder + @"\worktrees\a",
        "// written with " + ToolName + " Code in a comment",
        "Co-Auth" + "ored-By: " + ToolName,
        "AssemblyMetadata=" + ProviderId,
        @"obj\" + ProviderId + @"\Foo.pdb",
        "Authored by " + ProviderMember,
        ProviderId + "-build",
        ProviderMember + "Helper",
    ];

    [Theory]
    [MemberData(nameof(PlantedTraces))]
    public void Scan_Fails_On_Traces_Outside_The_Provider_Id_Allow_List(string planted)
    {
        Assert.NotEmpty(Scan("a.dll", Encoding.ASCII.GetBytes(planted)));
        Assert.NotEmpty(Scan("a.dll", Encoding.Unicode.GetBytes(planted)));
        Assert.NotEmpty(Scan("a.txt", Encoding.ASCII.GetBytes("\"" + planted + "\"")));
    }

    [Fact]
    public void Scan_Fails_On_Tool_Words_That_Are_Not_The_Provider_Id()
    {
        // "Cla" + "ude" alone is not allow-listed: only the dot-folder needle exists, but the folder form must fail.
        Assert.NotEmpty(Scan("a.dll", Heap(ToolFolder)));
    }

    [Fact]
    public void Scan_Fails_When_Provider_Id_Has_Wrong_Casing()
    {
        Assert.NotEmpty(Scan("a.dll", Heap(ProviderId.ToUpperInvariant())));
        Assert.NotEmpty(Scan("a.dll", Heap("a" + ProviderId[1..].ToUpperInvariant())));
    }

    [Fact]
    public void Scan_Passes_For_The_Provider_Id_Literal_And_Member_Standing_Alone()
    {
        Assert.Empty(Scan("a.dll", Heap(ProviderId)));
        Assert.Empty(Scan("a.dll", Heap(ProviderMember)));
        Assert.Empty(Scan("a.dll", UserString(ProviderId)));
        Assert.Empty(Scan("a.dll", Encoding.ASCII.GetBytes(ProviderId)));
    }

    [Fact]
    public void Scan_Still_Fails_When_Allowed_Literal_Sits_Next_To_A_Planted_Trace()
    {
        var bytes = Heap(ProviderId).Concat(Heap("by " + ToolFolder)).ToArray();
        Assert.NotEmpty(Scan("a.dll", bytes));
    }
}
