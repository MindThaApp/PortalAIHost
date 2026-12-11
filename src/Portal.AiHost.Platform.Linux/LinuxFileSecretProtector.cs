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

    private static readonly UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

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
        var path = MasterKeyPath;
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length != KeyBytes)
            {
                // Never replace a key file that exists: replacing it would orphan every blob made with it.
                throw new IOException("The master key file has an unexpected size; it was left untouched.");
            }

            TightenMode(path);
            return existing;
        }

        var key = RandomNumberGenerator.GetBytes(KeyBytes);
        try
        {
            // CreateNew: a second process racing us cannot overwrite a key the first one already wrote.
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                UnixCreateMode = OwnerOnlyFile,
            };
            using (var stream = new FileStream(path, options))
            {
                stream.Write(key);
                stream.Flush(flushToDisk: true);
            }

            return key;
        }
        catch (IOException) when (File.Exists(path))
        {
            return File.ReadAllBytes(path);
        }
    }

    /// <summary>Creates the folder with mode <c>0700</c> when it is missing; an existing folder is left as it is.</summary>
    public static void CreateOwnerOnlyFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder, OwnerOnlyFolder);
        }
    }

    private static void TightenMode(string path)
    {
        if ((File.GetUnixFileMode(path) & ~OwnerOnlyFile) != 0)
        {
            File.SetUnixFileMode(path, OwnerOnlyFile);
        }
    }
}
