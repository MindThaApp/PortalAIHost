using System.Text;
using System.Text.Json;

namespace Portal.AiHost.Core.Training;

/// <summary>
/// Append-only local JSONL audit log for LoRA training consent confirmations.
/// Stores strictly non-PII fields (never source paths, filenames, hashes, or captions).
/// </summary>
public sealed class ConsentAuditLog
{
    private readonly string _auditFilePath;
    private readonly Lock _gate = new();

    public ConsentAuditLog(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        _auditFilePath = Path.Combine(dataRoot, "training", "consent-audit.jsonl");
    }

    public string AuditFilePath => _auditFilePath;

    public void Append(string jobId, LoraTrainingPreset preset, int imageCount, int consentVersion = 1, DateTimeOffset? timestampUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        var entry = new ConsentAuditEntry
        {
            JobId = jobId,
            TimestampUtc = (timestampUtc ?? DateTimeOffset.UtcNow).ToString("O"),
            ConsentVersion = consentVersion,
            Preset = preset.ToString().ToLowerInvariant(),
            ImageCount = imageCount,
            Accepted = true,
        };

        var line = JsonSerializer.Serialize(entry, TrainingJsonContext.Default.ConsentAuditEntry);

        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_auditFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.AppendAllText(_auditFilePath, line + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
    }
}
