using Portal.AiHost.Core.Generation;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>Edge cases of the host-owned generation output folder: guards, unique publishing, state marker, cleanup.</summary>
public sealed class GenerationOutputFolderEdgeTests : IDisposable
{
    private readonly TestRoot _root = new();

    public void Dispose() => _root.Dispose();

    private const string Job = "gen_0123456789abcdef0123456789abcdef";
    private const string Job2 = "gen_fedcba9876543210fedcba9876543210";
    private static readonly DateTimeOffset Created = new(2026, 11, 27, 14, 3, 22, TimeSpan.Zero);

    private GenerationOutputFolder NewFolder() => new(Path.Combine(_root.Path, "generated"));

    private static string WritePartial(string work, string ext, string content)
    {
        var path = GenerationOutputFolder.PartialPath(work, ext);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void ConstructorRejectsEmptyAndNullRoot()
    {
        Assert.Throws<ArgumentException>(() => new GenerationOutputFolder(""));
        Assert.Throws<ArgumentNullException>(() => new GenerationOutputFolder(null!));
    }

    [Fact]
    public void ConstructorCreatesTheRootAndMarkerAndKeepsAnExistingMarker()
    {
        var output = NewFolder();
        var marker = Path.Combine(output.Root, GenerationOutputFolder.MarkerName);
        Assert.True(File.Exists(marker));

        File.WriteAllText(marker, "custom");
        _ = NewFolder();
        Assert.Equal("custom", File.ReadAllText(marker));
    }

    [Fact]
    public void FinishedFolderMapsVideoToVideosAndEverythingElseToImages()
    {
        var output = NewFolder();
        Assert.Equal(Path.Combine(output.Root, "videos"), output.FinishedFolder("video"));
        Assert.Equal(Path.Combine(output.Root, "images"), output.FinishedFolder("image"));
        Assert.Equal(Path.Combine(output.Root, "images"), output.FinishedFolder("anything"));
        Assert.Equal(Path.Combine(output.Root, "images"), output.FinishedFolder("VIDEO"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("gen_")]
    [InlineData("gen_abc")]
    [InlineData("../gen_0123456789abcdef0123456789abcdef")]
    [InlineData("gen_0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("gen_0123456789abcdef0123456789abcdefg")]
    [InlineData("job_0123456789abcdef0123456789abcdef")]
    public void CreateWorkFolderRejectsBadJobIds(string id)
    {
        var output = NewFolder();
        Assert.Throws<ArgumentException>(() => output.CreateWorkFolder(id));
        Assert.False(Directory.Exists(output.WorkRoot) && Directory.EnumerateFileSystemEntries(output.WorkRoot).Any());
    }

    [Fact]
    public void CreateWorkFolderFailsForAReusedIdAndKeepsItsContent()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        File.WriteAllText(Path.Combine(work, "keep.txt"), "x");

        Assert.Throws<IOException>(() => output.CreateWorkFolder(Job));
        Assert.Equal("x", File.ReadAllText(Path.Combine(work, "keep.txt")));
    }

    [Fact]
    public void CreateWorkFolderFailsWhenAFileHasTheName()
    {
        var output = NewFolder();
        Directory.CreateDirectory(output.WorkRoot);
        File.WriteAllText(Path.Combine(output.WorkRoot, Job), "file");
        Assert.Throws<IOException>(() => output.CreateWorkFolder(Job));
    }

    [Fact]
    public void PublishRejectsFilesThatAreNotOwnedPartials()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var stray = Path.Combine(work, "notes.png");
        File.WriteAllText(stray, "x");
        var wrongExt = Path.Combine(work, "output.txt");
        File.WriteAllText(wrongExt, "x");
        var outside = Path.Combine(_root.Path, "output.png");
        File.WriteAllText(outside, "x");

        Assert.Throws<InvalidOperationException>(() => output.Publish(stray, "image", Job, Created));
        Assert.Throws<InvalidOperationException>(() => output.Publish(wrongExt, "image", Job, Created));
        Assert.Throws<InvalidOperationException>(() => output.Publish(outside, "image", Job, Created));
        Assert.True(File.Exists(stray));
        Assert.True(File.Exists(wrongExt));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void PublishRejectsABadJobIdAndKeepsThePartial()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var partial = WritePartial(work, ".png", "p");
        Assert.Throws<ArgumentException>(() => output.Publish(partial, "image", "bad", Created));
        Assert.True(File.Exists(partial));
    }

    [Fact]
    public void PublishPutsAVideoIntoVideosAndKeepsTheExtension()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var partial = WritePartial(work, ".mp4", "clip");

        var target = output.Publish(partial, "video", Job, Created);

        Assert.Equal(output.FinishedFolder("video"), Path.GetDirectoryName(target));
        Assert.EndsWith(".mp4", target, StringComparison.Ordinal);
        Assert.Contains(Job, Path.GetFileName(target), StringComparison.Ordinal);
        Assert.Equal("clip", File.ReadAllText(target));
        Assert.False(File.Exists(partial));
    }

    [Fact]
    public void PublishCountsUpThroughManyCollisionsWithoutTouchingEarlierFiles()
    {
        var output = NewFolder();
        var paths = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            var work = output.CreateWorkFolder(Job);
            var partial = WritePartial(work, ".png", "content" + i);
            paths.Add(output.Publish(partial, "image", Job, Created));
            Directory.Delete(work);
        }

        Assert.Equal(4, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.EndsWith(" (3).png", paths[2], StringComparison.Ordinal);
        Assert.EndsWith(" (4).png", paths[3], StringComparison.Ordinal);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("content" + i, File.ReadAllText(paths[i]));
        }
    }

    [Fact]
    public void PublishDoesNotReplaceAnUnrelatedExistingFileOfTheSameName()
    {
        var output = NewFolder();
        var folder = output.FinishedFolder("image");
        Directory.CreateDirectory(folder);
        var name = $"{Created.ToLocalTime():yyyyMMdd-HHmmss}-{Job}.png";
        File.WriteAllText(Path.Combine(folder, name), "someone elses");

        var work = output.CreateWorkFolder(Job);
        var target = output.Publish(WritePartial(work, ".png", "mine"), "image", Job, Created);

        Assert.NotEqual(Path.Combine(folder, name), target);
        Assert.Equal("someone elses", File.ReadAllText(Path.Combine(folder, name)));
        Assert.Equal("mine", File.ReadAllText(target));
    }

    [Fact]
    public void MarkStateRoundTripsAndReplacesThePreviousState()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        Assert.Null(GenerationOutputFolder.ReadState(work));

        output.MarkState(work, GenerationOutputFolder.StateRunning);
        Assert.Equal(GenerationOutputFolder.StateRunning, GenerationOutputFolder.ReadState(work));

        output.MarkState(work, GenerationOutputFolder.StateFinished);
        Assert.Equal(GenerationOutputFolder.StateFinished, GenerationOutputFolder.ReadState(work));
    }

    [Fact]
    public void ReadStateTrimsWhitespaceAndToleratesAMissingFolder()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        File.WriteAllText(Path.Combine(work, GenerationOutputFolder.StateName), "  failed \r\n");
        Assert.Equal("failed", GenerationOutputFolder.ReadState(work));
        Assert.Null(GenerationOutputFolder.ReadState(Path.Combine(_root.Path, "does-not-exist")));
    }

    [Fact]
    public void MarkStateRefusesAFolderOutsideTheWorkRoot()
    {
        var output = NewFolder();
        var elsewhere = Path.Combine(_root.Path, Job);
        Directory.CreateDirectory(elsewhere);
        Assert.Throws<InvalidOperationException>(() => output.MarkState(elsewhere, GenerationOutputFolder.StateRunning));
        Assert.False(File.Exists(Path.Combine(elsewhere, GenerationOutputFolder.StateName)));

        var badName = Path.Combine(output.WorkRoot, "not-a-job");
        Directory.CreateDirectory(badName);
        Assert.Throws<InvalidOperationException>(() => output.MarkState(badName, GenerationOutputFolder.StateRunning));
    }

    [Fact]
    public void WriteInitImageNeverOverwritesAndRejectsUnknownStems()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);

        var path = output.WriteInitImage(work, [1, 2, 3], ".png");
        Assert.Equal(Path.Combine(work, "init.png"), path);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));

        Assert.Throws<IOException>(() => output.WriteInitImage(work, [9], ".png"));
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(path));

        Assert.Throws<ArgumentException>(() => output.WriteInputImage(work, "evil", [1], ".png"));
        Assert.Throws<ArgumentException>(() => output.WriteInputImage(work, "..\\init", [1], ".png"));
        Assert.Throws<ArgumentException>(() => output.WriteInputImage(work, "ref123456", [1], ".png"));
    }

    [Fact]
    public void WriteInputImageAcceptsEndAndIndexedReferences()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        Assert.Equal(Path.Combine(work, "end.jpg"), output.WriteInputImage(work, GenerationOutputFolder.EndStem, [1], ".jpg"));
        Assert.Equal(Path.Combine(work, "ref3.png"), output.WriteInputImage(work, "ref3", [1], ".png"));
    }

    [Fact]
    public void WriteMaskImageIsWriteOnce()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var mask = output.WriteMaskImage(work, [7, 7]);
        Assert.Equal(Path.Combine(work, "mask.png"), mask);
        Assert.Throws<IOException>(() => output.WriteMaskImage(work, [1]));
        Assert.Equal(new byte[] { 7, 7 }, File.ReadAllBytes(mask));
    }

    [Fact]
    public void DeletePartialRemovesOnlyTheOwnedFile()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var partial = WritePartial(work, ".png", "p");
        var other = Path.Combine(work, "other.png");
        File.WriteAllText(other, "o");

        output.DeletePartial(partial);

        Assert.False(File.Exists(partial));
        Assert.True(File.Exists(other));
        Assert.Throws<InvalidOperationException>(() => output.DeletePartial(other));
        Assert.True(File.Exists(other));
        output.DeletePartial(partial); // already gone: no error
    }

    [Fact]
    public void CleanWorkFolderRemovesTheInputsAndTheEmptyFolderButKeepsAnOutputAndItsState()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        output.WriteInitImage(work, [1], ".png");
        output.WriteInputImage(work, "ref7", [1], ".jpg");
        output.WriteMaskImage(work, [1]);
        File.WriteAllText(GenerationOutputFolder.PreviewPath(work), "pv");
        File.WriteAllText(GenerationOutputFolder.ConvertingPath(work), "cv");
        output.MarkState(work, GenerationOutputFolder.StateFailed);
        var partial = WritePartial(work, ".png", "maybe usable");

        output.CleanWorkFolder(work);

        Assert.True(Directory.Exists(work));
        Assert.Equal(["job.state", "output.png"], Directory.GetFiles(work).Select(f => Path.GetFileName(f)!).Order().ToArray());
        Assert.Equal("maybe usable", File.ReadAllText(partial));

        output.DeletePartial(partial);
        output.CleanWorkFolder(work);
        Assert.False(Directory.Exists(work));
    }

    [Fact]
    public void CleanWorkFolderLeavesFilesItDoesNotOwn()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        var foreign = Path.Combine(work, "user-notes.txt");
        File.WriteAllText(foreign, "keep me");

        output.CleanWorkFolder(work);

        Assert.True(Directory.Exists(work));
        Assert.Equal("keep me", File.ReadAllText(foreign));
    }

    [Fact]
    public void CleanWorkFolderRefusesAFolderThatIsNotAWorkFolder()
    {
        var output = NewFolder();
        var elsewhere = Path.Combine(_root.Path, Job);
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "preview.png"), "mine");

        Assert.Throws<InvalidOperationException>(() => output.CleanWorkFolder(elsewhere));
        Assert.True(File.Exists(Path.Combine(elsewhere, "preview.png")));
    }

    [Fact]
    public void SweepOnAFreshRootIsEmpty()
    {
        var result = NewFolder().SweepStaleWork();
        Assert.Equal(0, result.Folders);
        Assert.Empty(result.Published);
        Assert.Empty(result.Recovered);
        Assert.Equal(0, result.DeletedPartials);
    }

    [Fact]
    public void SweepSkipsFoldersWhoseNameIsNotAJobIdAndIsRepeatable()
    {
        var output = NewFolder();
        var odd = Path.Combine(output.WorkRoot, "my-stuff");
        Directory.CreateDirectory(odd);
        File.WriteAllText(Path.Combine(odd, "output.png"), "not ours");

        var work = output.CreateWorkFolder(Job2);
        output.MarkState(work, GenerationOutputFolder.StateFinished);
        WritePartial(work, ".png", "done");

        var first = output.SweepStaleWork();
        Assert.Equal(1, first.Folders);
        Assert.Single(first.Published);
        Assert.Equal("not ours", File.ReadAllText(Path.Combine(odd, "output.png")));

        var second = output.SweepStaleWork();
        Assert.Equal(0, second.Folders);
        Assert.Empty(second.Published);
        Assert.Equal("done", File.ReadAllText(first.Published[0]));
    }

    [Fact]
    public void SweepRecoversTwoLeftoversOfTheSameJobUnderUniqueNames()
    {
        var output = NewFolder();
        var work = output.CreateWorkFolder(Job);
        output.MarkState(work, GenerationOutputFolder.StateFailed);
        WritePartial(work, ".png", "a picture");
        WritePartial(work, ".mp4", "a clip");

        var result = output.SweepStaleWork();

        Assert.Equal(2, result.Recovered.Count);
        Assert.Equal(2, result.Recovered.Distinct().Count());
        Assert.Equal(["a clip", "a picture"], result.Recovered.Select(File.ReadAllText).Order().ToArray());
        Assert.Equal(0, result.DeletedPartials);
        Assert.False(Directory.Exists(work));
    }
}
