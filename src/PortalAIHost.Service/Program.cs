using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.CrashReports;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Core.Voice;
using Portal.AiHost.Platform.Windows.Power;
using Portal.AiHost.Engine;
using Portal.AiHost.Engine.Vision;
using Portal.AiHost.Platform.Windows.Hardware;
using Portal.AiHost.Platform.Windows.Identity;
using Portal.AiHost.Platform.Windows.Pipes;
using Portal.AiHost.Platform.Windows.Security;
using Portal.AiHost.Platform.Windows.Tray;
using Portal.AiHost.Platform.Windows.Usage;

namespace PortalAIHost.Service;

internal static class Program
{
    public const string TrayInTestModeVariable = "PORTALAIHOST_TEST_TRAY";

    /// <summary>The host could not start (no free port, unreadable data); everything it started was released.</summary>
    public const int StartFailedExitCode = 4;

    /// <summary>Another Windows user's process holds this user's pipe name.</summary>
    public const int PipeHeldByOtherUserExitCode = 5;

    /// <summary>How long a session end may take before Windows is let go.</summary>
    private static readonly TimeSpan SessionEndBudget = TimeSpan.FromSeconds(3);

    [STAThread]
    private static int Main(string[] args) => RunAsync(args).GetAwaiter().GetResult();

    private static async Task<int> RunAsync(string[] args)
    {
        var launch = LaunchArgs.Parse(args);
        var paths = HostPaths.Resolve(Environment.GetEnvironmentVariable);
        if (paths is null)
        {
            return HostPaths.BadTestRootExitCode;
        }

        HostShell? shell = null;
        // The downloaded CUDA builds live in the host's own engines folder (the same one the Engine downloads card fills).
        var engineManifest = LoadEngineManifest();
        var engineLog = new EngineLogWriter(Path.Combine(paths.DataRoot, "logs"));
        var cudaStore = new Portal.AiHost.Engine.Flavours.FlavourStore(Portal.AiHost.Engine.Flavours.FlavourStore.DefaultRoot(paths.DataRoot));
        var llamaCuda = new Portal.AiHost.Engine.Flavours.CudaFlavourResolver(engineManifest, cudaStore, "llama-cuda12", RuntimeProbe.ExeName);
        var sdCuda = new Portal.AiHost.Engine.Flavours.CudaFlavourResolver(engineManifest, cudaStore, "sd-cuda12", "sd-cli.exe");
        var bundledEngineExes = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "engine", RuntimeProbe.Vulkan, RuntimeProbe.ExeName),
            Path.Combine(AppContext.BaseDirectory, "engine", RuntimeProbe.Cpu, RuntimeProbe.ExeName),
            llamaCuda.Resolve()?.ExePath ?? "",
        };
        var supervisors = new Dictionary<string, IEngineSupervisor>(StringComparer.Ordinal)
        {
            [ModelKinds.Chat] = CreateSupervisor(ModelKinds.Chat, () => shell?.IdleUnloadFor(ModelKinds.Chat), llamaCuda, engineLog),
            [ModelKinds.Embedding] = CreateSupervisor(ModelKinds.Embedding, () => shell?.IdleUnloadFor(ModelKinds.Embedding), llamaCuda, engineLog),
            // The second chat engine: a second llama-server process (own port, own Job object) that only a device with Model control fills.
            [ModelSlots.Second(ModelKinds.Chat)] = CreateSupervisor(ModelSlots.Second(ModelKinds.Chat),
                () => shell?.IdleUnloadFor(ModelSlots.Second(ModelKinds.Chat)), llamaCuda, engineLog),
        };
        var catalogue = () => CatalogueSource.Load(AppContext.BaseDirectory, Environment.GetEnvironmentVariable);
        var ffmpeg = new FfmpegRunner(new FfmpegRunnerOptions
        {
            ExePath = Path.Combine(AppContext.BaseDirectory, "engine", "ffmpeg", "ffmpeg.exe"),
            Log = line => Trace.WriteLine("Portal AI Host: " + line),
        });
        var vision = CreateVision(ffmpeg);
        var visionAddon = CreateVisionAddon();
        try
        {
            shell = await HostShell.StartAsync(new HostShellOptions
            {
                Paths = paths,
                Supervisors = supervisors,
                EngineFiles = () => [.. new[] { RuntimeProbe.Cpu, RuntimeProbe.Vulkan }.Select(f =>
                    new EngineFileStatus(f, File.Exists(Path.Combine(AppContext.BaseDirectory, "engine", f, RuntimeProbe.ExeName))))],
                KeyProtector = new DpapiHostKeyProtector(),
                SecretProtector = new DpapiSecretProtector(),
                BackendKeyProtector = new DpapiBackendKeyProtector(),
                CallerResolver = new WindowsCallerIdentityResolver(),
                CreateVoice = CreateVoice,
                EngineLog = engineLog.WriteLine,
                Hardware = new CachingHardwareProbe(
                    new WindowsHardwareProbe(),
                    memoryTtl: TimeSpan.FromSeconds(5),
                    cachePath: Path.Combine(paths.DataRoot, CachingHardwareProbe.CacheFileName),
                    diskTtl: TimeSpan.FromHours(24),
                    stampProvider: WindowsHardwareProbe.ReadEnvironmentStamp,
                    probeVersion: typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"),
                UsageProbe = new ProcessUsageProbe(),
                EaseOffSensors = new EaseOffSensors(),
                OvernightSleepBlocker = new PowerRequestSleepBlocker(),
                IdleTime = new Win32IdleTimeProvider(),
                OpenStoreReporting = settings => OpenStore(paths, settings), // Only after the single-instance lock is held.
                OpenPreviousStores = OpenPreviousStores,
                LoadCatalogue = catalogue,
                EngineManifest = engineManifest,
                EngineHttp = Http.Value,
                CreateDownloader = store => new ModelDownloader(Http.Value, store, options: null, sleep: new PowerRequestSleepBlocker()),
                HostVersion = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
                MediaTools = ffmpeg,
                // engine\sdcpp\<flavour>\sd-cli.exe beside the host, present only when scripts\fetch-sdcpp.ps1 put it in the package.
                GenerationEngine = new SdCppEngine(new SdCppEngineOptions
                {
                    EngineRoot = Path.Combine(AppContext.BaseDirectory, "engine", "sdcpp"),
                    Cuda = sdCuda,
                    Log = line => Trace.WriteLine("Portal AI Host: " + line),
                    SmartAppControl = SmartAppControl,
                }),
                // engine\upscale\portal-upscale.exe beside the host, present only when scripts\build-upscale.ps1 built it into the package.
                Upscaler = new UpscaleHelperRunner(
                    Path.Combine(AppContext.BaseDirectory, "engine", "upscale", "portal-upscale.exe"),
                    smartAppControl: SmartAppControl),
                Captioner = visionAddon?.Captioner,
                Ocr = visionAddon?.Ocr,
                // Personal build only: the Python add-on named by PORTAL_MUSIC_ADDON. A packaged Host always gets null.
                MusicWorker = CreateMusicWorker(),
                FaceAnalyser = vision.Faces,
                VisionEmbedder = vision.Embedder,
                LlamaFeatures = () => ResolveLlamaFeatures(bundledEngineExes),
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            vision.Faces.Dispose();
            vision.Embedder.Dispose();
            await DisposeAllAsync(supervisors.Values).ConfigureAwait(false);
            await Console.Error.WriteLineAsync("Portal AI Host could not start: " + ex.GetType().Name).ConfigureAwait(false);
            return StartFailedExitCode;
        }

        if (shell is null)
        {
            // Another host owns this user's pipe: ask it to show its window, then leave.
            await DisposeAllAsync(supervisors.Values).ConfigureAwait(false);
            if (await ControlPipeServer.ProbeHolderAsync(paths.PipeName, TimeSpan.FromSeconds(1)).ConfigureAwait(false)
                is PipeHolder.OtherUser)
            {
                await Console.Error.WriteLineAsync("Portal AI Host cannot start: another Windows user holds its admin pipe.")
                    .ConfigureAwait(false);
                return PipeHeldByOtherUserExitCode;
            }

            try
            {
                await using var client = await ControlPipeClient.ConnectAsync(paths.PipeName, TimeSpan.FromSeconds(3))
                    .ConfigureAwait(false);
                if (launch == LaunchMode.Open)
                {
                    await client.ShowAsync(LaunchArgs.PageFor(args)).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or ControlPipeException or UnauthorizedAccessException)
            {
            }

            return 0;
        }

        if (!paths.TestMode)
        {
            CrashReporting.Start("host", typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
                ShouldStartCrashReporting(shell.Settings.LoadState, shell.Settings.Current), paths.DataRoot);
            shell.Settings.Changed += (_, s) => CrashReporting.SetEnabled(s.SendCrashReports);
        }

        // Warm up llama-server --help capabilities off the startup path after the pipe is already serving.
        Task.Run(() => LlamaCapabilitiesCache.Shared.WarmUpAsync(bundledEngineExes, engineLog, CancellationToken.None))
            .Observe("llama.capabilities_warmup");

        BackgroundTasks.OnBreadcrumb = static op => CrashReporting.AddOperationBreadcrumb(op);
        TaskScheduler.UnobservedTaskException += static (_, e) =>
        {
            e.SetObserved();
            var inner = e.Exception.Flatten().InnerException ?? e.Exception;
            CrashReporting.AddOperationBreadcrumb("unobserved_task:" + inner.GetType().Name);
        };

        shell.ShowRequested += (_, page) => OpenWindow(paths, page);
        if (launch == LaunchMode.Open && LaunchArgs.IsProtocol(args))
        {
            shell.RequestShow(LaunchArgs.PageFor(args));
        }
        // The hidden window always runs (test mode too) so shutdown, logoff, update and resume reach the host;
        // the icon itself only outside test mode unless asked for.
        var showIcon = !paths.TestMode || Environment.GetEnvironmentVariable(TrayInTestModeVariable) == "1";
        var allowTestInvoke = paths.TestMode && Environment.GetEnvironmentVariable(TrayInTestModeVariable) == "1";
        TrayIcon? tray = null;
        try
        {
            tray = TrayIcon.Start(tooltip: Portal.AiHost.Core.BuildFlavor.TrayTooltip("Portal AI Host"), showIcon: showIcon, allowTestInvoke: allowTestInvoke);
            tray.OpenRequested += (_, _) => shell.RequestShow(null);
            tray.PopupRequested += (_, at) =>
            {
                if (!shell.RequestTrayPopup(at.X, at.Y))
                {
                    OpenWindow(paths, null, trayPopup: at);
                }
            };
            tray.StopHostRequested += (_, _) => shell.RequestQuit(closeApp: false);
            tray.QuitRequested += (_, _) => shell.RequestQuit(closeApp: true);
            shell.TrayLabelsUpdated += (_, labels) => tray.SetLabels(labels.Open, labels.StopHost, labels.Exit);
            // Right-click menu: Open, Load or Unload the chat model (as the window's button), Stop host (keep window open), Exit.
            tray.ExtraMenu = () => shell.TrayModelActionNow() switch
            {
                "load" => [new TrayMenuEntry(shell.LoadModelTrayLabel, () => shell.TrayLoadOrUnloadAsync("load").Observe("tray.load"))],
                "unload" => [new TrayMenuEntry(shell.UnloadModelTrayLabel, () => shell.TrayLoadOrUnloadAsync("unload").Observe("tray.unload"))],
                _ => [],
            };
            if (!paths.TestMode)
            {
                // Notifications come from the tray icon: no extra identity, activator or manifest entry, and safe in NativeAOT.
                var notifyTray = tray;
                shell.ToastSink = r => notifyTray.ShowBalloon(r.Title, r.Body, r.Page);
                tray.BalloonClicked += (_, page) => shell.RequestShow(page);
            }

            tray.Resumed += (_, _) => shell.OnResumeAsync().Observe("host.resume");
            tray.SessionEnding += (_, _) => shell.StopForSessionEnd(SessionEndBudget);
        }
        catch (InvalidOperationException)
        {
            // No window station (for example a service session): the host still serves; quit comes over the pipe.
        }

        if (!paths.TestMode)
        {
            TrayIcon.RegisterForRestartAfterUpdate();
        }

        try
        {
            await shell.Completion.ConfigureAwait(false);
        }
        finally
        {
            tray?.Dispose();
        }

        return 0;
    }

    private static async Task DisposeAllAsync(IEnumerable<IEngineSupervisor> supervisors)
    {
        foreach (var s in supervisors)
        {
            try
            {
                await s.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
            }
        }
    }

    private static readonly Lazy<HttpClient> Http = new(() => new HttpClient { Timeout = Timeout.InfiniteTimeSpan });
    private static readonly ISmartAppControlProbe SmartAppControl = new WindowsSmartAppControlProbe();

    /// <summary>
    /// Face analysis and picture-and-text embedding share one helper: engine\vision\portal-vision.exe (built by
    /// scripts\build-vision.ps1, x64 only) runs the models in engine\vision-models (fetched by scripts\fetch-vision.ps1); the
    /// owner's own models may sit in PORTAL_CUSTOM_MODELS. Without the helper, ffmpeg or the models the routes answer
    /// engine_missing or model_not_installed.
    /// </summary>
    // Personal build only: the Python add-on named by PORTAL_VISION_ADDON (caption and OCR). A packaged Host gets null.
    private static Portal.AiHost.Core.Vision.VisionAddon? CreateVisionAddon() =>
        Portal.AiHost.Core.Vision.VisionAddonLocator.Folder(HostPaths.IsPackaged, Environment.GetEnvironmentVariable) is { } root
            ? new Portal.AiHost.Core.Vision.VisionAddon(
                new Portal.AiHost.Core.Vision.VisionAddonInstall(root,
                    Portal.AiHost.Core.Vision.VisionAddonLocator.CustomModels(HostPaths.IsPackaged, Environment.GetEnvironmentVariable),
                    line => Trace.WriteLine("Portal AI Host: " + line)),
                new Portal.AiHost.Core.Vision.VisionAddonOptions
                {
                    Log = line => Trace.WriteLine("Portal AI Host: " + line),
                    Contain = process =>
                    {
                        var job = new JobObject();
                        job.Assign(process);
                        return job;
                    },
                })
            : null;

    private static Portal.AiHost.Core.Music.IMusicWorker? CreateMusicWorker() =>
        Portal.AiHost.Core.Music.MusicAddon.Resolve(HostPaths.IsPackaged, Environment.GetEnvironmentVariable, (root, custom) =>
            new Portal.AiHost.Core.Music.AddonMusicWorker(
                new Portal.AiHost.Core.Music.MusicAddonInstall(root, custom, line => Trace.WriteLine("Portal AI Host: " + line)),
                new Portal.AiHost.Core.Music.AddonMusicWorkerOptions
                {
                    Log = line => Trace.WriteLine("Portal AI Host: " + line),
                    Contain = process =>
                    {
                        var job = new JobObject();
                        job.Assign(process);
                        return job;
                    },
                }));

    private static (FaceAnalyser Faces, VisionEmbedder Embedder) CreateVision(FfmpegRunner ffmpeg)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "engine", "vision", "portal-vision.exe");
        var helper = new VisionHelper(exe, device: "dml", smartAppControl: SmartAppControl);
        var models = new VisionModelRegistry(Path.Combine(AppContext.BaseDirectory, "engine", "vision-models"),
            VisionModelRegistry.CustomFolderFromEnvironment(Environment.GetEnvironmentVariable),
            line => Trace.WriteLine("Portal AI Host: " + line));
        var decoder = new FfmpegPictureDecoder(ffmpeg);
        var faces = new FaceAnalyser(new FaceAnalyserOptions
        {
            Models = models,
            Decoder = decoder,
            Runner = helper,
            RunnerPresent = () => File.Exists(exe),
            StopRunner = helper.Stop,
            Log = line => Trace.WriteLine("Portal AI Host: " + line),
        });
        var embedder = new VisionEmbedder(new VisionEmbedderOptions
        {
            Models = models,
            Decoder = decoder,
            Runner = helper,
            RunnerPresent = () => File.Exists(exe),
            Log = line => Trace.WriteLine("Portal AI Host: " + line),
        });
        return (faces, embedder);
    }

    /// <summary>The voice feature: library and speech jobs under the data root, a supervised voice helper, and ffmpeg for MP3 samples. The helper and models are fetched separately; without them the capability reports false.</summary>
    /// <summary>The pinned engine downloads that ship beside the host; an empty list when there is none or it is unreadable.</summary>
    private static IReadOnlyList<Portal.AiHost.Engine.Flavours.FlavourEntry> LoadEngineManifest()
    {
        var path = Portal.AiHost.Engine.Flavours.FlavourManifest.PackagedPath(AppContext.BaseDirectory);
        try
        {
            return File.Exists(path) ? Portal.AiHost.Engine.Flavours.FlavourManifest.Load(path) : [];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static VoiceService CreateVoice(string dataRoot, HardwareProfile? hardware)
    {
        var engineDir = Path.Combine(AppContext.BaseDirectory, "engine");
        // Models shipped in the package (engine\voice\models) win; otherwise the host's own voice-models folder.
        var packagedModels = Path.Combine(engineDir, "voice", "models");
        var options = new VoiceEngineOptions
        {
            ExePath = Path.Combine(engineDir, "voice", "portal-voice-server.exe"),
            ModelRoot = Directory.Exists(packagedModels) ? packagedModels : Path.Combine(dataRoot, "voice-models"),
        };
        var supervisor = new EngineSupervisor(ModelKinds.Voice, new VoiceServerAdapter(), new EngineSupervisorOptions
        {
            ResolveBinary = (_, _) => new EngineBinary(RuntimeProbe.Cpu, options.ExePath),
            LoadTimeout = TimeSpan.FromSeconds(120),
            IdleUnloadAfter = TimeSpan.FromMinutes(5),
            SmartAppControl = SmartAppControl,
            Log = line => Trace.WriteLine("Portal AI Host: " + line),
        });
        return new VoiceService(
            new VoiceServiceOptions
            {
                VoicesDirectory = Path.Combine(dataRoot, "voices"),
                OutputDirectory = Path.Combine(dataRoot, "speech-output"),
                Limits = VoiceLimits.ForHardware(hardware),
                EstimatesPath = Path.Combine(dataRoot, "voice-estimates.json"),
            },
            new VoiceEngineClient(supervisor, options),
            new FfmpegAudioDecoder(Path.Combine(engineDir, "ffmpeg", "ffmpeg.exe")),
            owned: supervisor);
    }

    private static EngineSupervisor CreateSupervisor(string kind, Func<TimeSpan?> idle,
        Portal.AiHost.Engine.Flavours.CudaFlavourResolver cuda, EngineLogWriter engineLog) => new(kind, new LlamaServerAdapter(),
        new EngineSupervisorOptions
        {
            IdleUnloadPolicy = idle,
            Marks = cuda.Marks,
            EngineTag = cuda.EngineTag,
            CudaDriverVersion = cuda.DriverVersion,
            SmartAppControl = SmartAppControl,
            Log = line => Trace.WriteLine("Portal AI Host: " + line),
            EngineLog = engineLog,
            ResolveBinary = (spec, cpu) =>
            {
                var pref = spec.PreferredBackend;
                if (cpu || string.Equals(pref, RuntimeProbe.Cpu, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(spec.Placement.Backend, RuntimeProbe.Cpu, StringComparison.OrdinalIgnoreCase))
                {
                    return new EngineBinary(RuntimeProbe.Cpu, Path.Combine(AppContext.BaseDirectory, "engine", RuntimeProbe.Cpu, RuntimeProbe.ExeName));
                }

                // Explicit Vulkan override skips CUDA; auto/cuda uses CUDA first when available, else Vulkan.
                if (!string.Equals(pref, RuntimeProbe.Vulkan, StringComparison.OrdinalIgnoreCase) && cuda.Resolve() is { } c)
                {
                    return new EngineBinary(RuntimeProbe.Cuda, c.ExePath, c.CudartFolder);
                }

                return new EngineBinary(RuntimeProbe.Vulkan, Path.Combine(AppContext.BaseDirectory, "engine", RuntimeProbe.Vulkan, RuntimeProbe.ExeName));
            },
        });

    private static LlamaEngineFeatureCapabilities? ResolveLlamaFeatures(IReadOnlyList<string> engineExes)
    {
        foreach (var exe in engineExes)
        {
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                continue;
            }

            var caps = LlamaCapabilitiesCache.Shared.GetCapabilitiesAsync(exe, CancellationToken.None).GetAwaiter().GetResult();
            if (caps is not null)
            {
                return caps.ToFeatureCapabilities();
            }
        }

        return null;
    }

    /// <summary>Folder name the host creates (and marks) inside a models folder the user picked.</summary>
    public const string StoreFolderName = ModelStore.UserFolderName;

    /// <summary>
    /// The store folder: the default LocalState\models, or a marked subfolder of the folder chosen in settings.
    /// A test run never leaves its test root. Changing the folder never moves or deletes the old store.
    /// </summary>
    internal static string StoreFolderFor(HostPaths paths, HostSettings settings)
    {
        var fallback = Path.Combine(paths.DataRoot, "models");
        if (settings.ModelsFolder is not { Length: > 0 } chosen || !Path.IsPathFullyQualified(chosen))
        {
            return fallback;
        }

        var folder = Path.GetFullPath(ModelStore.StoreFolderIn(chosen));
        if (paths.TestMode && !folder.StartsWith(Path.GetFullPath(paths.DataRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return fallback;
        }

        return folder;
    }

    /// <summary>
    /// Opens the store. The default folder is created when missing; a chosen folder gets the same checks as a
    /// new store (parent must exist, no FAT32) and an existing unmarked or damaged folder is refused, never adopted.
    /// A refusal is reported (status store_problem) and downloads stay off.
    /// </summary>
    private static StoreOpenResult OpenStore(HostPaths paths, HostSettings settings)
    {
        var folder = StoreFolderFor(paths, settings);
        try
        {
            var isDefault = string.Equals(folder, Path.Combine(paths.DataRoot, "models"), StringComparison.OrdinalIgnoreCase);
            return new(OpenWithLockRetry(
                () => isDefault ? ModelStore.OpenOrCreate(folder) : ModelStore.OpenOrCreateInParent(settings.ModelsFolder!),
                TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(250)), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return new(null, $"The models folder '{folder}' could not be used: {ex.Message}");
        }
    }

    /// <summary>
    /// Opens a store, retrying for up to <paramref name="maxWait"/> while another host that is shutting down still
    /// holds its lock. Any other refusal, and a lock that stays held, is reported as usual.
    /// </summary>
    internal static T OpenWithLockRetry<T>(Func<T> open, TimeSpan maxWait, TimeSpan step)
    {
        var until = DateTime.UtcNow + maxWait;
        while (true)
        {
            try
            {
                return open();
            }
            catch (StoreLockedException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(step);
            }
        }
    }

    /// <summary>Earlier models folders, opened only when they exist and carry the marker. Nothing is created.</summary>
    private static IReadOnlyList<IModelStore> OpenPreviousStores(HostSettings settings, IModelStore? current)
    {
        var stores = new List<IModelStore>();
        foreach (var path in settings.PreviousStoreFolders ?? [])
        {
            if (current is not null && string.Equals(Path.GetFullPath(path), current.Location.Path, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (Directory.Exists(path))
                {
                    // Looked at once and closed again: no lock is kept on an old (maybe external) drive.
                    using var opened = ModelStore.Open(path);
                    stores.Add(PreviousStoreSnapshot.Capture(opened));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Unmarked, damaged or unreadable: left alone and not listed.
            }
        }

        return stores;
    }

    internal static bool ShouldStartCrashReporting(Portal.AiHost.Core.Settings.SettingsLoadState loadState, HostSettings settings) =>
        loadState is Portal.AiHost.Core.Settings.SettingsLoadState.Defaults
            or Portal.AiHost.Core.Settings.SettingsLoadState.Loaded
            or Portal.AiHost.Core.Settings.SettingsLoadState.Migrated
        && settings.SendCrashReports;

    /// <summary>Starts the window next to this exe; never in test mode.</summary>
    private static void OpenWindow(HostPaths paths, string? page, (int X, int Y)? trayPopup = null)
    {
        if (paths.TestMode)
        {
            return;
        }

        var exe = new[] { "PortalAIHost.exe", "PortalAIHost.App.exe" }
            .SelectMany(n => new[] { Path.Combine(AppContext.BaseDirectory, n), Path.Combine(AppContext.BaseDirectory, "..", n) })
            .Select(Path.GetFullPath).FirstOrDefault(File.Exists);
        if (exe is null)
        {
            return;
        }

        try
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (trayPopup is { } at)
            {
                start.ArgumentList.Add(FormattableString.Invariant($"--tray-popup={at.X},{at.Y}"));
            }
            else if (page is not null)
            {
                start.ArgumentList.Add("--page=" + page);
            }

            using var _ = Process.Start(start);
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
