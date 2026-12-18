namespace Portal.AiHost.Engine;

/// <summary>A single span synthesis request sent to a TTS backend during overdubbing.</summary>
public sealed record OverdubTtsRequest(
    string Text,
    string VoiceId,
    int SpanIndex,
    double? TargetDurationSeconds);

/// <summary>A synthesized audio clip returned by a TTS backend.</summary>
public sealed record OverdubSynthesizedClip(
    string AudioPath,
    double DurationSeconds);

/// <summary>Abstraction over the TTS backend (e.g. VoiceService / VoiceLibrary) for overdub span synthesis.</summary>
public interface IOverdubTtsBackend
{
    Task<OverdubSynthesizedClip> SynthesizeAsync(OverdubTtsRequest request, CancellationToken ct);
}

/// <summary>Abstraction over ffmpeg execution (e.g. <see cref="FfmpegRunner"/>) for splicing overdubbed audio.</summary>
public interface IOverdubAudioExecutor
{
    Task ExecuteAsync(IReadOnlyList<string> ffmpegArgs, string outputPath, CancellationToken ct);
}

/// <summary>Input for end-to-end transcript-diff overdubbing.</summary>
public sealed record OverdubRequest(
    string SourceAudioPath,
    double SourceDurationSeconds,
    IReadOnlyList<TimedWord> OriginalWords,
    string EditedText,
    string VoiceId,
    string? OutputDirectory = null,
    AudioSpliceOptions? SpliceOptions = null);

/// <summary>Result of an end-to-end overdub run.</summary>
public sealed record OverdubResult(
    bool HasChanges,
    string? OutputPath,
    TranscriptDiffPlan DiffPlan,
    AudioSplicePlan? SplicePlan,
    IReadOnlyList<string> FfmpegArgs,
    int SynthesizedSpanCount);

/// <summary>
/// Orchestrates end-to-end non-destructive overdubbing:
/// <see cref="TranscriptDiffPlanner"/> -&gt; TTS span synthesis -&gt; <see cref="AudioSpanSplicer"/> -&gt; unique output file.
/// Never overwrites or modifies the user's source media file.
/// </summary>
public static class OverdubOrchestrator
{
    public static async Task<OverdubResult> RunAsync(
        OverdubRequest request,
        IOverdubTtsBackend tts,
        IOverdubAudioExecutor executor,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tts);
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.VoiceId);

        var diffPlan = TranscriptDiffPlanner.Plan(
            request.OriginalWords,
            request.EditedText,
            request.SourceDurationSeconds);

        if (!diffPlan.HasChanges)
        {
            return new OverdubResult(
                HasChanges: false,
                OutputPath: null,
                DiffPlan: diffPlan,
                SplicePlan: null,
                FfmpegArgs: [],
                SynthesizedSpanCount: 0);
        }

        var spliceSpans = new List<AudioSpliceSpan>(diffPlan.Spans.Count);
        var synthesizedCount = 0;

        for (var i = 0; i < diffPlan.Spans.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var span = diffPlan.Spans[i];

            if (span.Kind == TranscriptEditKind.Delete)
            {
                spliceSpans.Add(new AudioSpliceSpan(span.StartSeconds, span.EndSeconds));
                continue;
            }

            var text = string.Join(' ', span.EditedWords);
            double? targetDuration = span.Kind == TranscriptEditKind.Replace && span.EndSeconds > span.StartSeconds
                ? span.EndSeconds - span.StartSeconds
                : null;

            var clip = await tts.SynthesizeAsync(
                new OverdubTtsRequest(text, request.VoiceId, i, targetDuration),
                ct).ConfigureAwait(false);

            synthesizedCount++;
            spliceSpans.Add(new AudioSpliceSpan(
                span.StartSeconds,
                span.EndSeconds,
                clip.AudioPath,
                clip.DurationSeconds));
        }

        var splicePlan = AudioSpanSplicer.BuildPlan(
            request.SourceAudioPath,
            request.SourceDurationSeconds,
            spliceSpans,
            request.SpliceOptions);

        var outputPath = AudioSpanSplicer.CreateUniqueOutputPath(
            request.SourceAudioPath,
            request.OutputDirectory,
            suffix: "-overdub");

        var ffmpegArgs = AudioSpanSplicer.BuildFfmpegArgs(splicePlan, outputPath, request.SpliceOptions);
        await executor.ExecuteAsync(ffmpegArgs, outputPath, ct).ConfigureAwait(false);

        return new OverdubResult(
            HasChanges: true,
            OutputPath: outputPath,
            DiffPlan: diffPlan,
            SplicePlan: splicePlan,
            FfmpegArgs: ffmpegArgs,
            SynthesizedSpanCount: synthesizedCount);
    }
}
