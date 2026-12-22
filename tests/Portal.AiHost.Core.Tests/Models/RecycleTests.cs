using System.Runtime.CompilerServices;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>Stands in for the Recycle Bin: records each path, then removes the test's own temporary file.</summary>
public sealed class FakeRecycler : IFileRecycler
{
    public List<string> Recycled { get; } = [];

    /// <summary>Every file is refused before it moves, as when the Bin deletes at once.</summary>
    public bool Refuse { get; set; }

    /// <summary>The files of one removal, checked together, are refused (they would not all fit in the Bin).</summary>
    public bool RefuseTogether { get; set; }

    /// <summary>After this many files went to the Bin, the shell refuses the next one and keeps it.</summary>
    public int? ShellRefusesAfter { get; set; }

    /// <summary>The file leaves its folder but no Bin item is confirmed.</summary>
    public bool NotConfirmed { get; set; }

    public List<IReadOnlyList<(string FullPath, long SizeBytes)>> CheckedTogether { get; } = [];

    public void AssertCanRecycle(string fullPath, long sizeBytes)
    {
        if (Refuse)
        {
            throw new RecycleBinRefusedException(RecycleBinRefusal.DeletesAtOnce, "The Recycle Bin is off for this drive; the files were kept.");
        }
    }

    public void AssertCanRecycleAll(IReadOnlyList<(string FullPath, long SizeBytes)> files)
    {
        CheckedTogether.Add(files);
        if (RefuseTogether)
        {
            throw new RecycleBinRefusedException(RecycleBinRefusal.NotEnoughRoom, "The Recycle Bin has no room for these files; they were kept.");
        }

        foreach (var (path, size) in files)
        {
            AssertCanRecycle(path, size);
        }
    }

    public void Recycle(string fullPath, long sizeBytes)
    {
        AssertCanRecycle(fullPath, sizeBytes);
        if (ShellRefusesAfter is { } n && Recycled.Count >= n)
        {
            throw new RecycleBinRefusedException(RecycleBinRefusal.ShellRefused, "Windows would not move the file to the Recycle Bin; it was kept.");
        }

        File.Delete(fullPath); // a file inside this test's own temporary store
        if (NotConfirmed)
        {
            throw new RecycleNotConfirmedException("The file left its folder, but no Recycle Bin item was confirmed.");
        }

        Recycled.Add(fullPath);
    }
}

internal static class RecyclerSetup
{
    [ModuleInitializer]
    internal static void UseFakeRecycler() => ModelStore.DefaultRecycler = new FakeRecycler();
}

public class RecycleTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task<ModelStore> StoreWithModelAsync(TestRoot root, FakeRecycler recycler)
    {
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        store.Recycler = recycler;
        var data = new byte[128];
        var part = await store.BeginFileAsync("tiny", "tiny.gguf", Ct);
        await File.WriteAllBytesAsync(part, data, Ct);
        await store.CommitFileAsync("tiny", part, TestData.Sha(data), Ct);
        return store;
    }

    private static async Task<ModelStore> StoreWithTwoFilesAsync(TestRoot root, FakeRecycler recycler)
    {
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        store.Recycler = recycler;
        foreach (var name in new[] { "tiny-00001-of-00002.gguf", "tiny-00002-of-00002.gguf" })
        {
            var data = new byte[128];
            data[0] = (byte)name[^10];
            var part = await store.BeginFileAsync("tiny", name, Ct);
            await File.WriteAllBytesAsync(part, data, Ct);
            await store.CommitFileAsync("tiny", part, TestData.Sha(data), Ct);
        }

        return store;
    }

    [Fact]
    public async Task HostOwnedRemovalGoesToTheRecycler()
    {
        using var root = new TestRoot();
        var recycler = new FakeRecycler();
        var store = await StoreWithModelAsync(root, recycler);
        var file = (await store.GetAsync("tiny", Ct))!.Files[0].Path;

        await store.RemoveAsync("tiny", Ct);

        Assert.Equal([file], recycler.Recycled);
        Assert.Null(await store.GetAsync("tiny", Ct));
    }

    [Fact]
    public async Task RefusedBinLeavesTheModelAndItsEntry()
    {
        using var root = new TestRoot();
        var recycler = new FakeRecycler { Refuse = true };
        var store = await StoreWithModelAsync(root, recycler);
        var file = (await store.GetAsync("tiny", Ct))!.Files[0].Path;

        var ex = await Assert.ThrowsAsync<RecycleBinRefusedException>(() => store.RemoveAsync("tiny", Ct));

        Assert.Equal(RecycleBinRefusal.DeletesAtOnce, ex.Refusal);
        Assert.True(File.Exists(file));
        Assert.NotNull(await store.GetAsync("tiny", Ct));
        Assert.Empty(recycler.Recycled);
    }

    [Fact]
    public async Task FilesThatTogetherDoNotFitTheBinAreAllKeptWithTheirEntry()
    {
        using var root = new TestRoot();
        var recycler = new FakeRecycler();
        var store = await StoreWithTwoFilesAsync(root, recycler);
        var files = (await store.GetAsync("tiny", Ct))!.Files.Select(f => f.Path).ToList();
        recycler.RefuseTogether = true;

        await Assert.ThrowsAsync<RecycleBinRefusedException>(() => store.RemoveAsync("tiny", Ct));

        var together = Assert.Single(recycler.CheckedTogether);
        Assert.Equal(files.Order(), together.Select(f => f.FullPath).Order());
        Assert.All(files, f => Assert.True(File.Exists(f)));
        Assert.Equal(2, (await store.GetAsync("tiny", Ct))!.Files.Count);
        Assert.Empty(recycler.Recycled);
    }

    [Fact]
    public async Task UnconfirmedBinItemFailsAndKeepsTheModelEntry()
    {
        using var root = new TestRoot();
        var recycler = new FakeRecycler { NotConfirmed = true };
        var store = await StoreWithModelAsync(root, recycler);

        await Assert.ThrowsAsync<RecycleNotConfirmedException>(() => store.RemoveAsync("tiny", Ct));

        var entry = await store.GetAsync("tiny", Ct);
        Assert.NotNull(entry); // never reported as removed
        Assert.Single(entry.Files);
    }

    [Fact]
    public async Task ShellRefusalPartWayKeepsTheEntryWithTheFileThatStayed()
    {
        using var root = new TestRoot();
        var recycler = new FakeRecycler();
        var store = await StoreWithTwoFilesAsync(root, recycler);
        recycler.ShellRefusesAfter = 1;

        var ex = await Assert.ThrowsAsync<RecycleBinRefusedException>(() => store.RemoveAsync("tiny", Ct));

        Assert.Equal(RecycleBinRefusal.ShellRefused, ex.Refusal);
        var recycled = Assert.Single(recycler.Recycled);
        Assert.False(File.Exists(recycled));
        var entry = await store.GetAsync("tiny", Ct);
        Assert.NotNull(entry);
        var kept = Assert.Single(entry.Files);
        Assert.True(File.Exists(kept.Path));
        Assert.NotEqual(recycled, kept.Path);
    }

    [Fact]
    public async Task DetectedCopyIsNeverRecycledOnlyForgotten()
    {
        using var root = new TestRoot();
        var users = Path.Combine(root.Sub("OtherApp"), "their-model.gguf");
        File.WriteAllBytes(users, new byte[64]);
        var recycler = new FakeRecycler();
        var store = ModelStore.OpenOrCreate(Path.Combine(root.Path, "models"), new FakeDisk());
        store.Recycler = recycler;
        var ext = await store.AddExternalAsync(users, "chat", "llama-server", Ct);

        await store.RemoveAsync(ext.Id, Ct);

        Assert.True(File.Exists(users));
        Assert.Equal(64, new FileInfo(users).Length);
        Assert.Empty(recycler.Recycled);
        Assert.Null(await store.GetAsync(ext.Id, Ct));
    }

    [Fact]
    public void PathOutsideTheStoreIsRefused()
    {
        using var root = new TestRoot();
        var outside = Path.Combine(root.Sub("elsewhere"), "x.gguf");
        File.WriteAllBytes(outside, new byte[8]);
        var folder = OwnedFolder.CreateNew(Path.Combine(root.Path, "models"));
        var recycler = new FakeRecycler();

        Assert.ThrowsAny<IOException>(() => folder.RecycleOwnedFile(outside, recycler));
        Assert.ThrowsAny<IOException>(() => folder.RecycleOwnedFile(Path.Combine("..", "elsewhere", "x.gguf"), recycler));
        Assert.True(File.Exists(outside));
        Assert.Empty(recycler.Recycled);
    }
}
