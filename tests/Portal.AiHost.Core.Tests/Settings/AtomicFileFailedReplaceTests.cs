using System.Security.AccessControl;
using System.Security.Principal;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Settings;

/// <summary>A replace that fails half way must never cost both the old and the new version of a file.</summary>
public sealed class AtomicFileFailedReplaceTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string[] Temps() => Directory.GetFiles(_dir.Path, "*" + AtomicFile.TempSuffix);

    private string ExistingFile()
    {
        var target = _dir.File("host.key");
        File.WriteAllText(target, "old");
        return target;
    }

    [Fact]
    public void WhenTheOldFileIsGoneTheNewVersionTakesItsPlace()
    {
        var target = ExistingFile();

        AtomicFile.Write(target, s => s.Write("new"u8), (_, full) =>
        {
            File.Delete(full);
            throw new IOException("replace stopped half way");
        });

        Assert.Equal("new", File.ReadAllText(target));
        Assert.Empty(Temps());
    }

    [Fact]
    public void WhenTheNewVersionCannotTakeItsPlaceItIsKeptAndNamed()
    {
        var target = ExistingFile();
        var cause = new UnauthorizedAccessException("replace stopped half way");

        var error = Assert.Throws<IOException>(() => AtomicFile.Write(target, s => s.Write("new"u8), (_, full) =>
        {
            File.Delete(full);
            Directory.CreateDirectory(full); // Blocks the name, so the second try fails as well.
            throw cause;
        }));

        var kept = Assert.Single(Temps());
        Assert.Equal("new", File.ReadAllText(kept));
        Assert.Contains(kept, error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(cause, error.InnerException);
    }

    [Fact]
    public void AKeptVersionSurvivesTheNextSave()
    {
        var target = ExistingFile();
        Assert.Throws<IOException>(() => AtomicFile.Write(target, s => s.Write("kept"u8), (_, full) =>
        {
            File.Delete(full);
            Directory.CreateDirectory(full);
            throw new IOException("replace stopped half way");
        }));
        Directory.Delete(target);

        AtomicFile.WriteAllBytes(target, "later"u8);

        Assert.Equal("later", File.ReadAllText(target));
        Assert.Equal("kept", File.ReadAllText(Assert.Single(Temps())));
    }

    [Fact]
    public void WhenTheOldFileIsStillThereItStaysAndTheTempIsRemoved()
    {
        var target = ExistingFile();
        var cause = new IOException("could not replace");

        var error = Assert.Throws<IOException>(() => AtomicFile.Write(target, s => s.Write("new"u8), (_, _) => throw cause));

        Assert.Same(cause, error);
        Assert.Equal("old", File.ReadAllText(target));
        Assert.Empty(Temps());
    }

    [Fact]
    public void AHalfWrittenNewFileIsNotKept()
    {
        Assert.Throws<InvalidOperationException>(() => AtomicFile.Write(_dir.File("first.json"), s =>
        {
            s.Write("partial"u8);
            throw new InvalidOperationException("stopped");
        }));

        Assert.False(File.Exists(_dir.File("first.json")));
        Assert.Empty(Temps());
    }

    [Fact]
    public void AnOldFileThatIsBeingDeletedDoesNotCountAsStillThere()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a deleted file listed while it is in use.");
        var target = ExistingFile();
        FileStream? user = null;
        try
        {
            Assert.Throws<IOException>(() => AtomicFile.Write(target, s => s.Write("new"u8), (_, full) =>
            {
                user = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.DeleteOnClose).Dispose();
                throw new UnauthorizedAccessException("replace refused");
            }));
        }
        finally
        {
            user?.Dispose();
        }

        Assert.False(File.Exists(target));
        Assert.Equal("new", File.ReadAllText(Assert.Single(Temps())));
    }

    [Fact]
    public void AKeptVersionIsReported()
    {
        var target = ExistingFile();
        var messages = new List<string>();
        void Collect(string m)
        {
            if (m.Contains(_dir.Path, StringComparison.OrdinalIgnoreCase))
            {
                messages.Add(m);
            }
        }

        AtomicFile.CopyKept += Collect;
        try
        {
            Assert.Throws<IOException>(() => AtomicFile.Write(target, s => s.Write("new"u8), (_, full) =>
            {
                File.Delete(full);
                Directory.CreateDirectory(full);
                throw new IOException("replace stopped half way");
            }));
        }
        finally
        {
            AtomicFile.CopyKept -= Collect;
        }

        Assert.Contains(Assert.Single(Temps()), Assert.Single(messages), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverySurvivingCopyKeepsTheAccessRightsOfTheOldFile(bool blockTheName)
    {
        var target = ExistingFile();
        if (OperatingSystem.IsWindows())
        {
            using var me = WindowsIdentity.GetCurrent();
            var only = new FileSecurity();
            only.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            only.AddAccessRule(new FileSystemAccessRule(me.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            new FileInfo(target).SetAccessControl(only);
        }
        else
        {
            File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var before = Access(target);

        void Save() => AtomicFile.Write(target, s => s.Write("new"u8), (_, full) =>
        {
            File.Delete(full);
            if (blockTheName)
            {
                Directory.CreateDirectory(full);
            }

            throw new IOException("replace stopped half way");
        });

        if (blockTheName)
        {
            Assert.Throws<IOException>(Save);
        }
        else
        {
            Save();
        }

        var survivor = blockTheName ? Assert.Single(Temps()) : target;
        Assert.Equal("new", File.ReadAllText(survivor));
        Assert.Equal(before, Access(survivor));
    }

    private static string Access(string path) => OperatingSystem.IsWindows()
        ? new FileInfo(path).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access)
        : File.GetUnixFileMode(path).ToString();
}
