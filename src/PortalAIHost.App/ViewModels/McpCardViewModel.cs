using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// The "Editors and chat apps (MCP)" card in Settings, Tool access (personal build only). It shows where the MCP server
/// program is, copies the snippet an editor needs, and starts a token with the right scopes. It never holds a token.
/// </summary>
public sealed partial class McpCardViewModel : ObservableObject
{
    public const string ExeName = "portal-ai-host-mcp.exe";
    public const string TokenVariable = "PORTAL_AI_HOST_TOOL_TOKEN";
    public const string TokenPlaceholder = "paste your tool token here";
    public const string PlaceholderPath = @"C:\Path\To\" + ExeName;

    /// <summary>The scopes the MCP server's tools need (list_models needs none).</summary>
    public static readonly string[] Scopes = ["chat", "embeddings"];

    private readonly IStrings _s;
    private readonly Action<string> _copy;
    private readonly Func<Task> _createToken;

    public McpCardViewModel(IStrings strings, string? exePath, Action<string> copyToClipboard, Func<Task> createToken)
    {
        _s = strings;
        ExePath = exePath;
        _copy = copyToClipboard;
        _createToken = createToken;
        PathLine = exePath is null ? _s.Get("Vm_McpMissing") : _s.Format("Vm_McpFound", exePath);
    }

    /// <summary>Full path of the MCP server program next to the app, or null when it is not there.</summary>
    public string? ExePath { get; }

    public bool Found => ExePath is not null;

    public string PathLine { get; }

    [ObservableProperty] private string _copyNote = "";

    /// <summary>The program next to the app, or null. Reads only.</summary>
    public static string? FindExe(string baseDirectory)
    {
        var candidate = Path.Combine(baseDirectory, ExeName);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// The snippet for an editor's MCP settings: the program's path and a placeholder where the token goes. The token is
    /// never filled in here.
    /// </summary>
    public static string BuildConfig(string? exePath)
    {
        var path = (exePath ?? PlaceholderPath).Replace("\\", "\\\\", StringComparison.Ordinal);
        return "{\n"
            + "  \"mcpServers\": {\n"
            + "    \"portal-ai-host\": {\n"
            + "      \"command\": \"" + path + "\",\n"
            + "      \"env\": { \"" + TokenVariable + "\": \"" + TokenPlaceholder + "\" }\n"
            + "    }\n"
            + "  }\n"
            + "}\n";
    }

    [RelayCommand]
    private void CopyConfig()
    {
        _copy(BuildConfig(ExePath));
        CopyNote = _s.Get("Vm_McpCopied");
    }

    [RelayCommand]
    private Task CreateToken() => _createToken();
}
