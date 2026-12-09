using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Api;

/// <summary>
/// Which routes a tool token may call (docs/design/tool-tokens.md). Default deny: a route that no granted scope covers
/// is refused, so new routes stay closed to tools until they are added here.
/// </summary>
public static class ToolRouteScopes
{
    public static bool Allows(ToolGrant grant, string method, string path)
    {
        ArgumentNullException.ThrowIfNull(grant);
        bool Has(string scope) => grant.Scopes.Contains(scope, StringComparer.Ordinal);

        // Read-only status and model information: always allowed.
        if (method == "GET" && path is Routes.Status or Routes.Capabilities or Routes.Models or Routes.Health
                or Routes.Performance or Routes.Ping)
        {
            return true;
        }

        if (method == "POST" && path is Routes.ChatCompletions or Routes.Tokenize or Routes.Warmup)
        {
            return Has(ToolScopes.Chat);
        }

        if (method == "POST" && path is Routes.Embeddings or Routes.Rerank)
        {
            return Has(ToolScopes.Embeddings);
        }

        if (path.StartsWith("/host/image/", StringComparison.Ordinal))
        {
            return Has(ToolScopes.Images);
        }

        if (path.StartsWith("/host/video/", StringComparison.Ordinal))
        {
            return Has(ToolScopes.Video);
        }

        if (path == Routes.MediaEncoders || path == Routes.Uploads ||
            path.StartsWith(Routes.Uploads + "/", StringComparison.Ordinal))
        {
            return Has(ToolScopes.Images) || Has(ToolScopes.Video);
        }

        if (path == Routes.Voices || path.StartsWith(Routes.Voices + "/", StringComparison.Ordinal) ||
            path == Routes.SpeechJobs || path.StartsWith(Routes.SpeechJobs + "/", StringComparison.Ordinal))
        {
            return Has(ToolScopes.Speech);
        }

        // Ease-off, faces, picture embeddings, device model control, auth routes and anything new: never for tools.
        return false;
    }
}

/// <summary>
/// Requests per minute (sliding window) and requests in flight, per tool token. In memory only: a host restart starts
/// every token with a fresh minute.
/// </summary>
public sealed class ToolRequestLimiter(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, State> _states = new(StringComparer.Ordinal);

    /// <summary>Takes one request slot or throws 429 tool_limit_reached. Dispose the lease when the request ends.</summary>
    public IDisposable Enter(string tokenId, ToolGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (!_states.TryGetValue(tokenId, out var state))
            {
                _states[tokenId] = state = new State();
            }

            while (state.Recent.Count > 0 && now - state.Recent.Peek() >= Window)
            {
                state.Recent.Dequeue();
            }

            if (state.Running >= grant.MaxConcurrent)
            {
                throw Limit("concurrent", "This tool token already has its most requests running.", 1000);
            }

            if (state.Recent.Count >= grant.RequestsPerMinute)
            {
                var wait = state.Recent.Peek() + Window - now;
                throw Limit("per_minute", "This tool token used its requests for this minute.",
                    (int)Math.Clamp(Math.Ceiling(wait.TotalMilliseconds), 1000, 60_000));
            }

            state.Recent.Enqueue(now);
            state.Running++;
            return new Lease(this, state);
        }
    }

    private void Leave(State state)
    {
        lock (_gate)
        {
            state.Running--;
        }
    }

    private static ApiException Limit(string reason, string message, int retryAfterMs) =>
        new(ErrorCodes.ToolLimitReached, message, retryAfterMs: retryAfterMs)
        {
            Details = new Dictionary<string, JsonElement>
            {
                ["reason"] = JsonSerializer.SerializeToElement(reason, AiHostJsonContext.Default.String),
            },
        };

    private sealed class State
    {
        public Queue<DateTimeOffset> Recent { get; } = new();
        public int Running { get; set; }
    }

    private sealed class Lease(ToolRequestLimiter owner, State state) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                owner.Leave(state);
            }
        }
    }
}
