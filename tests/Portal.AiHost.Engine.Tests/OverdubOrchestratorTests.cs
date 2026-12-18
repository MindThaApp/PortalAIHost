using Portal.AiHost.Engine;
using Xunit;

namespace Portal.AiHost.Engine.Tests;

public sealed class OverdubOrchestratorTests
{
    private sealed class FakeTtsBackend : IOverdubTtsBackend
    {
        public List<OverdubTtsRequest> Requests { get; } = [];

        public Task<OverdubSynthesizedClip> SynthesizeAsync(OverdubTtsRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            var path = $@"C:\temp\tts-span-{request.SpanIndex}.wav";
            var duration = Math.Max(0.4, request.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length * 0.35);
            return Task.FromResult(new OverdubSynthesizedClip(path, duration));
        }
    }

    private sealed class FakeAudioExecutor : IOverdubAudioExecutor
    {
        public int CallCount { get; private set; }
        public IReadOnlyList<string>? LastArgs { get; private set; }
        public string? LastOutputPath { get; private set; }

        public Task ExecuteAsync(IReadOnlyList<string> ffmpegArgs, string outputPath, CancellationToken ct)
        {
            CallCount++;
            LastArgs = ffmpegArgs;
            LastOutputPath = outputPath;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RunAsync_ReplaceAndDelete_SynthesizesOnlyChangedSpansAndBuildsSafeSplice()
    {
        var original = new[]
        {
            new TimedWord("Hello", 0.0, 0.5),
            new TimedWord("old", 0.5, 0.9),
            new TimedWord("world", 0.9, 1.4),
            new TimedWord("today", 1.4, 2.0),
        };

        var tts = new FakeTtsBackend();
        var executor = new FakeAudioExecutor();

        // Replace "old" -> "bright new", delete "today".
        var result = await OverdubOrchestrator.RunAsync(
            new OverdubRequest(
                SourceAudioPath: @"C:\media\take1.wav",
                SourceDurationSeconds: 2.0,
                OriginalWords: original,
                EditedText: "Hello bright new world",
                VoiceId: "voice-narrator"),
            tts,
            executor,
            TestContext.Current.CancellationToken);

        Assert.True(result.HasChanges);
        Assert.Equal(1, result.SynthesizedSpanCount);
        Assert.Single(tts.Requests);
        Assert.Equal("bright new", tts.Requests[0].Text);
        Assert.Equal("voice-narrator", tts.Requests[0].VoiceId);
        Assert.Equal(1, executor.CallCount);
        Assert.NotNull(result.OutputPath);
        Assert.NotEqual(@"C:\media\take1.wav", result.OutputPath);
        Assert.Contains("-n", result.FfmpegArgs);
        Assert.Contains("-filter_complex", result.FfmpegArgs);
    }

    [Fact]
    public async Task RunAsync_NoChanges_SkipsTtsAndFfmpeg()
    {
        var original = new[]
        {
            new TimedWord("Hello", 0.0, 0.5),
            new TimedWord("world", 0.5, 1.0),
        };

        var tts = new FakeTtsBackend();
        var executor = new FakeAudioExecutor();

        var result = await OverdubOrchestrator.RunAsync(
            new OverdubRequest(
                SourceAudioPath: @"C:\media\take1.wav",
                SourceDurationSeconds: 1.0,
                OriginalWords: original,
                EditedText: "Hello world",
                VoiceId: "voice-narrator"),
            tts,
            executor,
            TestContext.Current.CancellationToken);

        Assert.False(result.HasChanges);
        Assert.Null(result.OutputPath);
        Assert.Empty(tts.Requests);
        Assert.Equal(0, executor.CallCount);
    }

    [Fact]
    public async Task RunAsync_WhenDefaultOverdubPathExists_PicksUniqueNonOverwritingPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"overdub-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "clip.wav");
            var existing = Path.Combine(dir, "clip-overdub.wav");
            File.WriteAllBytes(source, [1, 2, 3]);
            File.WriteAllBytes(existing, [4, 5, 6]);

            var original = new[] { new TimedWord("Alpha", 0.0, 1.0) };
            var tts = new FakeTtsBackend();
            var executor = new FakeAudioExecutor();

            var result = await OverdubOrchestrator.RunAsync(
                new OverdubRequest(
                    SourceAudioPath: source,
                    SourceDurationSeconds: 1.0,
                    OriginalWords: original,
                    EditedText: "Beta",
                    VoiceId: "voice-1",
                    OutputDirectory: dir),
                tts,
                executor,
                TestContext.Current.CancellationToken);

            Assert.True(result.HasChanges);
            Assert.NotNull(result.OutputPath);
            Assert.NotEqual(source, result.OutputPath);
            Assert.NotEqual(existing, result.OutputPath);
            Assert.Equal([4, 5, 6], File.ReadAllBytes(existing));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
