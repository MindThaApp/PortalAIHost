using Portal.AiHost.Core.Storage;
using Xunit;

namespace Portal.AiHost.Core.Tests.Storage;

public sealed class NasPathMappingTests
{
    [Fact]
    public void TryMapToRemote_TranslatesUncAndDrivePaths_WithoutCopyingFiles()
    {
        var mappings = new[]
        {
            new NasPathMapping("unc", "NAS Media", @"\\nas\media", "/mnt/nas/media"),
            new NasPathMapping("drv", "Archive Drive", @"Z:\archive", "/mnt/nas/archive"),
        };

        Assert.True(NasPathMapper.TryMapToRemote(@"\\NAS\Media\Projects\clip 01.mp4", mappings, out var remoteUnc, out var idUnc));
        Assert.Equal("/mnt/nas/media/Projects/clip 01.mp4", remoteUnc);
        Assert.Equal("unc", idUnc);

        Assert.True(NasPathMapper.TryMapToRemote(@"z:\archive\2026\raw.mov", mappings, out var remoteDrv, out var idDrv));
        Assert.Equal("/mnt/nas/archive/2026/raw.mov", remoteDrv);
        Assert.Equal("drv", idDrv);
    }

    [Fact]
    public void TryMapToWindows_TranslatesRemoteMountBackToWindowsShare()
    {
        var mappings = new[]
        {
            new NasPathMapping("unc", "NAS Media", @"\\nas\media", "/mnt/nas/media"),
        };

        Assert.True(NasPathMapper.TryMapToWindows("/mnt/nas/media/shots/scene1.mp4", mappings, out var win, out var id));
        Assert.Equal(@"\\nas\media\shots\scene1.mp4", win);
        Assert.Equal("unc", id);
    }

    [Fact]
    public void TryMapToRemote_PrefersLongestMatchingPrefix()
    {
        var mappings = new[]
        {
            new NasPathMapping("root", "Root", @"\\nas\media", "/mnt/nas/media"),
            new NasPathMapping("fast", "Fast", @"\\nas\media\fast", "/mnt/nvme/fast"),
        };

        Assert.True(NasPathMapper.TryMapToRemote(@"\\nas\media\fast\shot.mp4", mappings, out var remote, out var id));
        Assert.Equal("/mnt/nvme/fast/shot.mp4", remote);
        Assert.Equal("fast", id);
    }

    [Theory]
    [InlineData(@"\\nas\media\..\secret\file.mp4")]
    [InlineData(@"relative\path.mp4")]
    public void TryMapToRemote_RejectsTraversalAndRelativePaths(string badPath)
    {
        var mappings = new[] { new NasPathMapping("unc", "NAS", @"\\nas\media", "/mnt/nas/media") };

        Assert.False(NasPathMapper.TryMapToRemote(badPath, mappings, out _, out _));
    }

    [Fact]
    public void TryMapToWindows_RejectsTraversal()
    {
        var mappings = new[] { new NasPathMapping("unc", "NAS", @"\\nas\media", "/mnt/nas/media") };

        Assert.False(NasPathMapper.TryMapToWindows("/mnt/nas/media/../etc/passwd", mappings, out _, out _));
    }

    [Fact]
    public void Store_RoundTripsMappingsAtomically()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"nas-map-{Guid.NewGuid():N}.json");
        try
        {
            var store = new NasPathMappingStore(tempFile);
            Assert.Empty(store.Load());

            var input = new[]
            {
                new NasPathMapping("m1", "Studio NAS", @"\\nas\studio", "/mnt/nas/studio", ReadOnly: true),
            };
            store.Save(input);

            var loaded = store.Load();
            Assert.Single(loaded);
            Assert.Equal(input[0], loaded[0]);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void HealthStateModel_EveryStateHasUniqueHonestStatusLineAndValidAction()
    {
        var cases = new (NasPathHealthState Expected, NasPathHealthSnapshot Snapshot)[]
        {
            (NasPathHealthState.NotConfigured, new(0, false, null, false, false, false)),
            (NasPathHealthState.InvalidMapping, new(1, true, "Remote mount path must start with '/'.", false, false, false)),
            (NasPathHealthState.ShareUnreachable, new(1, false, null, false, true, false)),
            (NasPathHealthState.RemoteMountUnreachable, new(1, false, null, true, false, false)),
            (NasPathHealthState.ReadOnlyWarning, new(1, false, null, true, true, true)),
            (NasPathHealthState.Healthy, new(2, false, null, true, true, false)),
        };

        var statusLines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (expected, snapshot) in cases)
        {
            var view = NasPathHealthStateModel.Evaluate(snapshot);
            Assert.Equal(expected, view.State);
            Assert.False(string.IsNullOrWhiteSpace(view.StatusLine));
            Assert.True(statusLines.Add(view.StatusLine), $"Duplicate status line for {expected}: {view.StatusLine}");
            Assert.NotEqual(NasPathPrimaryAction.None, view.PrimaryAction);
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionLabel));
            Assert.False(string.IsNullOrWhiteSpace(view.PrimaryActionTooltip));

            if (!view.CanTestMapping)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.TestDisabledReason));
            }

            if (!view.CanRemoveMapping)
            {
                Assert.False(string.IsNullOrWhiteSpace(view.RemoveDisabledReason));
            }
        }
    }
}
