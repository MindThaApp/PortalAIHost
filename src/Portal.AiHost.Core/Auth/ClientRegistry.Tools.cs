using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Auth;

/// <summary>
/// Tool tokens (docs/design/tool-tokens.md): made only by the user in the host (control pipe), never over HTTP.
/// </summary>
public interface IToolTokens
{
    /// <summary>The "Tool access" switch. Off by default.</summary>
    bool ToolAccessEnabled { get; }

    /// <summary>The switch and every tool token, without token text.</summary>
    ToolTokenListing ListToolTokens();

    /// <summary>Turns tool access on or off. Tokens are kept either way.</summary>
    Task SetToolAccessAsync(bool enabled, CancellationToken ct);

    /// <summary>Mints a token with the limits the user approved. The answer is the only place its text appears.</summary>
    Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct);

    /// <summary>Revokes one tool token; its next request is refused with token_revoked.</summary>
    Task RevokeToolTokenAsync(string tokenId, CancellationToken ct);
}

/// <summary>Fixed ranges of tool token limits.</summary>
public static class ToolTokenLimits
{
    /// <summary>App id prefix of a tool token's principal. A colon never appears in an approved app id.</summary>
    public const string AppIdPrefix = "tool:";

    public const int MaxNameLength = 64;
    public const int MinRequestsPerMinute = 1;
    public const int MaxRequestsPerMinute = 600;
    public const int MinConcurrent = 1;
    public const int MaxConcurrent = 8;
    public const int MinExpiryDays = 1;
    public const int MaxExpiryDays = 365;

    /// <summary>Most tool tokens that may be active (not revoked, not expired) at once.</summary>
    public const int MaxActiveTokens = 16;
}

public sealed partial class ClientRegistry : IToolTokens
{
    // Decoded digests, parallel to _data.ToolTokens (same order).
    private readonly List<byte[]> _toolDigests = new();

    private static byte[] DecodeDigest(string text)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return [];
        }
    }

    public bool ToolAccessEnabled
    {
        get
        {
            lock (_gate)
            {
                EnsureReadyLocked();
                return _data.ToolAccessEnabled;
            }
        }
    }

    public ToolTokenListing ListToolTokens()
    {
        lock (_gate)
        {
            EnsureReadyLocked();
            var now = _time.GetUtcNow();
            return new ToolTokenListing
            {
                Enabled = _data.ToolAccessEnabled,
                Tokens = _data.ToolTokens.Select(t => Summary(t, now)).ToList(),
            };
        }
    }

    public Task SetToolAccessAsync(bool enabled, CancellationToken ct)
    {
        lock (_gate)
        {
            EnsureReadyLocked();
            var before = _data.ToolAccessEnabled;
            if (before == enabled)
            {
                return Task.CompletedTask;
            }

            _data.ToolAccessEnabled = enabled;
            try
            {
                SaveLocked();
            }
            catch
            {
                _data.ToolAccessEnabled = before;
                throw;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var scopes = ValidateToolCreate(request);

        lock (_gate)
        {
            EnsureReadyLocked();
            if (!_data.ToolAccessEnabled)
            {
                throw new ApiException(ErrorCodes.FeatureDisabled, "Tool access is switched off.");
            }

            var now = _time.GetUtcNow();
            if (_data.ToolTokens.Count(t => IsActive(t, now)) >= ToolTokenLimits.MaxActiveTokens)
            {
                throw new ApiException(ErrorCodes.InvalidRequest,
                    $"At most {ToolTokenLimits.MaxActiveTokens} tool tokens can be active. Revoke one first.");
            }

            var token = TokenFormat.NewToken();
            var digest = _hasher!.Hash(token);
            var record = new StoredToolToken
            {
                TokenId = NewTokenIdLocked(),
                TokenHash = Convert.ToBase64String(digest),
                Name = request.Name.Trim(),
                Scopes = scopes,
                RequestsPerMinute = request.RequestsPerMinute,
                MaxConcurrent = request.MaxConcurrent,
                CreatedAt = now,
                ExpiresAt = request.ExpiresInDays is { } days ? now.AddDays(days) : null,
            };

            _data.ToolTokens.Add(record);
            _toolDigests.Add(digest);
            try
            {
                SaveLocked();
            }
            catch
            {
                // Not persisted: undo, so a token the host would forget is never handed out.
                _data.ToolTokens.RemoveAt(_data.ToolTokens.Count - 1);
                _toolDigests.RemoveAt(_toolDigests.Count - 1);
                throw;
            }

            Audit(AuthAuditKind.TokenIssued, now, ToolTokenLimits.AppIdPrefix + record.TokenId, null, record.TokenId, "tool");
            return Task.FromResult(new ToolTokenCreated { Token = token, Summary = Summary(record, now) });
        }
    }

    public Task RevokeToolTokenAsync(string tokenId, CancellationToken ct)
    {
        lock (_gate)
        {
            EnsureReadyLocked();
            var record = _data.ToolTokens.FirstOrDefault(t => t.TokenId == tokenId) ??
                throw new ApiException(ErrorCodes.NotFound, "Unknown token id.");
            if (record.Revoked)
            {
                return Task.CompletedTask;
            }

            var now = _time.GetUtcNow();
            record.Revoked = true;
            record.RevokedAt = now;
            try
            {
                SaveLocked();
            }
            catch
            {
                record.Revoked = false;
                record.RevokedAt = null;
                throw;
            }

            Audit(AuthAuditKind.TokenRevoked, now, ToolTokenLimits.AppIdPrefix + record.TokenId, null, record.TokenId, "tool");
        }

        return Task.CompletedTask;
    }

    /// <summary>Checks a matched tool token. Called under the lock from <see cref="ValidateAsync"/>.</summary>
    private TokenValidation ValidateToolLocked(StoredToolToken tool)
    {
        var now = _time.GetUtcNow();
        if (tool.Revoked)
        {
            return Rejected(tool.TokenId, "revoked", ErrorCodes.TokenRevoked);
        }

        if (tool.ExpiresAt is { } expires && now >= expires)
        {
            return Rejected(tool.TokenId, "expired", ErrorCodes.TokenExpired);
        }

        if (!_data.ToolAccessEnabled)
        {
            return Rejected(tool.TokenId, "tool_access_off", ErrorCodes.ToolAccessOff);
        }

        tool.LastUsedAt = now;
        if (!_lastUsedWritten.TryGetValue(tool.TokenId, out var written) || now - written >= _options.LastUsedWriteInterval)
        {
            _lastUsedWritten[tool.TokenId] = now;
            if (!TrySaveLocked())
            {
                _lastUsedWritten.Remove(tool.TokenId);
            }
        }

        return new TokenValidation(
            new ClientPrincipal(ToolTokenLimits.AppIdPrefix + tool.TokenId, ClientPrincipal.LocalDevice, Transport.Loopback,
                tool.TokenId)
            {
                Tool = new ToolGrant(tool.Name, tool.Scopes.ToArray(), tool.RequestsPerMinute, tool.MaxConcurrent,
                    tool.ExpiresAt),
            },
            null);
    }

    private static bool IsActive(StoredToolToken t, DateTimeOffset now) =>
        !t.Revoked && (t.ExpiresAt is not { } e || now < e);

    private static ToolTokenSummary Summary(StoredToolToken t, DateTimeOffset now) => new()
    {
        TokenId = t.TokenId,
        Name = t.Name,
        Scopes = t.Scopes.ToList(),
        RequestsPerMinute = t.RequestsPerMinute,
        MaxConcurrent = t.MaxConcurrent,
        CreatedAt = t.CreatedAt,
        ExpiresAt = t.ExpiresAt,
        LastUsedAt = t.LastUsedAt,
        Revoked = t.Revoked,
        Expired = t.ExpiresAt is { } e && now >= e,
    };

    private static List<string> ValidateToolCreate(ToolTokenCreate request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > ToolTokenLimits.MaxNameLength ||
            !TextRules.IsDisplaySafe(request.Name))
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"name is required, at most {ToolTokenLimits.MaxNameLength} characters, with no control characters.", "name");
        }

        var scopes = (request.Scopes ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (scopes.Count == 0 || scopes.Any(s => !ToolScopes.IsValid(s)))
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                "scopes must list at least one of: " + string.Join(", ", ToolScopes.All) + ".", "scopes");
        }

        if (request.RequestsPerMinute is < ToolTokenLimits.MinRequestsPerMinute or > ToolTokenLimits.MaxRequestsPerMinute)
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"requests_per_minute must be {ToolTokenLimits.MinRequestsPerMinute}-{ToolTokenLimits.MaxRequestsPerMinute}.",
                "requests_per_minute");
        }

        if (request.MaxConcurrent is < ToolTokenLimits.MinConcurrent or > ToolTokenLimits.MaxConcurrent)
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"max_concurrent must be {ToolTokenLimits.MinConcurrent}-{ToolTokenLimits.MaxConcurrent}.", "max_concurrent");
        }

        if (request.ExpiresInDays is < ToolTokenLimits.MinExpiryDays or > ToolTokenLimits.MaxExpiryDays)
        {
            throw new ApiException(ErrorCodes.InvalidRequest,
                $"expires_in_days must be {ToolTokenLimits.MinExpiryDays}-{ToolTokenLimits.MaxExpiryDays}, or null for no expiry.",
                "expires_in_days");
        }

        return scopes;
    }
}
