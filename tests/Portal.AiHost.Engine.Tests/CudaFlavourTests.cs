using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Engine.Flavours;
using Portal.AiHost.Engine.Hardware;

namespace Portal.AiHost.Engine.Tests;

/// <summary>A temp engines folder with installed CUDA flavours (installed through the real downloader from in-memory zips).</summary>
internal sealed class CudaFixture : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pah-cuda-tests-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _zips = [];

    public CudaFixture(string flavourId = "llama-cuda12", string exeName = "llama-server.exe", byte[]? exeBytes = null, string minDriver = "572.61")
    {
        FlavourId = flavourId;
        ExeName = exeName;
        Store = new FlavourStore(Path.Combine(_dir, "engines"));
        Runtime = Make("cudart12", "cudart", "master-1",
            new() { ["cudart64_12.dll"] = Encoding.UTF8.GetBytes("cudart"), ["cublas64_12.dll"] = Encoding.UTF8.GetBytes("cublas") }, [], minDriver);
        Engine = Make(flavourId, flavourId.StartsWith("llama", StringComparison.Ordinal) ? "llama" : "sdcpp", "b1",
            new() { [exeName] = exeBytes ?? Encoding.UTF8.GetBytes("not a real program"), ["ggml-cuda.dll"] = Encoding.UTF8.GetBytes("ggml") },
            ["cudart12"], minDriver);
        Manifest = [Runtime, Engine];
        foreach (var e in Manifest)
        {
            var http = new HttpClient(new Serve(_zips[e.Id]));
            new FlavourDownloader(http, Store, new Disk(), new FlavourDownloadOptions { Delay = (_, _) => Task.CompletedTask })
                .InstallAsync(e, null, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    public string FlavourId { get; }
    public string ExeName { get; }
    public FlavourStore Store { get; }
    public FlavourEntry Runtime { get; }
    public FlavourEntry Engine { get; }
    public IReadOnlyList<FlavourEntry> Manifest { get; }

    public CudaFlavourResolver Resolver(NvmlResult? nvml = null, SmartAppControlState sac = SmartAppControlState.Off,
        FlavourMarks? marks = null, IReadOnlyList<FlavourEntry>? manifest = null) =>
        new(manifest ?? Manifest, Store, FlavourId, ExeName, () => nvml ?? Rtx(), () => sac, marks);

    public static NvmlResult Rtx(string driver = "576.52", int major = 8, int minor = 9) =>
        new(true, driver, 12080, [new NvmlDevice("NVIDIA GeForce RTX 4070", 12L << 30, major, minor)], null);

    private FlavourEntry Make(string id, string engine, string tag, Dictionary<string, byte[]> files, List<string> requires, string minDriver)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                using var s = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
                s.Write(bytes);
            }
        }

        var body = ms.ToArray();
        _zips[id] = body;
        return new FlavourEntry
        {
            Id = id,
            Engine = engine,
            Tag = tag,
            Asset = id + ".zip",
            Urls = ["https://upstream.test/" + id + ".zip"],
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(body)),
            Size = body.Length,
            UnpackedSize = files.Values.Sum(v => (long)v.Length) + 10,
            Files = [.. files.Select(kv => new FlavourFile { Path = kv.Key, Sha256 = Convert.ToHexStringLower(SHA256.HashData(kv.Value)), Size = kv.Value.Length })],
            MinDriver = minDriver,
            Requires = requires,
        };
    }

    public void Dispose()
    {
        if (_dir.Contains("pah-cuda-tests-", StringComparison.Ordinal) && Directory.Exists(_dir))
        {
            try
            {
                Directory.Delete(_dir, recursive: true); // this fixture's own temp folder
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class Disk : IDiskInfo
    {
        public long GetFreeBytes(string path) => long.MaxValue / 4;

        public string GetFileSystem(string path) => "NTFS";
    }

    private sealed class Serve(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }
}

public sealed class CudaFlavourTests
{
    [Fact]
    public void InstalledFlavourOnASuitableCardResolvesWithTheSharedRuntime()
    {
        using var f = new CudaFixture();
        var r = f.Resolver();
        var launch = r.Resolve();

        Assert.NotNull(launch);
        Assert.Equal(Path.Combine(f.Store.VersionFolder(f.Engine), "llama-server.exe"), launch.ExePath);
        Assert.Equal(f.Store.VersionFolder(f.Runtime), launch.CudartFolder);
        Assert.Null(r.LastSkipReason);
        Assert.Equal("b1", r.EngineTag);
        Assert.Equal("576.52", r.DriverVersion());
    }

    [Fact]
    public void NoNvidiaCardMeansNoCuda()
    {
        using var f = new CudaFixture();
        var r = f.Resolver(NvmlResult.None());

        Assert.Null(r.Resolve());
        Assert.Equal("No NVIDIA card found.", r.LastSkipReason);
    }

    [Fact]
    public void AnOldDriverMeansNoCudaAndSaysWhy()
    {
        using var f = new CudaFixture();
        var r = f.Resolver(CudaFixture.Rtx(driver: "560.94"));

        Assert.Null(r.Resolve());
        Assert.Equal("Update the NVIDIA driver to 572 or later.", r.LastSkipReason);
    }

    [Fact]
    public void ACardBelowComputeCapability61MeansNoCuda()
    {
        using var f = new CudaFixture();
        var r = f.Resolver(CudaFixture.Rtx(major: 5, minor: 2));

        Assert.Null(r.Resolve());
        Assert.Contains("too old", r.LastSkipReason);
    }

    [Fact]
    public void SmartAppControlBlocksCuda()
    {
        using var f = new CudaFixture();
        var r = f.Resolver(sac: SmartAppControlState.On);

        Assert.Null(r.Resolve());
        Assert.Equal(BackendSelector.BlockedByWindows, r.LastSkipReason);
    }

    [Fact]
    public void ABadMarkSkipsCudaUntilTheDriverChanges()
    {
        using var f = new CudaFixture();
        var marks = new FlavourMarks();
        marks.Mark(RuntimeProbe.Cuda, "b1", "576.52", "failed");

        var r = f.Resolver(marks: marks);
        Assert.Null(r.Resolve());
        Assert.Equal("The CUDA engine failed to load on this driver.", r.LastSkipReason);
        Assert.NotNull(f.Resolver(CudaFixture.Rtx(driver: "581.10"), marks: marks).Resolve());
    }

    [Fact]
    public void ANotInstalledFlavourMeansNoCuda()
    {
        using var f = new CudaFixture();
        var emptyStore = new FlavourStore(Path.Combine(Path.GetTempPath(), "pah-cuda-none-" + Guid.NewGuid().ToString("N")));
        var r = new CudaFlavourResolver(f.Manifest, emptyStore, f.FlavourId, f.ExeName, () => CudaFixture.Rtx(), () => SmartAppControlState.Off);

        Assert.Null(r.Resolve());
        Assert.Equal("The CUDA engine is not installed.", r.LastSkipReason);
    }

    [Fact]
    public void APlantedFileMeansNoCuda()
    {
        using var f = new CudaFixture();
        File.WriteAllText(Path.Combine(f.Store.VersionFolder(f.Engine), "version.dll"), "planted");
        var r = f.Resolver();

        Assert.Null(r.Resolve());
        Assert.Contains("damaged", r.LastSkipReason);
    }

    [Fact]
    public void APlaceholderPinMeansNoCuda()
    {
        using var f = new CudaFixture();
        var placeholder = f.Manifest.Select(e => e.Id == f.FlavourId
            ? new FlavourEntry { Id = e.Id, Engine = e.Engine, Tag = "PLACEHOLDER-TAG", Requires = e.Requires, Placeholder = true }
            : e).ToList();
        var r = f.Resolver(manifest: placeholder);

        Assert.Null(r.Resolve());
        Assert.Equal("The CUDA engine is not published yet.", r.LastSkipReason);
    }

    [Fact]
    public void ABrokenNvmlProbeCountsAsNoNvidia()
    {
        using var f = new CudaFixture();
        var r = new CudaFlavourResolver(f.Manifest, f.Store, f.FlavourId, f.ExeName, () => throw new InvalidOperationException("nvml"), () => SmartAppControlState.Off);

        Assert.Null(r.Resolve());
        Assert.Equal("No NVIDIA card found.", r.LastSkipReason);
    }

    [Fact]
    public void ThePathPrependPutsTheRuntimeFolderFirst()
    {
        var psi = new System.Diagnostics.ProcessStartInfo("x.exe");
        psi.Environment["PATH"] = @"C:\Windows";
        CudaPath.Apply(psi, @"D:\engines\cudart12\v1");
        Assert.Equal(@"D:\engines\cudart12\v1;C:\Windows", psi.Environment["PATH"]);

        var untouched = new System.Diagnostics.ProcessStartInfo("x.exe");
        var before = untouched.Environment["PATH"];
        CudaPath.Apply(untouched, null);
        Assert.Equal(before, untouched.Environment["PATH"]);
    }

    [Fact]
    public void ThePinnedCudaBuildsAreCompleteAndSafe()
    {
        var pins = FlavourManifest.Parse(File.ReadAllBytes(Path.Combine(RepoRoot(), "engine", "cuda.lock.json")));
        Assert.Equal(new[] { "cudart12", "llama-cuda12", "sd-cuda12" }, pins.Select(p => p.Id).Order());
        foreach (var p in pins)
        {
            Assert.Null(FlavourManifest.Problem(p));
            Assert.All(p.Urls, u => Assert.StartsWith("https://github.com/", u));
            Assert.All(p.Urls, u => Assert.EndsWith("/" + p.Asset, u));
            Assert.True(NvmlResult.ParseMajor(p.MinDriver) >= 527, p.Id);
            Assert.True(p.Size > 1_000_000 && p.UnpackedSize >= p.Files.Sum(x => x.Size), p.Id);
        }

        var llama = pins.Single(p => p.Id == "llama-cuda12");
        var sd = pins.Single(p => p.Id == "sd-cuda12");
        Assert.Contains(llama.Files, x => x.Path == "llama-server.exe");
        Assert.Contains(llama.Files, x => x.Path == "ggml-cuda.dll");
        Assert.Contains(sd.Files, x => x.Path == "sd-cli.exe");
        Assert.Contains(sd.Files, x => x.Path == "ggml-cuda.dll");
        Assert.Contains(pins.Single(p => p.Id == "cudart12").Files, x => x.Path == "cudart64_12.dll");

        // Same upstream releases as the Vulkan and processor pins, so engine behaviour matches.
        var llamaLock = File.ReadAllText(Path.Combine(RepoRoot(), "engine", "engine.lock.json"));
        var sdLock = File.ReadAllText(Path.Combine(RepoRoot(), "engine", "sdcpp.lock.json"));
        Assert.Contains($"\"tag\": \"{llama.Tag}\"", llamaLock);
        Assert.Contains($"\"tag\": \"{sd.Tag}\"", sdLock);
        Assert.Equal(new[] { "cudart12", "llama-cuda12" }, FlavourManifest.InstallOrder(pins, "llama-cuda12").Select(p => p.Id));
        Assert.Equal(new[] { "cudart12", "sd-cuda12" }, FlavourManifest.InstallOrder(pins, "sd-cuda12").Select(p => p.Id));
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "PortalAIHost.slnx")))
            {
                return d.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
