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
