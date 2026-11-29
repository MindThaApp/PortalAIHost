using Portal.AiHost.Engine.Hardware;

namespace Portal.AiHost.Engine.Flavours;

/// <summary>A CUDA engine ready to start: its executable and the folder with the shared CUDA runtime.</summary>
public sealed record CudaLaunch(string ExePath, string CudartFolder);

/// <summary>
/// Decides whether an installed, downloaded CUDA flavour (llama-cuda12, sd-cuda12) should start now. It never
/// downloads or changes anything: it checks the pin, the installed folders, the NVIDIA card and driver, Smart App
/// Control and the failure marks through <see cref="BackendSelector"/>, so the answer matches the rest of the host.
/// </summary>
public sealed class CudaFlavourResolver
{
    private static readonly TimeSpan NvmlTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan VerifyFailTtl = TimeSpan.FromSeconds(60);

    private readonly IReadOnlyList<FlavourEntry> _manifest;
    private readonly FlavourStore _store;
    private readonly string _flavourId;
    private readonly string _exeName;
    private readonly Func<NvmlResult> _nvml;
    private readonly Func<SmartAppControlState> _sac;
    private readonly Func<DateTime> _now;
    private readonly object _sync = new();
    private readonly Dictionary<string, (bool Ok, DateTime At)> _verified = new(StringComparer.OrdinalIgnoreCase);
    private NvmlResult? _nvmlCached;
    private DateTime _nvmlAt = DateTime.MinValue;

    public CudaFlavourResolver(IReadOnlyList<FlavourEntry> manifest, FlavourStore store, string flavourId, string exeName,
        Func<NvmlResult>? nvml = null, Func<SmartAppControlState>? smartAppControl = null, FlavourMarks? marks = null,
        Func<DateTime>? now = null)
    {
        _manifest = manifest;
        _store = store;
        _flavourId = flavourId;
        _exeName = exeName;
        _nvml = nvml ?? (() => NvmlProbe.Probe());
        _sac = smartAppControl ?? (() => SmartAppControl.Read());
        Marks = marks ?? new FlavourMarks();
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>Failure marks. The supervisor writes a CUDA failure here and the next <see cref="Resolve"/> skips CUDA.</summary>
    public FlavourMarks Marks { get; }

    /// <summary>Why the last <see cref="Resolve"/> did not offer CUDA, or null when it did.</summary>
    public string? LastSkipReason { get; private set; }

    /// <summary>Pinned tag of the flavour (the mark key); empty when the flavour is not in the list.</summary>
    public string EngineTag => _manifest.FirstOrDefault(e => e.Id == _flavourId)?.Tag ?? "";

    /// <summary>NVIDIA driver version (the second part of the mark key), or null without NVIDIA.</summary>
    public string? DriverVersion() => Nvml().DriverVersion;

    /// <summary>The CUDA engine to start, or null when CUDA is not usable (the caller then uses Vulkan or the processor).</summary>
    public CudaLaunch? Resolve()
    {
        IReadOnlyList<FlavourEntry> order;
        try
        {
            order = FlavourManifest.InstallOrder(_manifest, _flavourId);
        }
        catch (InvalidDataException)
        {
            return Skip("The CUDA engine is not in this version.");
        }

        if (order.Any(e => FlavourManifest.Problem(e) is not null))
        {
            return Skip("The CUDA engine is not published yet.");
        }

        var folders = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in order)
        {
            string folder;
            try
            {
                folder = _store.VersionFolder(e);
                if (!File.Exists(Path.Combine(folder, FlavourStore.MarkerFileName)))
                {
                    return Skip("The CUDA engine is not installed.");
                }
            }
            catch (IOException)
            {
                return Skip("The CUDA engine is not installed.");
            }

            folders[e.Id] = folder;
        }

        var nvml = Nvml();
        var minDriver = order.Max(e => NvmlResult.ParseMajor(e.MinDriver));
        var choice = BackendSelector.Choose(new BackendRequest
        {
            Architecture = System.Runtime.InteropServices.Architecture.X64,
            IsInstalled = f => f == RuntimeProbe.Cuda,
            Nvml = nvml,
            MinCudaDriverMajor = minDriver,
            SmartAppControl = _sac(),
            Marks = Marks,
            EngineTag = EngineTag,
        });
        if (choice.First.Flavour != RuntimeProbe.Cuda)
        {
            return Skip(choice.Skipped.TryGetValue(RuntimeProbe.Cuda, out var why) ? why : "CUDA is not used.");
        }

        // Only a folder that still matches the pin is ever loaded; a planted file means no CUDA.
        foreach (var e in order)
        {
            if (!VerifiedOnce(e, folders[e.Id]))
            {
                return Skip("The CUDA engine files are damaged. Download it again.");
            }
        }

        var self = order[^1];
        var exe = Path.Combine(folders[self.Id], _exeName);
        var cudart = order.FirstOrDefault(e => e.Engine == "cudart");
        if (cudart is null || !File.Exists(exe))
        {
            return Skip("The CUDA engine is not installed.");
        }

        LastSkipReason = null;
        return new CudaLaunch(exe, folders[cudart.Id]);
    }

    /// <summary>Forget the cached verification (after a download or repair).</summary>
    public void Invalidate()
    {
        lock (_sync)
        {
            _verified.Clear();
            _nvmlCached = null;
        }
    }

    private CudaLaunch? Skip(string why)
    {
        LastSkipReason = why;
        return null;
    }

    private NvmlResult Nvml()
    {
        lock (_sync)
        {
            if (_nvmlCached is null || _now() - _nvmlAt > NvmlTtl)
            {
                try
                {
                    _nvmlCached = _nvml();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _nvmlCached = NvmlResult.None(ex.GetType().Name);
                }

                _nvmlAt = _now();
            }

            return _nvmlCached;
        }
    }

    private bool VerifiedOnce(FlavourEntry e, string folder)
    {
        lock (_sync)
        {
            if (_verified.TryGetValue(folder, out var known) && (known.Ok || _now() - known.At < VerifyFailTtl))
            {
                return known.Ok;
            }
        }

        var ok = _store.Verify(folder, e).Ok;
        lock (_sync)
        {
            _verified[folder] = (ok, _now());
        }

        return ok;
    }
}
