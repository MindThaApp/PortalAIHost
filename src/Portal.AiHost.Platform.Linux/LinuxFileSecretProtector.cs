using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Remote.Client;

namespace Portal.AiHost.Platform.Linux;

/// <summary>
/// At-rest protection for the host key and small secrets on Linux: AES-256-GCM under a random master key that lives in
/// a file only the owner can read (<c>0600</c>, in a <c>0700</c> folder). A blob is <c>version | nonce | tag | ciphertext</c>;
/// the purpose is the associated data, so a blob made for one purpose does not open under another. It keeps other local
/// users and stray copies of the data folder out; like DPAPI it does not stop the same user or root.
/// </summary>
public sealed class LinuxFileSecretProtector : IHostKeyProtector, ISecretProtector
{
    public const string MasterKeyFileName = "master.key";
    private const byte Version = 1;
    private const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int KeyReadAttempts = 5;
    private const int KeyReadDelayMs = 20;

    private static readonly UnixFileMode OwnerOnlyFile = OwnerOnlyFiles.FileMode;

    private readonly string _folder;
    private readonly byte[] _purpose;
    private readonly Lazy<byte[]> _key;

    public LinuxFileSecretProtector(string secretsFolder, string purpose = "host-key")
    {
        ArgumentException.ThrowIfNullOrEmpty(secretsFolder);
        ArgumentException.ThrowIfNullOrEmpty(purpose);
        _folder = secretsFolder;
        _purpose = Encoding.UTF8.GetBytes("PortalAIHost.v1." + purpose);
        _key = new Lazy<byte[]>(LoadOrCreateKey, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>A protector for another purpose that shares this protector's master key.</summary>
    public LinuxFileSecretProtector ForPurpose(string purpose) => new(_folder, purpose);

    public string MasterKeyPath => Path.Combine(_folder, MasterKeyFileName);

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var key = _key.Value;
        var output = new byte[1 + NonceBytes + TagBytes + plaintext.Length];
        output[0] = Version;
        var nonce = output.AsSpan(1, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagBytes);
        aes.Encrypt(nonce, plaintext, output.AsSpan(1 + NonceBytes + TagBytes), output.AsSpan(1 + NonceBytes, TagBytes), _purpose);
        return output;
    }

    public byte[] Unprotect(byte[] protectedData)
    {
        ArgumentNullException.ThrowIfNull(protectedData);
        if (protectedData.Length < 1 + NonceBytes + TagBytes || protectedData[0] != Version)
        {
            throw new HostKeyDamagedException("The protected blob is not in the expected format.");
        }

        var key = _key.Value;
        var data = protectedData.AsSpan();
        var plain = new byte[protectedData.Length - 1 - NonceBytes - TagBytes];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(data.Slice(1, NonceBytes), data[(1 + NonceBytes + TagBytes)..], data.Slice(1 + NonceBytes, TagBytes), plain, _purpose);
        }
        catch (AuthenticationTagMismatchException ex)
        {
            throw new HostKeyDamagedException("The protected blob cannot be opened with this host's key.", ex);
        }

        return plain;
    }

    private byte[] LoadOrCreateKey()
    {
        CreateOwnerOnlyFolder(_folder);
        // File.Move without replace is not atomic on every platform (check, then rename), so two first starts could each
        // "win" and leave blobs under a key that was then replaced. One creator at a time, across threads and processes.
        using var gate = AcquireCreateLock(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_folder))!, "secrets.create.lock"));
        return LoadOrCreateKeyLocked();
    }

    private static FileStream AcquireCreateLock(string path)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            try
            {
                return new FileStream(path, new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                    UnixCreateMode = OwnerOnlyFile,
                });
            }
            catch (IOException) when (DateTime.UtcNow < until)
            {
                Thread.Sleep(5);
            }
        }
    }

    private byte[] LoadOrCreateKeyLocked()
    {
        var path = MasterKeyPath;
        for (var attempt = 0; ; attempt++)
        {
            if (!File.Exists(path))
            {
                // Written beside the final name and renamed into place without replacing: a racing process either wins
                // (and we read its key below) or loses; nobody ever sees a half-written key under the final name.
                var key = RandomNumberGenerator.GetBytes(KeyBytes);
                if (OwnerOnlyFiles.WriteAtomically(path, key, replace: false))
                {
                    return key;
                }

                if (attempt >= KeyReadAttempts)
                {
                    throw new IOException($"The master key file {path} could neither be created nor read.");
                }

                continue;
            }

            var existing = File.ReadAllBytes(path);
            if (existing.Length == KeyBytes)
            {
                TightenMode(path);
                return existing;
            }

            // A short file may still be being written by an older version; give it a moment. Never replace a key file
            // that exists: replacing it would orphan every blob made with it.
            if (existing.Length > KeyBytes || attempt >= KeyReadAttempts - 1)
            {
                throw new IOException(
                    $"The master key file {path} holds {existing.Length} bytes instead of {KeyBytes}; it was left untouched.");
            }

            Thread.Sleep(KeyReadDelayMs * (attempt + 1));
        }
    }

    /// <summary>Creates the folder with mode <c>0700</c>, or tightens an existing one; throws when it cannot be made owner-only.</summary>
    public static void CreateOwnerOnlyFolder(string folder) => OwnerOnlyFiles.EnsureFolder(folder);

    private static void TightenMode(string path)
    {
        if ((File.GetUnixFileMode(path) & ~OwnerOnlyFile) != 0)
        {
            File.SetUnixFileMode(path, OwnerOnlyFile);
        }
    }
}
