using System.Text.Json.Nodes;

namespace Portal.AiHost.Core.HomeLab;

/// <summary>
/// HomeLab keeps no secrets (docs/design/homelab-tab.md section 5). A stored file or a service with a field whose
/// name looks like a secret is refused, on load and on save, so a password can never land in homelab.json by accident.
/// </summary>
public static class HomeLabSecrets
{
    private static readonly string[] Words =
        ["password", "passwd", "pwd", "token", "secret", "credential", "authorization", "apikey", "privatekey", "bearer", "cookie"];

    /// <summary>True when the field name looks like it holds a secret (password, token, key, secret ...).</summary>
    public static bool LooksSecret(string name)
    {
        var n = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        if (n.Length == 0)
        {
            return false;
        }

        return n == "key" || n.EndsWith("key", StringComparison.Ordinal) || Words.Any(w => n.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>The first secret-looking field name anywhere in the tree, or null.</summary>
    public static string? FindSecretName(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj)
                {
                    if (LooksSecret(name))
                    {
                        return name;
                    }

                    if (FindSecretName(value) is { } inner)
                    {
                        return inner;
                    }
                }

                return null;
            case JsonArray array:
                foreach (var item in array)
                {
                    if (FindSecretName(item) is { } inner)
                    {
                        return inner;
                    }
                }

                return null;
            default:
                return null;
        }
    }

    /// <summary>True when an address carries a user name and password (http://user:pass@host) or a secret-looking query field.</summary>
    public static bool AddressCarriesSecret(string address)
    {
        if (address.Contains('@', StringComparison.Ordinal))
        {
            return true;
        }

        var q = address.IndexOf('?', StringComparison.Ordinal);
        if (q < 0)
        {
            return false;
        }

        foreach (var pair in address[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = pair.Split('=', 2)[0];
            if (LooksSecret(Uri.UnescapeDataString(name)))
            {
                return true;
            }
        }

        return false;
    }
}
