using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace PortalAIHost.LinuxService;

/// <summary>The one-page HTML view of <c>/status.json</c>. Every value is HTML-encoded; there is no script.</summary>
internal static class StatusPage
{
    public static string Html(JsonObject status)
    {
        var sb = new StringBuilder();
        sb.Append("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
          .Append("<meta http-equiv=\"refresh\" content=\"10\"><title>Portal AI Host</title><style>")
          .Append("body{font:15px system-ui,sans-serif;margin:2rem auto;max-width:44rem;padding:0 1rem;color:#1b1b1b;background:#fff}")
          .Append("@media(prefers-color-scheme:dark){body{color:#e8e8e8;background:#161616}}")
          .Append("h1{font-size:1.4rem}h2{font-size:1.05rem;margin-top:1.6rem}table{border-collapse:collapse;width:100%}")
          .Append("td,th{text-align:left;padding:.3rem .5rem;border-bottom:1px solid #8884}code{font-family:ui-monospace,monospace}")
          .Append("</style></head><body><h1>Portal AI Host</h1><p>Linux, version ").Append(E(status["version"])).Append(". API at <code>")
          .Append(E(status["api_url"])).Append("</code>.</p><h2>Engines</h2><table>");
        foreach (var (kind, node) in status["engines"]!.AsObject())
        {
            sb.Append("<tr><td>").Append(E(kind)).Append("</td><td>").Append(E(node!["state"])).Append("</td><td>")
              .Append(E(node["model"])).Append("</td></tr>");
        }

        sb.Append("</table><p>Engine builds present: ");
        sb.Append(string.Join(", ", status["engine_files"]!.AsObject().Select(f => WebUtility.HtmlEncode(f.Key) + (f.Value!.GetValue<bool>() ? " yes" : " no"))));
        sb.Append("</p><h2>Models</h2><table>");
        foreach (var m in status["installed_models"]!.AsArray())
        {
            sb.Append("<tr><td>").Append(E(m!["name"])).Append("</td><td>").Append(E(m["kind"])).Append("</td><td>")
              .Append(E(m["id"])).Append("</td></tr>");
        }

        var remote = status["remote"]!;
        sb.Append("</table><h2>Other devices</h2><p>")
          .Append(remote["enabled"]!.GetValue<bool>() ? "On" : "Off").Append(", port ").Append(E(remote["port"]))
          .Append(", ").Append(E(remote["paired_devices"])).Append(" paired. Addresses: ")
          .Append(string.Join(", ", remote["addresses"]!.AsArray().Select(a => WebUtility.HtmlEncode(a?.ToString() ?? ""))))
          .Append(".</p><p>Pending access requests: ").Append(E(status["pending_access_requests"]))
          .Append(". Pair a device with <code>portal-ai-host pair</code>.</p></body></html>");
        return sb.ToString();
    }

    private static string E(JsonNode? node) => WebUtility.HtmlEncode(node?.ToString() ?? "");
}
