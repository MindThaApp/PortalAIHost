using System.Diagnostics;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// One embeddings or rerank request seen by the dashboard. Timing uses a monotonic <see cref="Stopwatch"/> started when the
/// engine starts. Only the model id, the kind, the engine's own prompt-token count, the active time and a fixed error code
/// are recorded; no input text reaches the store. A null store makes every call a no-op, and nothing here throws into the
/// request. <see cref="Record"/> writes once: a success or failure as a request, or a failure before the engine started as
/// an error only. A cancelled request records nothing.
/// </summary>
internal sealed class DashboardCall(DashboardStore? store, string kind, string modelId)
{
    public const string RerankKind = "rerank";

    private Stopwatch? _watch;
    private long _tokens;
    private bool _succeeded;
    private string? _error;
    private bool _recorded;

    public void Start() => _watch = Stopwatch.StartNew();

    public void Succeed(long promptTokens)
    {
        _tokens = Math.Max(0, promptTokens);
        _succeeded = true;
    }

    public void Fail(Exception ex)
    {
        _error = ex switch
        {
            ApiException api => api.Code,
            EngineException engine => engine.ErrorCode,
            OperationCanceledException => null,
            _ => ErrorCodes.EngineError,
        };
    }

    public void Record()
    {
        if (store is null || _recorded || (!_succeeded && _error is null))
        {
            return;
        }

        _recorded = true;
        try
        {
            if (_watch is null)
            {
                store.RecordError(kind, modelId, _error);
            }
            else
            {
                store.RecordRequest(kind, modelId, _tokens, 0, null, null, null, _watch.ElapsedMilliseconds, _error);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Metrics never fail a request.
        }
    }
}
