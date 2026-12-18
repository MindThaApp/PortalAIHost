using System.Net.WebSockets;
using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends.ComfyUi;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class ComfyUiWebSocketProgressTests
{
    [Fact]
    public void BuildWebSocketUri_ConvertsHttpToWs_AndEscapesClientId()
    {
        var address = ComfyUiGuard.Parse("http://127.0.0.1:8188", out _)!;
        var uri = ComfyUiWebSocketProgress.BuildWebSocketUri(address, "job 1/a");
        Assert.Equal("ws://127.0.0.1:8188/ws?clientId=job%201%2Fa", uri.AbsoluteUri);
    }

    [Fact]
    public void TryParseMessage_ParsesStatus()
    {
        const string json = """{"type":"status","data":{"status":{"exec_info":{"queue_remaining":3}}}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(ComfyUiWsMessageKind.Status, msg.Kind);
        Assert.Equal(3, msg.QueueRemaining);

        var portalEvent = ComfyUiWebSocketProgress.ToPortalProgressEvent(msg);
        Assert.NotNull(portalEvent);
        Assert.Equal(ProgressEvents.Queued, portalEvent.Event);
        Assert.Equal(3, portalEvent.Position);
    }

    [Fact]
    public void TryParseMessage_StatusNegativeQueueClampedToZero()
    {
        const string json = """{"type":"status","data":{"status":{"exec_info":{"queue_remaining":-4}}}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(0, msg.QueueRemaining);
    }

    [Fact]
    public void TryParseMessage_ParsesExecuting_ActiveAndFinished()
    {
        const string activeJson = """{"type":"executing","data":{"node":"3","prompt_id":"p-1"}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(activeJson, out var active));
        Assert.NotNull(active);
        Assert.Equal(ComfyUiWsMessageKind.Executing, active.Kind);
        Assert.Equal("3", active.NodeId);
        Assert.Equal("p-1", active.PromptId);
        Assert.False(active.IsExecutionFinished);

        var gpActive = ComfyUiWebSocketProgress.ToGenerationProgress(active);
        Assert.NotNull(gpActive);
        Assert.Equal(GenerationStages.Sampling, gpActive.Stage);
        Assert.Equal(0.0, gpActive.Fraction);

        var peActive = ComfyUiWebSocketProgress.ToPortalProgressEvent(active);
        Assert.NotNull(peActive);
        Assert.Equal(ProgressEvents.Started, peActive.Event);

        const string doneJson = """{"type":"executing","data":{"node":null,"prompt_id":"p-1"}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(doneJson, out var done));
        Assert.NotNull(done);
        Assert.Equal(ComfyUiWsMessageKind.Executing, done.Kind);
        Assert.Null(done.NodeId);
        Assert.True(done.IsExecutionFinished);

        var gpDone = ComfyUiWebSocketProgress.ToGenerationProgress(done);
        Assert.NotNull(gpDone);
        Assert.Equal(GenerationStages.Saving, gpDone.Stage);
        Assert.Equal(1.0, gpDone.Fraction);
    }

    [Fact]
    public void TryParseMessage_ParsesProgress_AndMapsToHostProgress()
    {
        const string json = """{"type":"progress","data":{"value":5,"max":20,"prompt_id":"p-2","node":"3"}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(ComfyUiWsMessageKind.Progress, msg.Kind);
        Assert.Equal("p-2", msg.PromptId);
        Assert.Equal("3", msg.NodeId);
        Assert.Equal(5, msg.Step);
        Assert.Equal(20, msg.Steps);
        Assert.Equal(0.25, msg.Fraction);

        var gp = ComfyUiWebSocketProgress.ToGenerationProgress(msg);
        Assert.NotNull(gp);
        Assert.Equal(GenerationStages.Sampling, gp.Stage);
        Assert.Equal(5, gp.Step);
        Assert.Equal(20, gp.Steps);
        Assert.Equal(0.25, gp.Fraction);

        var pe = ComfyUiWebSocketProgress.ToPortalProgressEvent(msg);
        Assert.NotNull(pe);
        Assert.Equal(ProgressEvents.Loading, pe.Event);
        Assert.Equal(0.25, pe.Progress);
    }

    [Fact]
    public void TryParseMessage_ParsesExecuted()
    {
        const string json = """{"type":"executed","data":{"node":"9","prompt_id":"p-3","output":{"images":[]}}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(ComfyUiWsMessageKind.Executed, msg.Kind);
        Assert.Equal("9", msg.NodeId);
        Assert.Equal("p-3", msg.PromptId);

        var gp = ComfyUiWebSocketProgress.ToGenerationProgress(msg);
        Assert.NotNull(gp);
        Assert.Equal(GenerationStages.Saving, gp.Stage);
        Assert.Equal(1.0, gp.Fraction);
    }

    [Fact]
    public void TryParseMessage_ParsesExecutionError()
    {
        const string json = """
        {
          "type": "execution_error",
          "data": {
            "prompt_id": "p-4",
            "node_id": "3",
            "node_type": "KSampler",
            "exception_message": "CUDA out of memory",
            "exception_type": "OutOfMemoryError"
          }
        }
        """;
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(ComfyUiWsMessageKind.ExecutionError, msg.Kind);
        Assert.Equal("p-4", msg.PromptId);
        Assert.Equal("3", msg.NodeId);
        Assert.Equal("KSampler", msg.NodeType);
        Assert.Equal("CUDA out of memory", msg.ErrorMessage);
    }

    [Fact]
    public void TryParseMessage_ParsesExecutionInterrupted()
    {
        const string json = """{"type":"execution_interrupted","data":{"prompt_id":"p-5","node_id":"3","node_type":"KSampler"}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(json, out var msg));
        Assert.NotNull(msg);
        Assert.Equal(ComfyUiWsMessageKind.ExecutionInterrupted, msg.Kind);
        Assert.Equal("p-5", msg.PromptId);
        Assert.Equal("3", msg.NodeId);
        Assert.Equal("KSampler", msg.NodeType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"type":123,"data":{}}""")]
    [InlineData("""{"type":"progress"}""")]
    [InlineData("""{"type":"progress","data":null}""")]
    [InlineData("""{"type":"progress","data":{"value":5}}""")]
    [InlineData("""{"type":"unknown_event","data":{}}""")]
    public void TryParseMessage_ReturnsFalse_OnMalformedOrUnknownJson(string? input)
    {
        Assert.False(ComfyUiWebSocketProgress.TryParseMessage(input, out var msg));
        Assert.Null(msg);
    }

    [Theory]
    [InlineData(-5, 20, 0.0)]
    [InlineData(0, 20, 0.0)]
    [InlineData(10, 20, 0.5)]
    [InlineData(25, 20, 1.0)]
    [InlineData(5, 0, 0.0)]
    [InlineData(5, -10, 0.0)]
    [InlineData(double.NaN, 20, 0.0)]
    [InlineData(5, double.NaN, 0.0)]
    [InlineData(double.PositiveInfinity, 20, 0.0)]
    [InlineData(5, double.PositiveInfinity, 0.0)]
    public void ClampProgress_AlwaysReturnsFiniteUnitInterval(double value, double max, double expected)
    {
        Assert.Equal(expected, ComfyUiWebSocketProgress.ClampProgress(value, max));
    }

    [Fact]
    public void TryParseMessage_ProgressOutOfRangeValues_AreClamped()
    {
        const string overJson = """{"type":"progress","data":{"value":42,"max":20}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(overJson, out var over));
        Assert.NotNull(over);
        Assert.Equal(1.0, over.Fraction);
        Assert.Equal(20, over.Step);
        Assert.Equal(20, over.Steps);

        const string negJson = """{"type":"progress","data":{"value":-3,"max":20}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(negJson, out var neg));
        Assert.NotNull(neg);
        Assert.Equal(0.0, neg.Fraction);
        Assert.Equal(0, neg.Step);
        Assert.Equal(20, neg.Steps);

        const string zeroMaxJson = """{"type":"progress","data":{"value":5,"max":0}}""";
        Assert.True(ComfyUiWebSocketProgress.TryParseMessage(zeroMaxJson, out var zeroMax));
        Assert.NotNull(zeroMax);
        Assert.Equal(0.0, zeroMax.Fraction);
        Assert.Equal(0, zeroMax.Steps);
    }

    [Fact]
    public async Task ListenAsync_HandlesFragmentedFrames_SkipsBinaryAndOtherPrompts_StopsOnFinish()
    {
        var received = new List<ComfyUiWsMessage>();
        var progressFull = Encoding.UTF8.GetBytes("""{"type":"progress","data":{"value":10,"max":20,"prompt_id":"target"}}""");
        var split = progressFull.Length / 2;

        using var socket = new FakeWebSocket(
        [
            FakeFrame.Text("""{"type":"status","data":{"status":{"exec_info":{"queue_remaining":1}}}}"""),
            FakeFrame.Binary([0x89, 0x50, 0x4E, 0x47]),
            FakeFrame.Text("""{"type":"progress","data":{"value":1,"max":10,"prompt_id":"other-prompt"}}"""),
            FakeFrame.Text("not-valid-json"),
            new FakeFrame(progressFull[..split], WebSocketMessageType.Text, EndOfMessage: false),
            new FakeFrame(progressFull[split..], WebSocketMessageType.Text, EndOfMessage: true),
            FakeFrame.Text("""{"type":"executing","data":{"node":null,"prompt_id":"target"}}"""),
            FakeFrame.Text("""{"type":"progress","data":{"value":20,"max":20,"prompt_id":"target"}}"""),
        ]);

        await ComfyUiWebSocketProgress.ListenAsync(socket, "target", received.Add, CancellationToken.None);

        Assert.Equal(3, received.Count);
        Assert.Equal(ComfyUiWsMessageKind.Status, received[0].Kind);
        Assert.Equal(ComfyUiWsMessageKind.Progress, received[1].Kind);
        Assert.Equal(0.5, received[1].Fraction);
        Assert.Equal(ComfyUiWsMessageKind.Executing, received[2].Kind);
        Assert.True(received[2].IsExecutionFinished);
    }

    [Fact]
    public async Task ListenAsync_StopsOnExecutionError_AndExecutionInterrupted()
    {
        var errorReceived = new List<ComfyUiWsMessage>();
        using var errSocket = new FakeWebSocket(
        [
            FakeFrame.Text("""{"type":"execution_error","data":{"prompt_id":"p1","exception_message":"boom"}}"""),
            FakeFrame.Text("""{"type":"progress","data":{"value":1,"max":2,"prompt_id":"p1"}}"""),
        ]);

        await ComfyUiWebSocketProgress.ListenAsync(errSocket, "p1", errorReceived.Add, CancellationToken.None);
        Assert.Single(errorReceived);
        Assert.Equal(ComfyUiWsMessageKind.ExecutionError, errorReceived[0].Kind);

        var interruptedReceived = new List<ComfyUiWsMessage>();
        using var intSocket = new FakeWebSocket(
        [
            FakeFrame.Text("""{"type":"execution_interrupted","data":{"prompt_id":"p2"}}"""),
            FakeFrame.Text("""{"type":"progress","data":{"value":1,"max":2,"prompt_id":"p2"}}"""),
        ]);

        await ComfyUiWebSocketProgress.ListenAsync(intSocket, "p2", interruptedReceived.Add, CancellationToken.None);
        Assert.Single(interruptedReceived);
        Assert.Equal(ComfyUiWsMessageKind.ExecutionInterrupted, interruptedReceived[0].Kind);
    }

    [Fact]
    public async Task ListenAsync_RespectsCancellation()
    {
        using var cts = new CancellationTokenSource();
        using var socket = new BlockingFakeWebSocket();

        var listenTask = ComfyUiWebSocketProgress.ListenAsync(socket, "p-cancel", _ => { }, cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listenTask);
    }

    private sealed record FakeFrame(byte[] Payload, WebSocketMessageType MessageType, bool EndOfMessage)
    {
        public static FakeFrame Text(string text) => new(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true);
        public static FakeFrame Binary(byte[] data) => new(data, WebSocketMessageType.Binary, true);
    }

    private sealed class FakeWebSocket(IEnumerable<FakeFrame> frames) : WebSocket
    {
        private readonly Queue<FakeFrame> _frames = new(frames);
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.Closed;
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            _state = WebSocketState.CloseSent;
            return Task.CompletedTask;
        }

        public override void Dispose() => _state = WebSocketState.Closed;

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_frames.Count == 0)
            {
                _state = WebSocketState.CloseReceived;
                return Task.FromResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
            }

            var frame = _frames.Dequeue();
            frame.Payload.CopyTo(buffer.Array!, buffer.Offset);
            return Task.FromResult(new WebSocketReceiveResult(frame.Payload.Length, frame.MessageType, frame.EndOfMessage));
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class BlockingFakeWebSocket : WebSocket
    {
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => _state = WebSocketState.Aborted;
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Dispose() => _state = WebSocketState.Closed;

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true);
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
