using System.Security.Cryptography;
using Portal.AiHost.Core.Auth;

namespace Portal.AiHost.Platform.Linux.Tests;

public sealed class SecretProtectorTests
{
    [LinuxFact]
    public void Round_trips_and_does_not_store_plaintext()
    {
        using var s = new Scratch();
        var p = new LinuxFileSecretProtector(s.Combine("secrets"));
        var plain = RandomNumberGenerator.GetBytes(48);
        var blob = p.Protect(plain);
        Assert.NotEqual(plain, blob[^48..]);
        Assert.Equal(plain, p.Unprotect(blob));
        Assert.NotEqual(blob, p.Protect(plain));
    }

    [LinuxFact]
    public void A_new_instance_with_the_same_folder_opens_old_blobs()
    {
        using var s = new Scratch();
        var blob = new LinuxFileSecretProtector(s.Combine("secrets")).Protect([1, 2, 3]);
        Assert.Equal([1, 2, 3], new LinuxFileSecretProtector(s.Combine("secrets")).Unprotect(blob));
    }

    [LinuxFact]
    public void Key_file_and_folder_are_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var s = new Scratch();
        var p = new LinuxFileSecretProtector(s.Combine("secrets"));
        p.Protect([9]);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(p.MasterKeyPath));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(s.Combine("secrets")));
    }

    [LinuxFact]
    public void A_loose_key_file_mode_is_tightened()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var s = new Scratch();
        var first = new LinuxFileSecretProtector(s.Combine("secrets"));
        var blob = first.Protect([1]);
        File.SetUnixFileMode(first.MasterKeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        Assert.Equal([1], new LinuxFileSecretProtector(s.Combine("secrets")).Unprotect(blob));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(first.MasterKeyPath));
    }

    [LinuxFact]
    public void Tampered_blob_and_other_purpose_and_other_key_are_definitely_damaged()
    {
        using var s = new Scratch();
        using var other = new Scratch();
        var p = new LinuxFileSecretProtector(s.Combine("secrets"));
        var blob = p.Protect([5, 6, 7]);

        var tampered = (byte[])blob.Clone();
        tampered[^1] ^= 1;
        Assert.Throws<HostKeyDamagedException>(() => p.Unprotect(tampered));
        Assert.Throws<HostKeyDamagedException>(() => p.ForPurpose("device").Unprotect(blob));
        Assert.Throws<HostKeyDamagedException>(() => new LinuxFileSecretProtector(other.Combine("secrets")).Unprotect(blob));
        Assert.Throws<HostKeyDamagedException>(() => p.Unprotect([1, 2, 3]));
    }

    [LinuxFact]
    public void A_damaged_key_file_is_never_replaced()
    {
        using var s = new Scratch();
        var p = new LinuxFileSecretProtector(s.Combine("secrets"));
        p.Protect([1]);
        File.WriteAllBytes(p.MasterKeyPath, [1, 2, 3]);
        Assert.Throws<IOException>(() => new LinuxFileSecretProtector(s.Combine("secrets")).Protect([1]));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(p.MasterKeyPath));
    }

    [LinuxFact]
    public void A_new_key_is_32_bytes_and_leaves_no_temp_file()
    {
        using var s = new Scratch();
        var p = new LinuxFileSecretProtector(s.Combine("secrets"));
        p.Protect([1]);
        Assert.Equal(32, File.ReadAllBytes(p.MasterKeyPath).Length);
        Assert.Equal([p.MasterKeyPath], Directory.GetFiles(s.Combine("secrets")));
    }

    [LinuxFact]
    public void A_key_file_that_is_too_long_is_refused_and_kept()
    {
        using var s = new Scratch();
        var folder = s.Combine("secrets");
        LinuxFileSecretProtector.CreateOwnerOnlyFolder(folder);
        var path = Path.Combine(folder, LinuxFileSecretProtector.MasterKeyFileName);
        File.WriteAllBytes(path, new byte[33]);
        Assert.Throws<IOException>(() => new LinuxFileSecretProtector(folder).Protect([1]));
        Assert.Equal(33, File.ReadAllBytes(path).Length);
    }

    [LinuxFact]
    public void A_key_file_still_being_written_is_waited_for()
    {
        using var s = new Scratch();
        var folder = s.Combine("secrets");
        LinuxFileSecretProtector.CreateOwnerOnlyFolder(folder);
        var path = Path.Combine(folder, LinuxFileSecretProtector.MasterKeyFileName);
        var full = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, full[..10]);
        var writer = Task.Run(async () =>
        {
            await Task.Delay(15);
            File.WriteAllBytes(path, full);
        });
        var reader = new LinuxFileSecretProtector(folder);
        var blob = reader.Protect([4, 2]);
        writer.Wait();
        Assert.Equal([4, 2], new LinuxFileSecretProtector(folder).Unprotect(blob));
        Assert.Equal(full, File.ReadAllBytes(path));
    }

    [LinuxFact]
    public void Concurrent_first_starts_agree_on_one_key()
    {
        using var s = new Scratch();
        var folder = s.Combine("secrets");
        var blobs = Enumerable.Range(0, 8).AsParallel().Select(_ => new LinuxFileSecretProtector(folder).Protect([7])).ToList();
        var reader = new LinuxFileSecretProtector(folder);
        Assert.All(blobs, b => Assert.Equal([7], reader.Unprotect(b)));
        Assert.Single(Directory.GetFiles(folder));
    }

    [LinuxFact]
    public void A_loose_existing_folder_is_tightened_to_0700()
    {
        using var s = new Scratch();
        var folder = s.Combine("secrets");
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(folder, OwnerOnlyFiles.FolderMode | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        new LinuxFileSecretProtector(folder).Protect([1]);
        Assert.Equal(OwnerOnlyFiles.FolderMode, File.GetUnixFileMode(folder));
    }

    [LinuxFact]
    public void Atomic_write_never_replaces_without_replace_and_replaces_with_owner_only_mode()
    {
        using var s = new Scratch();
        var path = s.Write("f", "old");
        File.SetUnixFileMode(path, OwnerOnlyFiles.FileMode | UnixFileMode.OtherRead);
        Assert.False(OwnerOnlyFiles.WriteAtomically(path, [1, 2], replace: false));
        Assert.Equal("old", File.ReadAllText(path));
        Assert.False(OwnerOnlyFiles.IsOwnerOnly(path));

        Assert.True(OwnerOnlyFiles.WriteAtomically(path, [1, 2], replace: true));
        Assert.Equal([1, 2], File.ReadAllBytes(path));
        Assert.Equal(OwnerOnlyFiles.FileMode, File.GetUnixFileMode(path));
        Assert.Equal([path], Directory.GetFiles(s.Path));

        var fresh = s.Combine("g");
        Assert.True(OwnerOnlyFiles.WriteAtomically(fresh, [3], replace: false));
        Assert.Equal(OwnerOnlyFiles.FileMode, File.GetUnixFileMode(fresh));
    }

    [LinuxFact]
    public void Single_instance_lock_is_exclusive_until_released()
    {
        using var s = new Scratch();
        var path = s.Combine("state", "host.lock");
        using var first = SingleInstanceLock.TryAcquire(path);
        Assert.NotNull(first);
        Assert.Null(SingleInstanceLock.TryAcquire(path));
        first!.Dispose();
        using var again = SingleInstanceLock.TryAcquire(path);
        Assert.NotNull(again);
    }
}
