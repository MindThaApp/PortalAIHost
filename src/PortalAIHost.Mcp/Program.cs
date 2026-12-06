using PortalAIHost.Mcp;

// MCP server over stdio for Portal AI Host. stdout carries JSON-RPC only; every message for a person goes to stderr.
const string TokenVariable = "PORTAL_AI_HOST_TOOL_TOKEN";
const string UrlVariable = "PORTAL_AI_HOST_URL";

var token = Environment.GetEnvironmentVariable(TokenVariable)?.Trim();
if (string.IsNullOrEmpty(token))
{
    await Console.Error.WriteLineAsync(
        $"portal-ai-host-mcp: no tool token. Create one in Portal AI Host (Tool access), then set {TokenVariable} for this program.");
    return 2;
}

using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
{
    Timeout = Timeout.InfiniteTimeSpan,
};
var locator = new HostLocator(http, Environment.GetEnvironmentVariable(UrlVariable));
var server = new McpServer(new Tools(new HostApi(http, locator, token)), Console.Error);
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.Cancel();
};

try
{
    await server.RunAsync(new BufferedStream(Console.OpenStandardInput(), 64 * 1024), Console.OpenStandardOutput(), stop.Token);
}
catch (OperationCanceledException)
{
}

return 0;
