using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Portal.AiHost.Core.SmartHome;

public sealed record EvictionPlan(
    IReadOnlyList<RecordedClipRecord> ClipsToEvict,
    bool ProtectedCapReached,
    string? StorageAlertMessage);

public sealed record WriteProbeResult(
    bool Succeeded,
    string Message);

/// <summary>
/// Ownership-safe recording retention planner and write probe.
/// Never touches files outside the indexed portal-nvr subtree and never evicts protected/pinned clips.
/// </summary>
public static class RecordingRetentionPlanner
{
    public const string RecorderSubfolder = "portal-nvr";
    public const int DefaultRecycleRetentionDays = 30;

    /// <summary>
    /// Verifies that <paramref name="candidatePath"/> resolves canonically inside
    /// <c>&lt;rootPath&gt;/portal-nvr/</c>, is not a reparse point/symlink, and is present in the Recording Index.
    /// </summary>
    public static bool IsPathOwnedByRecorder(
        string rootPath,
        string candidatePath,
        IReadOnlySet<string> indexedRelativePaths)
    {
        if (string.IsNullOrWhiteSpace(rootPath) || string.IsNullOrWhiteSpace(candidatePath))
            return false;

        string fullRoot = Path.GetFullPath(Path.Combine(rootPath, RecorderSubfolder));
        if (!fullRoot.EndsWith(Path.DirectorySeparatorChar))
            fullRoot += Path.DirectorySeparatorChar;

        string fullCandidate = Path.GetFullPath(candidatePath);
        if (!fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            return false;

        if (File.Exists(fullCandidate))
        {
            var attrs = File.GetAttributes(fullCandidate);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                return false;
        }

        string relative = Path.GetRelativePath(fullRoot, fullCandidate).Replace('\\', '/');
        if (relative.StartsWith("..", StringComparison.Ordinal))
            return false;

        return indexedRelativePaths.Contains(relative);
    }

    /// <summary>
    /// Plans age-based and FIFO size-cap eviction for unprotected recorder clips.
    /// Protected/pinned clips are strictly excluded from eviction.
    /// </summary>
    public static EvictionPlan PlanAutoEviction(
        IReadOnlyList<RecordedClipRecord> clips,
        DateTimeOffset nowUtc,
        int retentionDays,
        long maxStorageBytes)
    {
        var active = clips.Where(c => !c.IsRecycled).ToList();
        var toEvict = new List<RecordedClipRecord>();
        var evictedIds = new HashSet<string>(StringComparer.Ordinal);

        var cutoff = nowUtc - TimeSpan.FromDays(Math.Max(1, retentionDays));

        // 1. Age-based expiry (unprotected clips only)
        foreach (var clip in active.Where(c => !c.IsProtected && c.CreatedUtc < cutoff)
                                   .OrderBy(c => c.CreatedUtc))
        {
            toEvict.Add(clip);
            evictedIds.Add(clip.ClipId);
        }

        // 2. Size-cap FIFO eviction (oldest unprotected clips first)
        long remainingBytes = active.Where(c => !evictedIds.Contains(c.ClipId))
                                    .Sum(c => Math.Max(0L, c.SizeBytes));

        if (maxStorageBytes > 0 && remainingBytes > maxStorageBytes)
        {
            var unprotectedCandidates = active
                .Where(c => !c.IsProtected && !evictedIds.Contains(c.ClipId))
                .OrderBy(c => c.CreatedUtc);

            foreach (var clip in unprotectedCandidates)
            {
                if (remainingBytes <= maxStorageBytes)
                    break;

                toEvict.Add(clip);
                evictedIds.Add(clip.ClipId);
                remainingBytes -= Math.Max(0L, clip.SizeBytes);
            }
        }

        bool protectedCapReached = maxStorageBytes > 0 && remainingBytes > maxStorageBytes;
        string? alert = protectedCapReached
            ? "Storage cap reached by protected clips — raise cap or unprotect clips"
            : null;

        return new EvictionPlan(toEvict, protectedCapReached, alert);
    }

    /// <summary>
    /// Returns recycled clips that have exceeded the 30-day app recycle bin retention window.
    /// </summary>
    public static IReadOnlyList<RecordedClipRecord> PlanRecycleBinPurge(
        IReadOnlyList<RecordedClipRecord> clips,
        DateTimeOffset nowUtc,
        int recycleRetentionDays = DefaultRecycleRetentionDays)
    {
        var cutoff = nowUtc - TimeSpan.FromDays(Math.Max(1, recycleRetentionDays));
        return clips
            .Where(c => c.IsRecycled && c.RecycledUtc is { } recycled && recycled < cutoff)
            .OrderBy(c => c.RecycledUtc)
            .ToList();
    }

    /// <summary>
    /// Non-destructive "Test write" probe: writes a uniquely named probe file, verifies read-back,
    /// and deletes only that exact probe file.
    /// </summary>
    public static WriteProbeResult ProbeWriteVerify(string targetDirectory)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
            return new WriteProbeResult(false, "Recording location is not configured.");

        if (!Directory.Exists(targetDirectory))
            return new WriteProbeResult(false, "Recording location does not exist or is unreachable.");

        string probeName = $".portal-write-test-{Guid.NewGuid():N}.tmp";
        string probePath = Path.Combine(targetDirectory, probeName);
        byte[] payload = Encoding.UTF8.GetBytes($"portal-nvr-probe:{probeName}");

        try
        {
            using (var fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(payload, 0, payload.Length);
                fs.Flush(flushToDisk: true);
            }

            byte[] readBack = File.ReadAllBytes(probePath);
            bool match = readBack.AsSpan().SequenceEqual(payload);
            return match
                ? new WriteProbeResult(true, "Write test succeeded.")
                : new WriteProbeResult(false, "Write test failed: read-back bytes did not match.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new WriteProbeResult(false, $"Write test failed: {ex.Message}");
        }
        finally
        {
            if (File.Exists(probePath))
            {
                try { File.Delete(probePath); } catch { /* best-effort cleanup of our own probe file */ }
            }
        }
    }
}
