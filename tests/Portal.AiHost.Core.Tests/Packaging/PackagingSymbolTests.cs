using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Portal.AiHost.Core.Tests.Packaging;

/// <summary>
/// Verifies that Release builds embed portable PDB metadata (<c>MPDB</c>) with PathMap-remapped source
/// paths (<c>/_/</c>) while emitting zero external <c>.pdb</c> files and zero local path leaks.
/// </summary>
public sealed class PackagingSymbolTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "portal-packaging-symbol-tests-" + Guid.NewGuid().ToString("N"));

    public PackagingSymbolTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "PortalAIHost.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Repository root not found from test output directory.");
    }

    private static (int Code, string Output) RunDotnet(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        var err = proc.StandardError.ReadToEndAsync();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(180_000), $"dotnet {string.Join(' ', args)} timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    private static List<string> ReadEmbeddedPdbDocumentNames(string dllPath)
    {
        using var stream = File.OpenRead(dllPath);
        using var pe = new PEReader(stream);
        var entries = pe.ReadDebugDirectory();
        var embeddedEntry = entries.FirstOrDefault(e => e.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
        Assert.True(
            embeddedEntry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb,
            $"Expected EmbeddedPortablePdb debug directory entry in {Path.GetFileName(dllPath)}.");

        using var provider = pe.ReadEmbeddedPortablePdbDebugDirectoryData(embeddedEntry);
        var pdbReader = provider.GetMetadataReader();
        var docs = new List<string>();
        foreach (var handle in pdbReader.Documents)
        {
            var doc = pdbReader.GetDocument(handle);
            var name = pdbReader.GetString(doc.Name);
            if (!string.IsNullOrEmpty(name))
            {
                docs.Add(name);
            }
        }

        return docs;
    }

    [Fact]
    public void Release_build_and_publish_emit_zero_pdbs_with_embedded_PathMap_symbols()
    {
        var root = RepoRoot();
        var buildOut = Path.Combine(_tempDir, "release-build");
        Directory.CreateDirectory(buildOut);

        var (buildCode, buildOutput) = RunDotnet(
            root,
            "build",
            Path.Combine(root, @"src\Portal.AiHost.CrashReports\Portal.AiHost.CrashReports.csproj"),
            "-c", "Release",
            "-m:1",
            "-nr:false",
            "-o", buildOut,
            "--nologo",
            "-v", "q");
        Assert.True(buildCode == 0, $"Release build failed ({buildCode}): {buildOutput}");
        Assert.Empty(Directory.EnumerateFiles(buildOut, "*.pdb", SearchOption.AllDirectories));

        var pubOut = Path.Combine(_tempDir, "release-pub");
        Directory.CreateDirectory(pubOut);
        var (pubCode, pubOutput) = RunDotnet(
            root,
            "publish",
            Path.Combine(root, @"src\Portal.AiHost.Server\Portal.AiHost.Server.csproj"),
            "-c", "Release",
            "-r", "win-x64",
            "--self-contained",
            "-p:PublishSingleFile=false",
            "-m:1",
            "-nr:false",
            "-o", pubOut,
            "--nologo",
            "-v", "q");
        Assert.True(pubCode == 0, $"Release publish failed ({pubCode}): {pubOutput}");
        Assert.Empty(Directory.EnumerateFiles(pubOut, "*.pdb", SearchOption.AllDirectories));

        foreach (var dllPath in new[]
        {
            Path.Combine(buildOut, "Portal.AiHost.CrashReports.dll"),
            Path.Combine(pubOut, "Portal.AiHost.Server.dll"),
            Path.Combine(pubOut, "Portal.AiHost.Core.dll"),
            Path.Combine(pubOut, "Portal.AiHost.Contracts.dll"),
        })
        {
            Assert.True(File.Exists(dllPath), $"Missing DLL: {dllPath}");
            var docs = ReadEmbeddedPdbDocumentNames(dllPath);
            Assert.NotEmpty(docs);
            Assert.Contains(docs, d => d.StartsWith("/_/", StringComparison.Ordinal));

            foreach (var docName in docs)
            {
                Assert.StartsWith("/_", docName, StringComparison.Ordinal);
                Assert.DoesNotContain(@"C:\", docName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Portal Apps", docName, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(".work" + "trees", docName, StringComparison.OrdinalIgnoreCase);
                if (Environment.UserName.Length >= 3)
                {
                    Assert.DoesNotContain(Environment.UserName, docName, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }
}
