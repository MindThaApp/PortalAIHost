using System.Text.Json;
using System.Text.RegularExpressions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Discovery;

/// <summary>One model (single file or grouped split shards) found in place on disk (read-only).</summary>
public sealed record DiscoveredModelEntry(
    string FilePath,
    string DisplayName,
    string Kind,
    string Engine,
    long SizeBytes,
    string SourceApp,
    string? UnsupportedReason = null,
    IReadOnlyList<string>? ShardPaths = null);

public sealed record DiscoveryKnownLocation(string Path, string SourceApp);

public sealed record DiscoveryScanProgress(
    int ScannedDirectories,
    int FoundCount,
    string? CurrentLocation,
    double Fraction);

public sealed record DiscoveryScanResult(
    IReadOnlyList<DiscoveredModelEntry> Models,
    bool TimedOut,
    bool Cancelled);

public sealed class DiscoveryOptions
{
    public static readonly TimeSpan DefaultStartupTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultDeepScanTimeout = TimeSpan.FromSeconds(60);
    public const long DefaultDeepScanMinBytes = 100L * 1024 * 1024; // 100 MB

    public TimeSpan StartupTimeout { get; init; } = DefaultStartupTimeout;
    public TimeSpan DeepScanTimeout { get; init; } = DefaultDeepScanTimeout;
    public long DeepScanMinBytes { get; init; } = DefaultDeepScanMinBytes;

    /// <summary>Host's own store folder; files inside it are never registered as external discoveries.</summary>
    public string? ExcludeStoreRoot { get; init; }

    /// <summary>User-configured watched folders (Settings &gt; Models &gt; Other model folders).</summary>
    public IReadOnlyList<string> WatchedFolders { get; init; } = [];

    /// <summary>Optional override of known app locations (tests).</summary>
    public IReadOnlyList<DiscoveryKnownLocation>? KnownLocationsOverride { get; init; }
}

/// <summary>
/// Read-only scanner for local AI models across known apps, user-watched folders, and drives.
/// Never copies, moves, renames, deletes, or writes to any scanned file, and never hydrates
/// OneDrive/cloud placeholders (<see cref="FileAttributes.Offline"/>, <see cref="FileAttributes.ReparsePoint"/>,
/// <c>RecallOnOpen</c>, <c>RecallOnDataAccess</c>).
/// </summary>
public static partial class ModelDiscoveryScanner
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private const FileAttributes CloudOrLinkMask =
        FileAttributes.ReparsePoint | FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly HashSet<string> EmbeddingArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "bert", "nomic-bert", "nomic-bert-moe", "jina-bert-v2", "jina-bert-v3", "modern-bert", "neo-bert",
    };

    private static readonly HashSet<string> DiffusionArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "flux", "sd", "sd15", "sd2", "sd3", "sdxl", "wan", "lumina", "chroma", "hidream",
    };

    private static readonly HashSet<string> SkippedDriveDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows",
        "Program Files",
        "Program Files (x86)",
        "$Recycle.Bin",
        "System Volume Information",
        "Recovery",
        "PerfLogs",
        "$WinREAgent",
        "Config.Msi",
        "MSOCache",
        "node_modules",
        ".git",
    };

    private static readonly HashSet<string> PackagePrivateSubfolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "LocalState",
        "LocalCache",
        "RoamingState",
        "TempState",
        "SystemAppData",
        "AC",
        "AppData",
        "Settings",
    };

    /// <summary>
    /// True when <paramref name="path"/> points into another app's or MSIX/Store package's private folder
    /// (<c>WindowsApps</c>, <c>Packages\*\LocalState</c>, <c>LocalCache</c>, <c>RoamingState</c>, <c>TempState</c>, etc.),
    /// unless it lies inside <paramref name="ownAllowedRoot"/> (our own Host folder).
    /// </summary>
    public static bool IsCrossPackagePrivatePath(string? path, string? ownAllowedRoot = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(ownAllowedRoot))
        {
            try
            {
                var own = Path.GetFullPath(ownAllowedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(full, own, PathComparison)
                    || full.StartsWith(own + Path.DirectorySeparatorChar, PathComparison))
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        var segments = full.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length; i++)
        {
            if (string.Equals(segments[i], "WindowsApps", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(segments[i], "Packages", StringComparison.OrdinalIgnoreCase)
                && i + 2 < segments.Length
                && PackagePrivateSubfolders.Contains(segments[i + 2]))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsCloudOrLink(FileAttributes attrs) => (attrs & CloudOrLinkMask) != 0;

    internal static bool ShouldSkipDirectory(DirectoryInfo dir, bool isDriveScan, string? excludeStoreRoot)
    {
        var attrs = dir.Attributes;
        if (IsCloudOrLink(attrs))
        {
            return true;
        }

        if (IsCrossPackagePrivatePath(dir.FullName, excludeStoreRoot))
        {
            return true;
        }

        if (isDriveScan)
        {
            if ((attrs & FileAttributes.System) != 0)
            {
                return true;
            }

            if (SkippedDriveDirectories.Contains(dir.Name))
            {
                return true;
            }
        }

        if (!string.IsNullOrEmpty(excludeStoreRoot))
        {
            var full = Path.GetFullPath(dir.FullName).TrimEnd(Path.DirectorySeparatorChar);
            var store = Path.GetFullPath(excludeStoreRoot).TrimEnd(Path.DirectorySeparatorChar);
            if (string.Equals(full, store, PathComparison)
                || full.StartsWith(store + Path.DirectorySeparatorChar, PathComparison))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] KnownStorePackageFamilies =
    [
        "34458MindtheApp.PortalAIHost_24e29cj9741rt",
        "MindThaApp.PortalAIHost_PLACEHOLDER",
    ];

    /// <summary>Default well-known model folders on Windows for Ollama, LM Studio, Hugging Face, Jan, GPT4All, ComfyUI, and sibling Portal AI Host installs.</summary>
    public static IReadOnlyList<DiscoveryKnownLocation> DefaultKnownLocations(Func<string, string?>? getEnv = null)
    {
        getEnv ??= Environment.GetEnvironmentVariable;
        var userProfile = getEnv("USERPROFILE");
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        var localAppData = getEnv("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        var appData = getEnv("APPDATA");
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        var list = new List<DiscoveryKnownLocation>();
        var seenPaths = new HashSet<string>(PathComparer);
        void Add(string? root, string source, params string[] parts)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return;
            }

            try
            {
                var path = Path.GetFullPath(parts.Length == 0 ? root : Path.Combine([root, .. parts]));
                if (!IsCrossPackagePrivatePath(path) && seenPaths.Add(path))
                {
                    list.Add(new DiscoveryKnownLocation(path, source));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        Add(userProfile, DiscoverySources.Ollama, ".ollama", "models");
        Add(userProfile, DiscoverySources.LmStudio, ".lmstudio", "models");
        Add(userProfile, DiscoverySources.LmStudio, ".cache", "lm-studio", "models");
        Add(userProfile, DiscoverySources.HuggingFace, ".cache", "huggingface", "hub");
        Add(userProfile, DiscoverySources.Jan, "jan", "models");
        Add(appData, DiscoverySources.Jan, "Jan", "data", "models");
        Add(localAppData, DiscoverySources.Gpt4All, "nomic.ai", "GPT4All");
        Add(userProfile, DiscoverySources.Gpt4All, ".cache", "gpt4all");
        Add(userProfile, DiscoverySources.ComfyUi, "ComfyUI", "models");
        Add(userProfile, DiscoverySources.ComfyUi, "Documents", "ComfyUI", "models");
        Add(localAppData, DiscoverySources.ComfyUi, "ComfyUI", "models");
        Add(appData, DiscoverySources.ComfyUi, "ComfyUI", "models");

        AddSiblingHostLocations(localAppData, getEnv, Add);
        return list;
    }

    private static void AddSiblingHostLocations(
        string? localAppData,
        Func<string, string?> getEnv,
        Action<string?, string, string[]> add)
    {
        var localStates = new List<(string LocalState, string SourceApp)>();
        var seenLocalStates = new HashSet<string>(PathComparer);

        void QueueLocalState(string? localStatePath, string sourceApp)
        {
            if (string.IsNullOrWhiteSpace(localStatePath))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(localStatePath);
                if (seenLocalStates.Add(full))
                {
                    localStates.Add((full, sourceApp));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }
        }

        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var packagesRoot = Path.Combine(localAppData, "Packages");
            foreach (var pfn in KnownStorePackageFamilies)
            {
                QueueLocalState(Path.Combine(packagesRoot, pfn, "LocalState"), DiscoverySources.PortalStore);
            }

            try
            {
                if (Directory.Exists(packagesRoot))
                {
                    foreach (var dir in Directory.EnumerateDirectories(packagesRoot))
                    {
                        try
                        {
                            var name = Path.GetFileName(dir);
                            if (name.Contains("PortalAIHost", StringComparison.OrdinalIgnoreCase)
                                && !IsCloudOrLink(new DirectoryInfo(dir).Attributes))
                            {
                                QueueLocalState(Path.Combine(dir, "LocalState"), DiscoverySources.PortalStore);
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }

            QueueLocalState(Path.Combine(localAppData, "PortalAIHost-portable", "LocalState"), DiscoverySources.PortalPortable);
            QueueLocalState(Path.Combine(localAppData, "PortalAIHost", "LocalState"), DiscoverySources.PortalPortable);
        }

        var customPortableRoot = getEnv("PORTALAIHOST_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(customPortableRoot) && Path.IsPathFullyQualified(customPortableRoot))
        {
            QueueLocalState(Path.Combine(customPortableRoot, "LocalState"), DiscoverySources.PortalPortable);
        }

        foreach (var (localState, sourceApp) in localStates)
        {
            // Never link into another package's private LocalState\models folder; only read settings.json
            // to discover user-configured folders outside Packages\*\LocalState.
            if (!IsCrossPackagePrivatePath(localState))
            {
                add(localState, sourceApp, ["models"]);
            }

            ReadHostSettingsLocations(Path.Combine(localState, "settings.json"), sourceApp, add);
        }
    }

    private static void ReadHostSettingsLocations(
        string settingsPath,
        string sourceApp,
        Action<string?, string, string[]> add)
    {
        try
        {
            if (!File.Exists(settingsPath))
            {
                return;
            }

            using var fs = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            var settings = root.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object
                ? s
                : root;

            if (TryGetString(settings, "models_folder", "ModelsFolder") is { Length: > 0 } modelsFolder
                && Path.IsPathFullyQualified(modelsFolder))
            {
                add(modelsFolder, sourceApp, [HostFolders.ModelsSubfolder]);
                if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(modelsFolder)),
                        HostFolders.ModelsSubfolder, StringComparison.OrdinalIgnoreCase))
                {
                    add(modelsFolder, sourceApp, []);
                }
            }

            AddFolderArray(settings, "previous_store_folders", "PreviousStoreFolders", sourceApp, add);
            AddFolderArray(settings, "watched_model_folders", "WatchedModelFolders", DiscoverySources.Watched, add);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
        }
    }

    private static string? TryGetString(JsonElement obj, string snakeName, string pascalName)
    {
        if (obj.TryGetProperty(snakeName, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString();
        }

        if (obj.TryGetProperty(pascalName, out var v2) && v2.ValueKind == JsonValueKind.String)
        {
            return v2.GetString();
        }

        return null;
    }

    private static void AddFolderArray(
        JsonElement obj,
        string snakeName,
        string pascalName,
        string sourceApp,
        Action<string?, string, string[]> add)
    {
        if (!obj.TryGetProperty(snakeName, out var arr) && !obj.TryGetProperty(pascalName, out arr))
        {
            return;
        }

        if (arr.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } folder
                && Path.IsPathFullyQualified(folder))
            {
                add(folder, sourceApp, []);
            }
        }
    }

    /// <summary>
    /// Scans known app locations and watched folders with a hard time limit (default 3 s).
    /// Cancels cleanly at the limit and returns whatever was found so far.
    /// </summary>
    public static Task<DiscoveryScanResult> ScanKnownLocationsAsync(
        DiscoveryOptions options,
        IProgress<DiscoveryScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() => ScanKnownLocationsCore(options, progress, ct), CancellationToken.None);
    }

    private static DiscoveryScanResult ScanKnownLocationsCore(
        DiscoveryOptions options,
        IProgress<DiscoveryScanProgress>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (options.StartupTimeout > TimeSpan.Zero && options.StartupTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(options.StartupTimeout);
        }

        var token = timeoutCts.Token;
        var results = new List<DiscoveredModelEntry>();
        var splitCandidates = new List<SplitCandidate>();
        var seen = new HashSet<string>(PathComparer);
        var scannedDirs = 0;

        var locations = new List<DiscoveryKnownLocation>();
        // User-watched folders always take priority over well-known app locations.
        foreach (var watched in options.WatchedFolders)
        {
            if (!string.IsNullOrWhiteSpace(watched) && !IsCrossPackagePrivatePath(watched, options.ExcludeStoreRoot))
            {
                locations.Add(new DiscoveryKnownLocation(watched, DiscoverySources.Watched));
            }
        }

        foreach (var loc in options.KnownLocationsOverride ?? DefaultKnownLocations())
        {
            if (!IsCrossPackagePrivatePath(loc.Path, options.ExcludeStoreRoot))
            {
                locations.Add(loc);
            }
        }

        foreach (var loc in locations)
        {
            if (token.IsCancellationRequested)
            {
                break;
            }

            try
            {
                if (!Directory.Exists(loc.Path))
                {
                    continue;
                }

                if (loc.SourceApp == DiscoverySources.Ollama || LooksLikeOllamaModelsFolder(loc.Path))
                {
                    foreach (var entry in OllamaManifestParser.Scan(loc.Path, token))
                    {
                        if (seen.Add(entry.FilePath))
                        {
                            results.Add(entry);
                        }
                    }

                    scannedDirs++;
                    progress?.Report(new DiscoveryScanProgress(scannedDirs, results.Count, loc.Path, 0.5));
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                continue;
            }

            ScanDirectoryTree(
                loc.Path,
                loc.SourceApp,
                minBytes: 0,
                isDriveScan: false,
                options.ExcludeStoreRoot,
                results,
                splitCandidates,
                seen,
                ref scannedDirs,
                progress,
                startTick: Environment.TickCount64,
                totalBudget: options.StartupTimeout,
                token);
        }

        FinalizeSplitCandidates(splitCandidates, minBytes: 0, results);

        var timedOut = timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested;
        return new DiscoveryScanResult(results, timedOut, ct.IsCancellationRequested);
    }

    /// <summary>
    /// Scans a single user-picked folder (no minimum size filter, supports both Ollama roots and standard folders).
    /// </summary>
    public static Task<DiscoveryScanResult> ScanFolderAsync(
        string folder,
        string sourceApp = DiscoverySources.Watched,
        string? excludeStoreRoot = null,
        IProgress<DiscoveryScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)
                || IsCrossPackagePrivatePath(folder, excludeStoreRoot))
            {
                return new DiscoveryScanResult([], TimedOut: false, Cancelled: ct.IsCancellationRequested);
            }

            var results = new List<DiscoveredModelEntry>();
            var splitCandidates = new List<SplitCandidate>();
            var seen = new HashSet<string>(PathComparer);
            var scannedDirs = 0;
            if (LooksLikeOllamaModelsFolder(folder))
            {
                foreach (var entry in OllamaManifestParser.Scan(folder, ct))
                {
                    if (seen.Add(entry.FilePath))
                    {
                        results.Add(entry);
                    }
                }
            }
            else
            {
                ScanDirectoryTree(
                    folder,
                    sourceApp,
                    minBytes: 0,
                    isDriveScan: false,
                    excludeStoreRoot,
                    results,
                    splitCandidates,
                    seen,
                    ref scannedDirs,
                    progress,
                    startTick: Environment.TickCount64,
                    totalBudget: DiscoveryOptions.DefaultDeepScanTimeout,
                    ct);
                FinalizeSplitCandidates(splitCandidates, minBytes: 0, results);
            }

            return new DiscoveryScanResult(results, TimedOut: false, Cancelled: ct.IsCancellationRequested);
        }, CancellationToken.None);
    }

    /// <summary>
    /// Deep drive scan for <c>.gguf</c> and <c>.safetensors</c> files of at least 100 MB (default),
    /// skipping Windows, Program Files, $Recycle.Bin, system folders, and cloud placeholders.
    /// Enforces a hard 60 s limit and surfaces everything found so far on timeout or cancel.
    /// </summary>
    public static Task<DiscoveryScanResult> ScanDrivesAsync(
        DiscoveryOptions options,
        IReadOnlyList<string>? rootsOverride = null,
        IProgress<DiscoveryScanProgress>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Task.Run(() => ScanDrivesCore(options, rootsOverride, progress, ct), CancellationToken.None);
    }

    private static DiscoveryScanResult ScanDrivesCore(
        DiscoveryOptions options,
        IReadOnlyList<string>? rootsOverride,
        IProgress<DiscoveryScanProgress>? progress,
        CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (options.DeepScanTimeout > TimeSpan.Zero && options.DeepScanTimeout != Timeout.InfiniteTimeSpan)
        {
            timeoutCts.CancelAfter(options.DeepScanTimeout);
        }

        var token = timeoutCts.Token;
        var results = new List<DiscoveredModelEntry>();
        var splitCandidates = new List<SplitCandidate>();
        var seen = new HashSet<string>(PathComparer);
        var scannedDirs = 0;
        var startTick = Environment.TickCount64;

        var roots = rootsOverride ?? DefaultScanRoots();
        foreach (var root in roots)
        {
            if (token.IsCancellationRequested)
            {
                break;
            }

            if (!Directory.Exists(root))
            {
                continue;
            }

            ScanDirectoryTree(
                root,
                DiscoverySources.DriveScan,
                options.DeepScanMinBytes,
                isDriveScan: true,
                options.ExcludeStoreRoot,
                results,
                splitCandidates,
                seen,
                ref scannedDirs,
                progress,
                startTick,
                options.DeepScanTimeout,
                token);
        }

        FinalizeSplitCandidates(splitCandidates, options.DeepScanMinBytes, results);

        var timedOut = timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested;
        return new DiscoveryScanResult(results, timedOut, ct.IsCancellationRequested);
    }

    private static IReadOnlyList<string> DefaultScanRoots()
    {
        try
        {
            return DriveInfo.GetDrives()
                .Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable)
                .Select(d => d.RootDirectory.FullName)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool LooksLikeOllamaModelsFolder(string folder) =>
        Directory.Exists(Path.Combine(folder, "manifests")) && Directory.Exists(Path.Combine(folder, "blobs"));

    private static void ScanDirectoryTree(
        string root,
        string sourceApp,
        long minBytes,
        bool isDriveScan,
        string? excludeStoreRoot,
        List<DiscoveredModelEntry> results,
        List<SplitCandidate> splitCandidates,
        HashSet<string> seen,
        ref int scannedDirs,
        IProgress<DiscoveryScanProgress>? progress,
        long startTick,
        TimeSpan totalBudget,
        CancellationToken ct)
    {
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(root));
        var lastReportTick = Environment.TickCount64;

        while (stack.Count > 0 && !ct.IsCancellationRequested)
        {
            var current = stack.Pop();
            try
            {
                var currentInfo = new DirectoryInfo(current);
                if (!currentInfo.Exists || ShouldSkipDirectory(currentInfo, isDriveScan, excludeStoreRoot))
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                continue;
            }

            scannedDirs++;
            var now = Environment.TickCount64;
            if (progress is not null && now - lastReportTick >= 150)
            {
                lastReportTick = now;
                var budgetMs = Math.Max(1.0, totalBudget.TotalMilliseconds);
                var fraction = Math.Clamp((now - startTick) / budgetMs, 0.02, 0.99);
                progress.Report(new DiscoveryScanProgress(scannedDirs, results.Count, current, fraction));
            }

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                subDirs = [];
            }

            foreach (var sub in subDirs)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    var di = new DirectoryInfo(sub);
                    if (!ShouldSkipDirectory(di, isDriveScan, excludeStoreRoot))
                    {
                        stack.Push(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                if (!IsCandidateModelExtension(file))
                {
                    continue;
                }

                try
                {
                    var fi = new FileInfo(file);
                    if (!fi.Exists || IsCloudOrLink(fi.Attributes))
                    {
                        continue;
                    }

                    var full = Path.GetFullPath(file);
                    if (SplitGguf.TryParse(full, out var splitPart))
                    {
                        if (seen.Add(full))
                        {
                            splitCandidates.Add(new SplitCandidate(splitPart, full, fi.Length, sourceApp));
                        }

                        continue;
                    }

                    if (fi.Length < minBytes)
                    {
                        continue;
                    }

                    if (!seen.Add(full))
                    {
                        continue;
                    }

                    var inspected = InspectModelFile(full, fi.Length, sourceApp, displayNameOverride: null);
                    if (inspected is not null)
                    {
                        results.Add(inspected);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                }
            }
        }
    }

    internal static bool IsCandidateModelExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath);
        return string.Equals(ext, ".gguf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".safetensors", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSecondarySplitPart(string filePath) =>
        SplitGguf.TryParse(filePath, out var part) && part.PartIndex > 1;

    private sealed record SplitCandidate(SplitGgufPart Part, string FullPath, long SizeBytes, string SourceApp);

    private static void FinalizeSplitCandidates(
        List<SplitCandidate> candidates,
        long minBytes,
        List<DiscoveredModelEntry> results)
    {
        if (candidates.Count == 0)
        {
            return;
        }

        // First bucket shards living in the same directory with the same sequence key.
        var dirGroups = candidates
            .GroupBy(
                c => (Dir: c.Part.Directory.ToUpperInvariant(), Key: c.Part.SequenceKey))
            .Select(g => g.OrderBy(c => c.Part.PartIndex).ToList())
            .ToList();

        // Next merge cross-folder buckets for the same split sequence only when shard indices are disjoint.
        var mergedGroups = new List<(Dictionary<int, SplitCandidate> ByIndex, int TotalParts)>();
        foreach (var bucket in dirGroups)
        {
            var seqKey = bucket[0].Part.SequenceKey;
            var totalParts = bucket[0].Part.TotalParts;
            var indices = bucket.Select(c => c.Part.PartIndex).ToHashSet();

            var target = mergedGroups.FirstOrDefault(m =>
                m.TotalParts == totalParts &&
                string.Equals(m.ByIndex.Values.First().Part.SequenceKey, seqKey, StringComparison.OrdinalIgnoreCase) &&
                !indices.Overlaps(m.ByIndex.Keys) &&
                m.ByIndex.Count + indices.Count <= totalParts);

            if (target.ByIndex is null)
            {
                var dict = new Dictionary<int, SplitCandidate>();
                foreach (var item in bucket)
                {
                    dict.TryAdd(item.Part.PartIndex, item);
                }

                mergedGroups.Add((dict, totalParts));
            }
            else
            {
                foreach (var item in bucket)
                {
                    target.ByIndex.TryAdd(item.Part.PartIndex, item);
                }
            }
        }

        foreach (var (byIndex, _) in mergedGroups)
        {
            var ordered = byIndex.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
            var totalSize = ordered.Sum(c => c.SizeBytes);
            if (totalSize < minBytes)
            {
                continue;
            }

            var primary = byIndex.TryGetValue(1, out var partOne) ? partOne : ordered[0];
            var shardPaths = ordered.Select(c => c.FullPath).ToList();

            if (primary.Part.PartIndex != 1)
            {
                // Part 1 is missing so secondary shard lacks the GGUF header; still group into one model cleanly.
                results.Add(new DiscoveredModelEntry(
                    primary.FullPath,
                    primary.Part.Prefix,
                    ModelKinds.Chat,
                    EngineKinds.LlamaServer,
                    totalSize,
                    primary.SourceApp,
                    UnsupportedReason: null,
                    ShardPaths: shardPaths));
                continue;
            }

            var inspected = InspectModelFile(primary.FullPath, totalSize, primary.SourceApp, displayNameOverride: null, shardPaths: shardPaths);
            if (inspected is not null)
            {
                var displayName = string.Equals(
                        inspected.DisplayName,
                        Path.GetFileNameWithoutExtension(primary.FullPath),
                        StringComparison.OrdinalIgnoreCase)
                    ? primary.Part.Prefix
                    : inspected.DisplayName;
                results.Add(inspected with
                {
                    DisplayName = displayName,
                    SizeBytes = totalSize,
                    ShardPaths = shardPaths,
                });
            }
        }
    }

    /// <summary>
    /// Inspects one model file strictly read-only. Returns a supported or unsupported entry.
    /// </summary>
    public static DiscoveredModelEntry? InspectModelFile(
        string fullPath,
        long sizeBytes,
        string sourceApp,
        string? displayNameOverride,
        IReadOnlyList<string>? shardPaths = null)
    {
        var ext = Path.GetExtension(fullPath);
        if (string.Equals(ext, ".safetensors", StringComparison.OrdinalIgnoreCase))
        {
            var stem = displayNameOverride ?? Path.GetFileNameWithoutExtension(fullPath);
            return new DiscoveredModelEntry(
                fullPath,
                stem,
                ModelKinds.Chat,
                "",
                sizeBytes,
                sourceApp,
                DiscoveryUnsupportedReasons.Safetensors);
        }

        // GGUF file, or an Ollama sha256-* blob (which has no extension).
        var isGgufExt = string.Equals(ext, ".gguf", StringComparison.OrdinalIgnoreCase);
        var isOllamaBlob = sourceApp == DiscoverySources.Ollama && string.IsNullOrEmpty(ext);
        if (!isGgufExt && !isOllamaBlob)
        {
            return null;
        }

        try
        {
            var info = GgufReader.Read(fullPath);
            if (info.TensorCount == 0)
            {
                // Only the first file of a split model may carry no tensors; judge the whole set, not this file alone.
                var setReason = ValidateSplitSet(fullPath, info, shardPaths);
                if (setReason is not null)
                {
                    return new DiscoveredModelEntry(
                        fullPath,
                        displayNameOverride ?? Path.GetFileNameWithoutExtension(fullPath),
                        ModelKinds.Chat,
                        "",
                        sizeBytes,
                        sourceApp,
                        setReason);
                }
            }

            var arch = info.Architecture ?? "";
            if (DiffusionArchitectures.Contains(arch))
            {
                var name = displayNameOverride ?? info.Name ?? Path.GetFileNameWithoutExtension(fullPath);
                return new DiscoveredModelEntry(
                    fullPath,
                    name,
                    ModelKinds.Image,
                    "",
                    sizeBytes,
                    sourceApp,
                    DiscoveryUnsupportedReasons.DiffusionGguf);
            }

            var kind = EmbeddingArchitectures.Contains(arch) ? ModelKinds.Embedding : ModelKinds.Chat;
            var display = displayNameOverride
                ?? (!string.IsNullOrWhiteSpace(info.Name) ? info.Name : Path.GetFileNameWithoutExtension(fullPath));
            return new DiscoveredModelEntry(
                fullPath,
                display,
                kind,
                EngineKinds.LlamaServer,
                sizeBytes,
                sourceApp,
                UnsupportedReason: null);
        }
        catch (GgufFormatException)
        {
            var name = displayNameOverride ?? Path.GetFileNameWithoutExtension(fullPath);
            return new DiscoveredModelEntry(
                fullPath,
                name,
                ModelKinds.Chat,
                "",
                sizeBytes,
                sourceApp,
                isGgufExt ? DiscoveryUnsupportedReasons.CorruptGguf : DiscoveryUnsupportedReasons.UnsupportedFormat);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private const long MinPartBytes = 32;

    /// <summary>
    /// Validates a split model whose first file carries no tensors: every part must be present, readable, agree on the
    /// split layout and architecture, and together hold at least one tensor. Returns null when the set is usable, or the
    /// reason it is not. Read-only.
    /// </summary>
    internal static string? ValidateSplitSet(string firstPath, GgufInfo first, IReadOnlyList<string>? knownShards)
    {
        if (first.SplitCount is not > 1 or > 100_000)
        {
            return DiscoveryUnsupportedReasons.SplitInvalid;
        }

        var total = (int)first.SplitCount.Value;
        var byIndex = new Dictionary<int, string>();
        if (knownShards is not null)
        {
            foreach (var shard in knownShards)
            {
                if (SplitGguf.TryParse(shard, out var part))
                {
                    byIndex.TryAdd(part.PartIndex, shard);
                }
            }
        }
        else if (SplitGguf.FindSiblingShardsWithNearbyFolders(firstPath) is { } found)
        {
            foreach (var (index, shard) in found.ShardsByIndex)
            {
                byIndex.TryAdd(index, shard);
            }
        }

        byIndex[1] = firstPath;
        if (SplitGguf.TryParse(firstPath, out var firstPart) && firstPart.TotalParts != total)
        {
            return DiscoveryUnsupportedReasons.SplitInvalid;
        }

        for (var i = 2; i <= total; i++)
        {
            if (!byIndex.TryGetValue(i, out var path) || !File.Exists(path))
            {
                return DiscoveryUnsupportedReasons.SplitIncomplete;
            }
        }

        if (new FileInfo(firstPath).Length < MinPartBytes)
        {
            return DiscoveryUnsupportedReasons.SplitInvalid;
        }

        var tensors = first.TensorCount;
        for (var i = 2; i <= total; i++)
        {
            var path = byIndex[i];
            if (new FileInfo(path).Length < MinPartBytes)
            {
                return DiscoveryUnsupportedReasons.SplitInvalid;
            }

            GgufInfo part;
            try
            {
                part = GgufReader.Read(path, allowEmptySplitPart: true);
            }
            catch (GgufFormatException)
            {
                return DiscoveryUnsupportedReasons.CorruptGguf;
            }

            if ((part.SplitCount is not null && part.SplitCount != total)
                || (part.SplitNo is not null && part.SplitNo != i - 1)
                || (part.Architecture is not null && first.Architecture is not null
                    && !string.Equals(part.Architecture, first.Architecture, StringComparison.OrdinalIgnoreCase)))
            {
                return DiscoveryUnsupportedReasons.SplitInvalid;
            }

            tensors += part.TensorCount;
        }

        return tensors == 0 ? DiscoveryUnsupportedReasons.SplitInvalid : null;
    }

}
