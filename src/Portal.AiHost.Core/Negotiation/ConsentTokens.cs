using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>Result of redeeming a consent token.</summary>
public enum ConsentCheck
{
    /// <summary>Valid; the token is now used up.</summary>
    Ok,

    /// <summary>Never issued, or forgotten.</summary>
    Unknown,

    /// <summary>Older than its 15 minutes.</summary>
    Expired,

    /// <summary>Already redeemed once.</summary>
    Used,

    /// <summary>Issued for another negotiation, model, app or device. The token stays valid for its owner.</summary>
    Mismatch,
}

/// <summary>
/// Download consent tokens (ratified answer 3): each is bound to exactly one negotiation, one model and one app (and the
/// device that asked, when a device asked), expires after 15 minutes and can be redeemed once. Memory only.
/// </summary>
public sealed class ConsentTokens(TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(Contracts.NegotiationDefaults.ConsentMinutes);

    private readonly ConcurrentDictionary<string, Entry> _tokens = new(StringComparer.Ordinal);

    /// <summary>Issues a token bound to the four values.</summary>
    public (string Token, DateTimeOffset ExpiresAt) Issue(string negotiationId, string modelId, string appId, string? deviceId)
    {
        ArgumentException.ThrowIfNullOrEmpty(negotiationId);
        ArgumentException.ThrowIfNullOrEmpty(modelId);
        ArgumentException.ThrowIfNullOrEmpty(appId);
        Sweep();
        var token = "cns_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var expires = time.GetUtcNow() + Lifetime;
        _tokens[token] = new Entry(negotiationId, modelId, appId, deviceId, expires);
        return (token, expires);
    }

    /// <summary>
    /// Checks the token against all four values and, when every one matches and it is fresh and unused, uses it up. A
    /// mismatch never uses the token up, so another app guessing ids cannot spend the rightful owner's consent.
    /// </summary>
    public ConsentCheck Redeem(string? token, string negotiationId, string modelId, string appId, string? deviceId)
    {
        if (string.IsNullOrEmpty(token) || !_tokens.TryGetValue(token, out var e))
        {
            return ConsentCheck.Unknown;
        }

        if (!string.Equals(e.NegotiationId, negotiationId, StringComparison.Ordinal) ||
            !string.Equals(e.ModelId, modelId, StringComparison.Ordinal) ||
            !string.Equals(e.AppId, appId, StringComparison.Ordinal) ||
            !string.Equals(e.DeviceId, deviceId, StringComparison.Ordinal))
        {
            return ConsentCheck.Mismatch;
        }

        if (time.GetUtcNow() >= e.ExpiresAt)
        {
            _tokens.TryRemove(token, out _);
            return ConsentCheck.Expired;
        }

        lock (e)
        {
            if (e.Used)
            {
                return ConsentCheck.Used;
            }

            e.Used = true;
        }

        return ConsentCheck.Ok;
    }

    /// <summary>Forgets every token of a negotiation (it ended or was cancelled).</summary>
    public void Revoke(string negotiationId)
    {
        foreach (var (token, e) in _tokens)
        {
            if (e.NegotiationId == negotiationId)
            {
                _tokens.TryRemove(token, out _);
            }
        }
    }

    /// <summary>Drops expired tokens that are no longer of any use (used ones are kept until they expire, to answer "used").</summary>
    public void Sweep()
    {
        var now = time.GetUtcNow();
        foreach (var (token, e) in _tokens)
        {
            if (now >= e.ExpiresAt)
            {
                _tokens.TryRemove(token, out _);
            }
        }
    }

    private sealed class Entry(string negotiationId, string modelId, string appId, string? deviceId, DateTimeOffset expiresAt)
    {
        public string NegotiationId { get; } = negotiationId;
        public string ModelId { get; } = modelId;
        public string AppId { get; } = appId;
        public string? DeviceId { get; } = deviceId;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;
        public bool Used { get; set; }
    }
}
