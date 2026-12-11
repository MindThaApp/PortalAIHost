using System.Text;
using PortalAIHost.LinuxService;

namespace Portal.AiHost.Compat.Tests;

/// <summary>The admin token file is written through a 0600 temp file and a rename; a token others could read is replaced.</summary>
public sealed class AdminTokenFileTests : IDisposable
{
    private static readonly UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly TempFolder _root = new();

    public void Dispose() => _root.Dispose();

    private string TokenPath => Path.Combine(_root.Path, "secrets", StatusServer.AdminTokenFileName);

    [LinuxFact]
    public void A_new_token_is_owner_only_and_leaves_no_temp_file()
    {
        var token = StatusServer.LoadOrCreateToken(TokenPath);
        Assert.True(token.Length >= 32);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(TokenPath));
        Assert.Equal([TokenPath], Directory.GetFiles(Path.GetDirectoryName(TokenPath)!));
        Assert.Equal(token, StatusServer.LoadOrCreateToken(TokenPath));
    }

    [LinuxFact]
    public void A_token_others_could_read_is_replaced_by_an_owner_only_one()
    {
        var first = StatusServer.LoadOrCreateToken(TokenPath);
        File.SetUnixFileMode(TokenPath, OwnerOnly | UnixFileMode.OtherRead);
        var second = StatusServer.LoadOrCreateToken(TokenPath);
        Assert.NotEqual(first, second);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(TokenPath));
        Assert.Equal(Encoding.UTF8.GetString(second), File.ReadAllText(TokenPath));
    }

    [LinuxFact]
    public void A_loose_secrets_folder_is_tightened()
    {
        var folder = Path.GetDirectoryName(TokenPath)!;
        Directory.CreateDirectory(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        StatusServer.LoadOrCreateToken(TokenPath);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
    }
}
