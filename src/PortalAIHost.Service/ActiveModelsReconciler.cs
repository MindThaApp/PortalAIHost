using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Settings;

namespace PortalAIHost.Service;

/// <summary>
/// Atomically re-points <c>active-models.json</c> entries (chat, embedding, etc.) when startup
/// reconciliation merges or renames model entry IDs.
/// </summary>
internal static class ActiveModelsReconciler
{
    public static string ResolveRedirect(string id, IReadOnlyDictionary<string, string> idRedirects)
    {
        var current = id;
        var seen = new HashSet<string>(StringComparer.Ordinal) { current };
        while (idRedirects.TryGetValue(current, out var next) && !string.IsNullOrWhiteSpace(next) && seen.Add(next))
        {
            current = next;
        }

        return current;
    }

    public static bool TryReconcileFile(
        string activeModelsPath,
        IReadOnlyDictionary<string, string> idRedirects,
        out Dictionary<string, string> updatedMap)
    {
        updatedMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(activeModelsPath) || idRedirects.Count == 0 || !File.Exists(activeModelsPath))
        {
            return false;
        }

        Dictionary<string, string>? map;
        try
        {
            map = JsonSerializer.Deserialize(File.ReadAllBytes(activeModelsPath), ServiceJsonContext.Default.DictionaryStringString);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return false;
        }

        if (map is null || map.Count == 0)
        {
            return false;
        }

        var changed = false;
        foreach (var (kind, id) in map)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var resolved = ResolveRedirect(id, idRedirects);
            updatedMap[kind] = resolved;
            if (!string.Equals(resolved, id, StringComparison.Ordinal))
            {
                changed = true;
            }
        }

        if (!changed)
        {
            return false;
        }

        AtomicFile.WriteAllBytes(
            activeModelsPath,
            JsonSerializer.SerializeToUtf8Bytes(updatedMap, ServiceJsonContext.Default.DictionaryStringString));
        return true;
    }
}
