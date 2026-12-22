using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Core.Training;

/// <summary>Pinned trainer artifact metadata used for fail-closed SHA-256 verification.</summary>
public sealed record PinnedTrainerArtifact(
    string Name,
    string Url,
    long ExpectedBytes,
    string Sha256Hex);

/// <summary>Outcome of verifying a staged or installed trainer artifact against its pinned SHA-256 digest.</summary>
public sealed record TrainerHashVerificationResult(
    bool Verified,
    string? ErrorCode = null,
    string? ActualSha256Hex = null,
    long ActualBytes = 0);

/// <summary>
/// Enforces fail-closed SHA-256 hash pinning for downloaded trainer artifacts, offline subprocess environment variables,
/// and crash-log scrubbing of training paths and captions.
/// </summary>
public static partial class TrainerManifestVerifier
{
    /// <summary>
    /// Offline and zero-telemetry environment variables forced on every trainer subprocess launch.
    /// </summary>
    public static IReadOnlyDictionary<string, string> OfflineEnvironmentVariables { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HF_HUB_OFFLINE"] = "1",
            ["TRANSFORMERS_OFFLINE"] = "1",
            ["DIFFUSERS_OFFLINE"] = "1",
            ["WANDB_MODE"] = "disabled",
            ["DO_NOT_TRACK"] = "1",
        };

    /// <summary>
    /// Verifies <paramref name="stagedFilePath"/> against <paramref name="expected"/> in constant time.
    /// On any mismatch, missing file, or invalid pin, deletes <paramref name="stagedFilePath"/> if
    /// <paramref name="deleteOnMismatch"/> is true and returns <see cref="LoraTrainingErrorCodes.TrainerHashMismatch"/>.
    /// </summary>
    public static async Task<TrainerHashVerificationResult> VerifyFileAsync(
        string stagedFilePath,
        PinnedTrainerArtifact expected,
        bool deleteOnMismatch = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (string.IsNullOrWhiteSpace(stagedFilePath) || !File.Exists(stagedFilePath))
        {
            return new TrainerHashVerificationResult(false, LoraTrainingErrorCodes.TrainerHashMismatch);
        }

        if (string.IsNullOrWhiteSpace(expected.Sha256Hex) || expected.ExpectedBytes <= 0)
        {
            TryDeleteStaged(stagedFilePath, deleteOnMismatch);
            return new TrainerHashVerificationResult(false, LoraTrainingErrorCodes.TrainerHashMismatch);
        }

        byte[] expectedBytes;
        try
        {
            expectedBytes = Convert.FromHexString(expected.Sha256Hex.Trim());
        }
        catch (FormatException)
        {
            TryDeleteStaged(stagedFilePath, deleteOnMismatch);
            return new TrainerHashVerificationResult(false, LoraTrainingErrorCodes.TrainerHashMismatch);
        }

        if (expectedBytes.Length != 32)
        {
            TryDeleteStaged(stagedFilePath, deleteOnMismatch);
            return new TrainerHashVerificationResult(false, LoraTrainingErrorCodes.TrainerHashMismatch);
        }

        long actualLength;
        byte[] actualHash;
        await using (var stream = new FileStream(stagedFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
        {
            actualLength = stream.Length;
            actualHash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        }

        var actualHex = Convert.ToHexStringLower(actualHash);
        var sizeOk = actualLength == expected.ExpectedBytes;
        var hashOk = CryptographicOperations.FixedTimeEquals(actualHash, expectedBytes);

        if (!sizeOk || !hashOk)
        {
            TryDeleteStaged(stagedFilePath, deleteOnMismatch);
            return new TrainerHashVerificationResult(
                Verified: false,
                ErrorCode: LoraTrainingErrorCodes.TrainerHashMismatch,
                ActualSha256Hex: actualHex,
                ActualBytes: actualLength);
        }

        return new TrainerHashVerificationResult(
            Verified: true,
            ErrorCode: null,
            ActualSha256Hex: actualHex,
            ActualBytes: actualLength);
    }

    /// <summary>
    /// Strips training source folder paths, workspace paths, and caption lines from diagnostic or crash log text.
    /// </summary>
    public static string ScrubTrainingSecrets(string? text, string? sourceFolder = null, string? workspaceRoot = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var scrubbed = text;
        if (!string.IsNullOrWhiteSpace(sourceFolder))
        {
            scrubbed = scrubbed.Replace(sourceFolder, "<redacted-source-folder>", StringComparison.OrdinalIgnoreCase);
            scrubbed = scrubbed.Replace(sourceFolder.Replace('\\', '/'), "<redacted-source-folder>", StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(workspaceRoot))
        {
            scrubbed = scrubbed.Replace(workspaceRoot, "<redacted-training-workspace>", StringComparison.OrdinalIgnoreCase);
            scrubbed = scrubbed.Replace(workspaceRoot.Replace('\\', '/'), "<redacted-training-workspace>", StringComparison.OrdinalIgnoreCase);
        }

        scrubbed = CaptionLineRegex().Replace(scrubbed, "caption=<redacted>");
        return CrashPrivacy.CrashReportRedactor.ForThisPc().Redact(scrubbed) ?? string.Empty;
    }

    private static void TryDeleteStaged(string path, bool deleteOnMismatch)
    {
        if (!deleteOnMismatch)
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    [GeneratedRegex(@"(?i)caption\s*[:=]\s*[^\r\n]+")]
    private static partial Regex CaptionLineRegex();
}
