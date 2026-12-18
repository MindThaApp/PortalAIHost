using Portal.AiHost.Engine;

namespace Portal.AiHost.Engine.Tests;

public sealed class TranscriptDiffPlannerTests
{
    private static readonly TimedWord[] SampleWords =
    [
        new("Hello", 0.0, 0.4),
        new("world,", 0.5, 0.9),
        new("this", 1.0, 1.3),
        new("is", 1.4, 1.6),
        new("great.", 1.7, 2.2),
    ];

    [Fact]
    public void IdenticalTranscriptProducesNoChangesEvenWithCaseOrPunctuationDifferences()
    {
        var plan = TranscriptDiffPlanner.Plan(SampleWords, "hello world this is great");
        Assert.False(plan.HasChanges);
        Assert.Empty(plan.Spans);
    }

    [Fact]
    public void DetectsInsertAtStartMiddleAndEnd()
    {
        var startPlan = TranscriptDiffPlanner.Plan(SampleWords, "Well hello world this is great");
        var startSpan = Assert.Single(startPlan.Spans);
        Assert.Equal(TranscriptEditKind.Insert, startSpan.Kind);
        Assert.Equal(0.0, startSpan.StartSeconds, 3);
        Assert.Equal(0.0, startSpan.EndSeconds, 3);
        Assert.Equal(["Well"], startSpan.EditedWords);

        var midPlan = TranscriptDiffPlanner.Plan(SampleWords, "Hello world, really very this is great.");
        var midSpan = Assert.Single(midPlan.Spans);
        Assert.Equal(TranscriptEditKind.Insert, midSpan.Kind);
        Assert.Equal(0.95, midSpan.StartSeconds, 3);
        Assert.Equal(0.95, midSpan.EndSeconds, 3);
        Assert.Equal(["really", "very"], midSpan.EditedWords);

        var endPlan = TranscriptDiffPlanner.Plan(SampleWords, "Hello world, this is great today");
        var endSpan = Assert.Single(endPlan.Spans);
        Assert.Equal(TranscriptEditKind.Insert, endSpan.Kind);
        Assert.Equal(2.2, endSpan.StartSeconds, 3);
        Assert.Equal(2.2, endSpan.EndSeconds, 3);
        Assert.Equal(["today"], endSpan.EditedWords);
    }

    [Fact]
    public void DetectsDeleteSpanWithOriginalTimestamps()
    {
        var plan = TranscriptDiffPlanner.Plan(SampleWords, "Hello world, great.");
        Assert.True(plan.HasChanges);
        var span = Assert.Single(plan.Spans);
        Assert.Equal(TranscriptEditKind.Delete, span.Kind);
        Assert.Equal(1.0, span.StartSeconds, 3);
        Assert.Equal(1.6, span.EndSeconds, 3);
        Assert.Equal(2, span.OriginalWords.Count);
        Assert.Empty(span.EditedWords);
        Assert.Equal(2, span.OriginalStartIndex);
        Assert.Equal(4, span.OriginalEndIndex);
    }

    [Fact]
    public void DetectsReplaceSpanWithOriginalTimestampsAndNewWords()
    {
        var plan = TranscriptDiffPlanner.Plan(SampleWords, "Hello world, that was awesome.");
        Assert.True(plan.HasChanges);
        var span = Assert.Single(plan.Spans);
        Assert.Equal(TranscriptEditKind.Replace, span.Kind);
        Assert.Equal(1.0, span.StartSeconds, 3);
        Assert.Equal(2.2, span.EndSeconds, 3);
        Assert.Equal(3, span.OriginalWords.Count);
        Assert.Equal(["that", "was", "awesome."], span.EditedWords);
    }

    [Fact]
    public void DetectsMultipleDisjointEditsInOrder()
    {
        var plan = TranscriptDiffPlanner.Plan(SampleWords, "Hi world, this is truly great!");
        Assert.True(plan.HasChanges);
        Assert.Equal(2, plan.Spans.Count);

        Assert.Equal(TranscriptEditKind.Replace, plan.Spans[0].Kind);
        Assert.Equal(0.0, plan.Spans[0].StartSeconds, 3);
        Assert.Equal(0.4, plan.Spans[0].EndSeconds, 3);

        Assert.Equal(TranscriptEditKind.Insert, plan.Spans[1].Kind);
        Assert.Equal(1.65, plan.Spans[1].StartSeconds, 3);
        Assert.Equal(["truly"], plan.Spans[1].EditedWords);
    }

    [Fact]
    public void HandlesEmptyOriginalAndFullDelete()
    {
        var insertAll = TranscriptDiffPlanner.Plan([], "new words");
        var inserted = Assert.Single(insertAll.Spans);
        Assert.Equal(TranscriptEditKind.Insert, inserted.Kind);
        Assert.Equal(0.0, inserted.StartSeconds, 3);
        Assert.Equal(["new", "words"], inserted.EditedWords);

        var deleteAll = TranscriptDiffPlanner.Plan(SampleWords, "");
        var deleted = Assert.Single(deleteAll.Spans);
        Assert.Equal(TranscriptEditKind.Delete, deleted.Kind);
        Assert.Equal(0.0, deleted.StartSeconds, 3);
        Assert.Equal(2.2, deleted.EndSeconds, 3);
        Assert.Equal(SampleWords.Length, deleted.OriginalWords.Count);
    }

    [Fact]
    public void RejectsInvalidTimestamps()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TranscriptDiffPlanner.Plan([new TimedWord("bad", 1.5, 1.0)], "bad"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            TranscriptDiffPlanner.Plan([new TimedWord("neg", -0.1, 0.5)], "neg"));
    }
}

public sealed class AudioSpanSplicerTests
{
    private const string Source = @"C:\media\recording.wav";
    private const string PatchA = @"C:\media\patch_a.wav";
    private const string PatchB = @"C:\media\patch_b.wav";
    private const string OutputWav = @"C:\media\recording-edited.wav";

    private static string After(IReadOnlyList<string> args, string flag) =>
        args[args.ToList().IndexOf(flag) + 1];

    [Fact]
    public void DeleteSpanProducesTwoKeptSegmentsAndCrossfade()
    {
        var plan = AudioSpanSplicer.BuildPlan(
            Source,
            10.0,
            [new AudioSpliceSpan(3.0, 5.0)],
            new AudioSpliceOptions(CrossfadeSeconds: 0.04));

        Assert.Single(plan.InputPaths);
        Assert.Equal(2, plan.Segments.Count);
        Assert.Equal(new AudioSpliceSegment(0, 0.0, 3.0, 3.0), plan.Segments[0]);
        Assert.Equal(new AudioSpliceSegment(0, 5.0, 10.0, 5.0), plan.Segments[1]);
        Assert.Equal([0.04], plan.CrossfadesSeconds);
        Assert.Equal(7.96, plan.EstimatedDurationSeconds, 3);
    }

    [Fact]
    public void InsertAndReplaceSpansWireReplacementInputs()
    {
        var plan = AudioSpanSplicer.BuildPlan(
            Source,
            10.0,
            [
                new AudioSpliceSpan(2.0, 2.0, PatchA, 1.2),
                new AudioSpliceSpan(6.0, 7.5, PatchB, 1.0),
            ],
            new AudioSpliceOptions(CrossfadeSeconds: 0.03));

        Assert.Equal([Source, PatchA, PatchB], plan.InputPaths);
        Assert.Equal(5, plan.Segments.Count);
        Assert.Equal(0, plan.Segments[0].InputIndex);
        Assert.Equal(1, plan.Segments[1].InputIndex);
        Assert.Equal(0, plan.Segments[2].InputIndex);
        Assert.Equal(2, plan.Segments[3].InputIndex);
        Assert.Equal(0, plan.Segments[4].InputIndex);
        Assert.Equal(4, plan.CrossfadesSeconds.Count);
        Assert.Equal(2.0 + 1.2 + 4.0 + 1.0 + 2.5 - (4 * 0.03), plan.EstimatedDurationSeconds, 3);
    }

    [Fact]
    public void AdjacentAndOverlappingSpansDoNotDuplicateSourceAudio()
    {
        var plan = AudioSpanSplicer.BuildPlan(
            Source,
            10.0,
            [
                new AudioSpliceSpan(2.0, 4.0, PatchA, 0.8),
                new AudioSpliceSpan(4.0, 5.0), // adjacent delete
                new AudioSpliceSpan(4.5, 6.5, PatchB, 0.9), // overlapping replace
            ],
            new AudioSpliceOptions(CrossfadeSeconds: 0.02));

        Assert.Equal(4, plan.Segments.Count);
        Assert.Equal(new AudioSpliceSegment(0, 0.0, 2.0, 2.0), plan.Segments[0]);
        Assert.Equal(new AudioSpliceSegment(1, 0.0, 0.8, 0.8), plan.Segments[1]);
        Assert.Equal(new AudioSpliceSegment(2, 0.0, 0.9, 0.9), plan.Segments[2]);
        Assert.Equal(new AudioSpliceSegment(0, 6.5, 10.0, 3.5), plan.Segments[3]);
    }

    [Fact]
    public void CrossfadeClampsToHalfShorterSegmentAndTinyValuesBecomeHardCuts()
    {
        var clamped = AudioSpanSplicer.BuildPlan(
            Source,
            5.0,
            [new AudioSpliceSpan(1.0, 1.0, PatchA, 0.1)],
            new AudioSpliceOptions(CrossfadeSeconds: 0.5));

        Assert.Equal(0.05, clamped.CrossfadesSeconds[0], 4);
        Assert.Equal(0.05, clamped.CrossfadesSeconds[1], 4);

        var cutPlan = AudioSpanSplicer.BuildPlan(
            Source,
            5.0,
            [new AudioSpliceSpan(2.0, 3.0)],
            new AudioSpliceOptions(CrossfadeSeconds: 0.001));

        Assert.Equal([0.0], cutPlan.CrossfadesSeconds);
        var args = AudioSpanSplicer.BuildFfmpegArgs(cutPlan, OutputWav);
        var graph = After(args, "-filter_complex");
        Assert.Contains("concat=n=2:v=0:a=1[aout]", graph);
        Assert.DoesNotContain("acrossfade", graph);
    }

    [Fact]
    public void BuildFfmpegArgsIncludesNonOverwriteFlagFiltergraphAndCodec()
    {
        var plan = AudioSpanSplicer.BuildPlan(
            Source,
            6.0,
            [new AudioSpliceSpan(2.0, 3.0, PatchA, 1.5)],
            new AudioSpliceOptions(CrossfadeSeconds: 0.03, SampleRate: 44100));

        var args = AudioSpanSplicer.BuildFfmpegArgs(plan, @"C:\media\out.flac", new AudioSpliceOptions(SampleRate: 44100));
        Assert.Contains("-n", args);
        Assert.Equal("file,pipe", After(args, "-protocol_whitelist"));
        Assert.Equal("[aout]", After(args, "-map"));
        Assert.Equal("flac", After(args, "-c:a"));
        Assert.Equal(@"C:\media\out.flac", args[^1]);

        var graph = After(args, "-filter_complex");
        Assert.Contains("aresample=44100", graph);
        Assert.Contains("[0:a]atrim=start=0:end=2", graph);
        Assert.Contains("[1:a]atrim=start=0:end=1.5", graph);
        Assert.Contains("[0:a]atrim=start=3:end=6", graph);
        Assert.Contains("acrossfade=d=0.03:c1=tri:c2=tri[m1]", graph);
        Assert.Contains("[m1][s2]acrossfade=d=0.03:c1=tri:c2=tri[aout]", graph);
    }

    [Fact]
    public void SingleSegmentPlanUsesAnullPassThrough()
    {
        var plan = AudioSpanSplicer.BuildPlan(Source, 4.0, []);
        var args = AudioSpanSplicer.BuildFfmpegArgs(plan, OutputWav);
        var graph = After(args, "-filter_complex");
        Assert.Contains("[s0]anull[aout]", graph);
        Assert.Equal("pcm_s16le", After(args, "-c:a"));
    }

    [Theory]
    [InlineData("relative.wav")]
    [InlineData("http://example.com/a.wav")]
    [InlineData("pipe:0")]
    public void RejectsNonLocalMediaPaths(string badPath)
    {
        Assert.Throws<ArgumentException>(() => AudioSpanSplicer.BuildPlan(badPath, 5.0, []));
        var plan = AudioSpanSplicer.BuildPlan(Source, 5.0, []);
        Assert.Throws<ArgumentException>(() => AudioSpanSplicer.BuildFfmpegArgs(plan, badPath));
    }

    [Fact]
    public void CreateUniqueOutputPathAvoidsCollisionsAndNeverReturnsSource()
    {
        var dir = Path.Combine(Path.GetTempPath(), "portal-splice-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "clip.wav");
            File.WriteAllBytes(src, [1, 2, 3]);

            var first = AudioSpanSplicer.CreateUniqueOutputPath(src);
            Assert.Equal(Path.Combine(dir, "clip-edited.wav"), first);
            Assert.NotEqual(src, first, StringComparer.OrdinalIgnoreCase);

            File.WriteAllBytes(first, [1, 2, 3]);
            var second = AudioSpanSplicer.CreateUniqueOutputPath(src);
            Assert.Equal(Path.Combine(dir, "clip-edited (2).wav"), second);

            File.WriteAllBytes(second, [1, 2, 3]);
            var third = AudioSpanSplicer.CreateUniqueOutputPath(src, suffix: "");
            Assert.Equal(Path.Combine(dir, "clip (2).wav"), third);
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
