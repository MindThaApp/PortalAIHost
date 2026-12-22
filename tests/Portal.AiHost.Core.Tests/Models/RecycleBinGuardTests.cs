using Portal.AiHost.Core.Store;

namespace Portal.AiHost.Core.Tests.Models;

/// <summary>
/// A model file counts as recycled only when the Recycle Bin really keeps it. A drive letter that is a subst, a volume
/// mounted into a folder, a folder linked to another drive, a bin that deletes at once (by setting or by policy), a bin too
/// small or too full, and a shell that removed the file without a bin item all leave the file where it is or fail loudly.
/// No test here puts anything in the real Recycle Bin: the volume facts, the settings and the shell are fakes. The few
/// tests marked "real" use the real Windows APIs only on the test's own temporary files, read only, or with the delete
/// sink stopping the shell before anything moves.
/// </summary>
public sealed class RecycleBinGuardTests
{
    private const string Guid1 = "{11111111-2222-3333-4444-555555555555}";
    private const long Volume = 1L << 40;

    private sealed class StubSettings(BinSettings? volume = null, BinSettings? global = null, bool policyOff = false, int? sizePercent = null)
        : IRecycleBinSettings
    {
        public BinSettings? ReadVolume(string volumeGuid) => volume;
        public BinSettings? ReadGlobal() => global;
        public bool TurnedOffByPolicy() => policyOff;
        public int? SizePercentByPolicy() => sizePercent;
    }

    /// <summary>Answers volume facts for any path: by default a plain fixed drive whose bin is empty.</summary>
    private sealed class StubVolumes(Func<string, VolumeFacts?>? facts = null) : IVolumeInspector
    {
        public VolumeFacts? Inspect(string fullPath) => facts is null ? Plain(fullPath) : facts(fullPath);

        public static VolumeFacts Plain(string fullPath) =>
            new(IsSubst: false, FinalPath: fullPath, VolumeRoot: Path.GetPathRoot(fullPath), VolumeGuid: Guid1, IsFixed: true,
                VolumeBytes: Volume, BinUsedBytes: 0);
    }

    /// <summary>Stands in for the shell. Removes only the test's own temporary file, never anything else.</summary>
    private sealed class StubShell(ShellRecycleOutcome outcome, int errorCode = 0) : IRecycleBinShell
    {
        public List<string> Sent { get; } = [];

        public ShellRecycleResult Send(string fullPath)
        {
            Sent.Add(fullPath);
            if (outcome != ShellRecycleOutcome.NotMoved)
            {
                File.Delete(fullPath); // a file inside this test's own temporary folder
            }

            return new ShellRecycleResult(outcome, errorCode);
        }
    }

    /// <summary>Answers a fixed identity first, then another one: the file was swapped between the check and the delete.</summary>
    private sealed class SwappingIdentities : IFileIdentityReader
    {
        public int Reads { get; private set; }

        public string? Read(string fullPath) => ++Reads == 1 ? "00000001-0000000000000100" : "00000001-0000000000000200";
    }

    private sealed class ThrowingSettings(Exception error) : IRecycleBinSettings
    {
        public BinSettings? ReadVolume(string volumeGuid) => throw error;
        public BinSettings? ReadGlobal() => throw error;
        public bool TurnedOffByPolicy() => throw error;
        public int? SizePercentByPolicy() => throw error;
    }

    private static string MakeFile(TestRoot root, string name = "model.gguf", int bytes = 100)
    {
        var p = Path.Combine(root.Sub("models"), name);
        File.WriteAllBytes(p, new byte[bytes]);
        return p;
    }

    private static ShellRecycler Recycler(IRecycleBinShell shell, Func<string, VolumeFacts?>? facts = null, IRecycleBinSettings? settings = null) =>
        new(new RecycleBinGuard(new StubVolumes(facts), settings ?? new StubSettings(new BinSettings(false, 1024))), shell);

    /// <summary>A volume with no saved bin size, so the bin is five percent of it: <paramref name="binBytes"/> exactly.</summary>
    private static ShellRecycler SmallBin(IRecycleBinShell shell, long binBytes, long usedBytes) =>
        new(new RecycleBinGuard(new StubVolumes(p => StubVolumes.Plain(p) with { VolumeBytes = binBytes * 20, BinUsedBytes = usedBytes }),
            new StubSettings()), shell);

    private static void AssertRefusedAndKept(RecycleBinRefusal expected, ShellRecycler recycler, StubShell shell, string file)
    {
        var ex = Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(file, new FileInfo(file).Length));
        Assert.Equal(expected, ex.Refusal);
        Assert.Contains("Recycle Bin", ex.Message, StringComparison.Ordinal);
        Assert.Contains("kept", ex.Message, StringComparison.Ordinal);
        Assert.Empty(shell.Sent); // refused before the shell was asked
        Assert.True(File.Exists(file));
    }

    // ---------- refusals before the file is touched ----------

    [Fact]
    public void SubstDriveIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, p => StubVolumes.Plain(p) with { IsSubst = true });

        AssertRefusedAndKept(RecycleBinRefusal.SubstDrive, recycler, shell, file);
    }

    [Fact]
    public void VolumeMountedIntoAFolderIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var mountedAt = Path.Combine(root.Path, "models") + Path.DirectorySeparatorChar;
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, p => StubVolumes.Plain(p) with { VolumeRoot = mountedAt });

        AssertRefusedAndKept(RecycleBinRefusal.MountedVolume, recycler, shell, file);
    }

    [Fact]
    public void FolderLinkedToAnotherDriveIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var other = Path.GetPathRoot(file)!.StartsWith('Q') ? "R" : "Q";
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, p => StubVolumes.Plain(p) with { FinalPath = other + @":\elsewhere\model.gguf" });

        AssertRefusedAndKept(RecycleBinRefusal.LinkedElsewhere, recycler, shell, file);
    }

    [Fact]
    public void DriveWithoutABinIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, p => StubVolumes.Plain(p) with { IsFixed = false });

        AssertRefusedAndKept(RecycleBinRefusal.NoRecycleBin, recycler, shell, file);
    }

    [Fact]
    public void BinThatCannotBeQueriedIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, p => StubVolumes.Plain(p) with { BinUsedBytes = null });

        AssertRefusedAndKept(RecycleBinRefusal.NoRecycleBin, recycler, shell, file);
    }

    [Fact]
    public void UnreadableVolumeIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, _ => null);

        AssertRefusedAndKept(RecycleBinRefusal.Unreadable, recycler, shell, file);
    }

    [Fact]
    public void VolumeSetToDeleteAtOnceIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, settings: new StubSettings(new BinSettings(true, 1024)));

        AssertRefusedAndKept(RecycleBinRefusal.DeletesAtOnce, recycler, shell, file);
    }

    [Fact]
    public void DefaultDeleteAtOnceAppliesWhenTheVolumeHasNoSetting()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, settings: new StubSettings(null, new BinSettings(true, null)));

        AssertRefusedAndKept(RecycleBinRefusal.DeletesAtOnce, recycler, shell, file);
    }

    [Fact]
    public void PolicyThatTurnsTheBinOffIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell, settings: new StubSettings(new BinSettings(false, 1024), policyOff: true));

        AssertRefusedAndKept(RecycleBinRefusal.DeletesAtOnce, recycler, shell, file);
    }

    [Fact]
    public void FileLargerThanTheBinIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root, bytes: 4096);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = SmallBin(shell, binBytes: 1000, usedBytes: 0);

        AssertRefusedAndKept(RecycleBinRefusal.TooLargeForBin, recycler, shell, file);
    }

    [Fact]
    public void BinWithoutEnoughRoomIsRefusedAndTheFileIsKept()
    {
        using var root = new TestRoot();
        var file = MakeFile(root, bytes: 400);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = SmallBin(shell, binBytes: 1000, usedBytes: 800);

        AssertRefusedAndKept(RecycleBinRefusal.NotEnoughRoom, recycler, shell, file);
    }

    [Fact]
    public void ModelFilesThatTogetherOverfillTheBinAreRefusedBeforeAnyMoves()
    {
        using var root = new TestRoot();
        var a = MakeFile(root, "a.gguf", 600);
        var b = MakeFile(root, "b.gguf", 600);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = SmallBin(shell, binBytes: 1000, usedBytes: 0);

        recycler.AssertCanRecycle(a, 600); // each one alone fits
        var ex = Assert.Throws<RecycleBinRefusedException>(() => recycler.AssertCanRecycleAll([(a, 600L), (b, 600L)]));

        Assert.Equal(RecycleBinRefusal.NotEnoughRoom, ex.Refusal);
        Assert.Empty(shell.Sent);
        Assert.True(File.Exists(a));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void NetworkAndRelativePathsAreRefused()
    {
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell);

        Assert.Equal(RecycleBinRefusal.NoRecycleBin,
            Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(@"\\server\share\model.gguf", 10)).Refusal);
        Assert.Equal(RecycleBinRefusal.NoRecycleBin,
            Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(@"models\model.gguf", 10)).Refusal);
        Assert.Empty(shell.Sent);
    }

    // ---------- what the shell did ----------

    [Fact]
    public void ShellThatWouldNotRecycleKeepsTheFileAndRefuses()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.NotMoved);
        var recycler = Recycler(shell);

        var ex = Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(file, 100));

        Assert.Equal(RecycleBinRefusal.ShellRefused, ex.Refusal);
        Assert.Equal([file], shell.Sent);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void BinItemNotConfirmedIsAFailureNotASuccess()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.GoneNotConfirmed);
        var recycler = Recycler(shell);

        var ex = Assert.Throws<RecycleNotConfirmedException>(() => recycler.Recycle(file, 100));

        Assert.IsNotType<StoreSafetyException>(ex, exactMatch: false); // not a "nothing was touched" refusal
        Assert.Contains("Recycle Bin", ex.Message, StringComparison.Ordinal);
        Assert.Equal([file], shell.Sent);
    }

    [Fact]
    public void ConfirmedBinItemRemovesTheFileAndReportsRecycled()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.Recycled);
        var recycler = Recycler(shell);

        recycler.Recycle(file, 100);

        Assert.Equal([file], shell.Sent);
        Assert.False(File.Exists(file));
    }

    [Theory]
    [InlineData(unchecked((int)0x80070020))] // sharing violation
    [InlineData(unchecked((int)0x80070021))] // lock violation
    public void FileInUseIsKeptWithAnInUseStatusNotTheBinText(int hr)
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.NotMoved, hr);
        var recycler = Recycler(shell);

        var ex = Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(file, 100));

        Assert.Equal(RecycleBinRefusal.InUse, ex.Refusal);
        Assert.Contains("in use by another program and was left in place", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Recycle Bin", ex.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void AccessDeniedIsKeptWithAnAccessStatusNotTheBinText()
    {
        using var root = new TestRoot();
        var file = MakeFile(root);
        var shell = new StubShell(ShellRecycleOutcome.NotMoved, unchecked((int)0x80070005));
        var recycler = Recycler(shell);

        var ex = Assert.Throws<RecycleBinRefusedException>(() => recycler.Recycle(file, 100));

        Assert.Equal(RecycleBinRefusal.AccessDenied, ex.Refusal);
        Assert.Contains("denied access", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Recycle Bin", ex.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void RegistryErrorsRefuseWithTheCauseAndKeepTheFile()
    {
        using var root = new TestRoot();
        foreach (Exception error in new Exception[] { new System.Security.SecurityException("denied"), new IOException("gone"), new UnauthorizedAccessException("no") })
        {
            var file = MakeFile(root, "m" + error.GetType().Name + ".gguf");
            var shell = new StubShell(ShellRecycleOutcome.Recycled);
            var recycler = Recycler(shell, settings: new ThrowingSettings(error));

            AssertRefusedAndKept(RecycleBinRefusal.Unreadable, recycler, shell, file);
        }
    }

    // ---------- the delete sink's rules ----------

    [Fact]
    public void SinkLetsTheShellGoOnOnlyWhenItWillRecycleTheRequestedFile()
    {
        Assert.True(RecycleDecision.MayProceed(RecycleDecision.TsfDeleteRecycleIfPossible, isTheRequestedFile: true));
        Assert.True(RecycleDecision.MayProceed(RecycleDecision.TsfDeleteRecycleIfPossible | 0x1, isTheRequestedFile: true));
        Assert.False(RecycleDecision.MayProceed(0, isTheRequestedFile: true)); // the shell would destroy it
        Assert.False(RecycleDecision.MayProceed(0x1, isTheRequestedFile: true));
        Assert.False(RecycleDecision.MayProceed(RecycleDecision.TsfDeleteRecycleIfPossible, isTheRequestedFile: false));
    }

    [Fact]
    public void SinkGoesOnOnlyForTheSameFileIdentity()
    {
        const string a = "00000007-0000000000000042";
        const uint recycle = RecycleDecision.TsfDeleteRecycleIfPossible;
        Assert.True(RecycleDecision.MayProceed(recycle, samePath: true, expected: a, seen: a));
        Assert.False(RecycleDecision.MayProceed(recycle, samePath: true, expected: a, seen: "00000007-0000000000000043")); // swapped file
        Assert.False(RecycleDecision.MayProceed(recycle, samePath: true, expected: a, seen: "00000008-0000000000000042")); // other volume
        Assert.False(RecycleDecision.MayProceed(recycle, samePath: true, expected: a, seen: null));
        Assert.False(RecycleDecision.MayProceed(recycle, samePath: true, expected: null, seen: a));
        Assert.False(RecycleDecision.MayProceed(recycle, samePath: false, expected: a, seen: a));
        Assert.False(RecycleDecision.MayProceed(0, samePath: true, expected: a, seen: a));
    }

    [Fact]
    public void OutcomeIsRecycledOnlyWithAConfirmedBinItem()
    {
        Assert.Equal(ShellRecycleOutcome.NotMoved,
            RecycleDecision.Outcome(fileStillThere: true, vetoed: false, succeeded: true, postSeen: true, postHr: 0, binItemExists: true));
        Assert.Equal(ShellRecycleOutcome.GoneNotConfirmed,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: true, succeeded: true, postSeen: true, postHr: 0, binItemExists: true));
        Assert.Equal(ShellRecycleOutcome.GoneNotConfirmed,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: false, succeeded: true, postSeen: true, postHr: 0, binItemExists: false));
        Assert.Equal(ShellRecycleOutcome.GoneNotConfirmed,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: false, succeeded: true, postSeen: false, postHr: 0, binItemExists: true));
        Assert.Equal(ShellRecycleOutcome.GoneNotConfirmed,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: false, succeeded: false, postSeen: true, postHr: 0, binItemExists: true));
        Assert.Equal(ShellRecycleOutcome.GoneNotConfirmed,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: false, succeeded: true, postSeen: true, postHr: -1, binItemExists: true));
        Assert.Equal(ShellRecycleOutcome.Recycled,
            RecycleDecision.Outcome(fileStillThere: false, vetoed: false, succeeded: true, postSeen: true, postHr: 0, binItemExists: true));
    }

    // ---------- the real Windows pieces, read only or vetoed, on the test's own temporary file ----------

    [Fact]
    public void RealVolumeFactsOfATempFileAreReadWithoutChangingAnything()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var root = new TestRoot();
        var file = MakeFile(root);

        var facts = new WindowsVolumeInspector().Inspect(file);

        Assert.NotNull(facts);
        Assert.False(facts.IsSubst);
        Assert.NotNull(facts.FinalPath);
        Assert.NotNull(facts.VolumeRoot);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void RealShellAsksTheSinkAndAVetoKeepsTheFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var root = new TestRoot();
        var file = MakeFile(root, "veto.bin", 16);
        var shell = new WindowsRecycleBinShell(_ => true); // the sink stops every delete

        var outcome = shell.Send(file);

        Assert.Equal(ShellRecycleOutcome.NotMoved, outcome.Outcome);
        Assert.NotNull(shell.LastPreDeleteFlags); // the shell asked the sink before deleting
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void RealShellVetoesAFileWhoseIdentityChangedBeforeTheDelete()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var root = new TestRoot();
        var file = MakeFile(root, "swap.bin", 16);
        var vetoReached = false;
        var identities = new SwappingIdentities();
        var shell = new WindowsRecycleBinShell(identities, _ => vetoReached = true); // the test veto would stop it anyway

        var result = shell.Send(file);

        Assert.Equal(ShellRecycleOutcome.NotMoved, result.Outcome);
        Assert.NotNull(shell.LastPreDeleteFlags);
        Assert.True(identities.Reads >= 2);
        Assert.False(vetoReached); // the identity check stopped the shell first
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void DosDeviceTargetDecidesSubstAndAFailureIsUnreadable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Null(WindowsVolumeInspector.SubstFromDosDevice(null));
        Assert.Null(WindowsVolumeInspector.SubstFromDosDevice(""));
        Assert.True(WindowsVolumeInspector.SubstFromDosDevice(@"\??\C:\work\models"));
        Assert.False(WindowsVolumeInspector.SubstFromDosDevice(@"\Device\HarddiskVolume3"));
    }

    [Fact]
    public void RealInspectorFollowsAJunctionToItsTarget()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var root = new TestRoot();
        var target = root.Sub("target");
        var file = Path.Combine(target, "model.gguf");
        File.WriteAllBytes(file, new byte[8]);
        var link = Path.Combine(root.Path, "link");
        CreateJunction(link, target);

        var facts = new WindowsVolumeInspector().Inspect(Path.Combine(link, "model.gguf"));

        Assert.NotNull(facts);
        Assert.False(facts.IsSubst);
        Assert.Equal(Path.GetFullPath(file), facts.FinalPath, ignoreCase: true);
        Assert.True(File.Exists(file));
    }

    private static void CreateJunction(string link, string target)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.WaitForExit(10_000);
        Assert.True(Directory.Exists(link), "Could not create a junction for the test.");
    }

    // ---------- judging the bin's size ----------

    [Fact]
    public void BinSizeIsTheSavedSizeCappedByPolicyOrFivePercentWhenUnknown()
    {
        var saved = RecycleBinGuard.Judge(new StubSettings(new BinSettings(false, 100)), Guid1, Volume, 10);
        Assert.Equal(100L * 1024 * 1024, saved.MaxBytes);
        Assert.Equal(10, saved.UsedBytes);

        var capped = RecycleBinGuard.Judge(new StubSettings(new BinSettings(false, 100), sizePercent: 0), Guid1, Volume, 0);
        Assert.Equal(RecycleBinRefusal.TooLargeForBin, capped.Refusal);

        var unknown = RecycleBinGuard.Judge(new StubSettings(), Guid1, Volume, 0);
        Assert.Equal(Volume / 20, unknown.MaxBytes);
    }
}
