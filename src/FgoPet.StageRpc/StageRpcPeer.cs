using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace FgoPet.StageRpc;

internal sealed class StageRpcPeer : IStageRpcAdapterChannel, IDisposable
{
    private readonly WebSocket socket;
    private readonly CancellationTokenSource lifetime;
    private readonly Channel<byte[]> outgoing = Channel.CreateBounded<byte[]>(32);
    private readonly Channel<StageEnvelope> incoming = Channel.CreateBounded<StageEnvelope>(16);
    private readonly object sendGate = new();
    private readonly Dictionary<string, PendingRequest> requests = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim frameWriter = new(1);
    private long sent;

    internal StageRpcPeer(StageAdapterConnection adapter, WebSocket socket, CancellationToken requestAborted)
    {
        Adapter = adapter;
        this.socket = socket;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        Disconnected = lifetime.Token;
    }

    public StageAdapterConnection Adapter { get; }
    public bool IsConnected => IsOpen;
    internal bool IsOpen => !Disconnected.IsCancellationRequested && socket.State == WebSocketState.Open;
    internal CancellationToken Disconnected { get; }

    public bool TryPublish(string action, object payload) => CanPublish(action) && TrySend(action, payload);

    public async Task<StageRpcResult> RequestAsync(string action, object payload,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanPublish(action)) return StageRpcResult.Unsupported();
        string id = $"evt_{Guid.NewGuid():N}";
        var response = new TaskCompletionSource<StageRpcResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sendGate)
        {
            if (!IsOpen) return StageRpcResult.Offline();
            if (requests.Count >= 32)
                return StageRpcResult.Failure(429, "ADAPTER_BUSY", "The adapter has too many outstanding requests.", true);
            requests.Add(id, new(action, response));
        }
        try
        {
            if (!TrySend(action, payload, id))
                return IsOpen ? StageRpcResult.Oversized() : StageRpcResult.Offline();
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, Disconnected);
            return await response.Task.WaitAsync(TimeSpan.FromSeconds(30), lifetime.Token);
        }
        catch (TimeoutException)
        {
            return StageRpcResult.Failure(504, "ADAPTER_TIMEOUT", "The adapter did not acknowledge the request.", true);
        }
        catch (OperationCanceledException) when (Disconnected.IsCancellationRequested)
        {
            return StageRpcResult.Offline();
        }
        finally
        {
            lock (sendGate) requests.Remove(id);
        }
    }

    private bool CanPublish(string action) => StageProtocol.IsOutboundEvent(action) &&
        (action != "letter.attachment.resolve" || Adapter.Capabilities.ManagedAttachments) &&
        StageProtocol.RequiredTier(action) is { } tier && Adapter.Tier >= tier;

    private bool TrySend(string action, object payload, string? id = null)
    {
        lock (sendGate)
        {
            if (!IsOpen) return false;
            byte[] frame = JsonSerializer.SerializeToUtf8Bytes(new
            {
                id = id ?? $"evt_{Guid.NewGuid():N}",
                protocolVersion = StageProtocol.Version,
                type = action,
                timestampUtc = DateTimeOffset.UtcNow,
                seq = sent + 1,
                payload,
            }, StageProtocol.Json);
            if (frame.Length > StageProtocol.MaxMessageBytes) return false;
            if (!outgoing.Writer.TryWrite(frame))
            {
                socket.Abort();
                return false;
            }
            sent++;
            return true;
        }
    }

    internal async Task RunAsync(Func<string, JsonElement, CancellationToken, ValueTask<StageRpcResult>> dispatch,
        Func<StageRpcPeer, Task> onConnected)
    {
        var send = SendAsync();
        var receive = ReceiveAsync();
        var process = DispatchAsync(dispatch);
        var synchronize = SynchronizeAsync();
        var connection = Task.WhenAny(send, receive, process).Unwrap();
        try
        {
            var first = await Task.WhenAny(connection, synchronize);
            // Initialization may finish while the socket stays open for hours.
            await first;
            await connection;
        }
        catch (Exception error) when (error is OperationCanceledException or WebSocketException or IOException) { }
        finally
        {
            Disconnect();
            try { await Task.WhenAll(send, receive, process, synchronize); }
            catch (Exception error) when (error is OperationCanceledException or WebSocketException or IOException) { }
        }

        async Task SynchronizeAsync() => await onConnected(this);
    }

    private async Task SendAsync()
    {
        await foreach (var frame in outgoing.Reader.ReadAllAsync(Disconnected))
        {
            await frameWriter.WaitAsync(Disconnected);
            try
            {
                if (IsOpen)
                    await socket.SendAsync(frame.AsMemory(), WebSocketMessageType.Text, true, Disconnected);
            }
            finally { frameWriter.Release(); }
        }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[8192];
        long previous = -1;
        while (IsOpen)
        {
            using var message = new MemoryStream();
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(), Disconnected);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closed.");
                    return;
                }
                if (result.MessageType != WebSocketMessageType.Text ||
                    message.Length + result.Count > StageProtocol.MaxMessageBytes)
                {
                    await CloseOutputAsync(result.MessageType == WebSocketMessageType.Text
                        ? WebSocketCloseStatus.MessageTooBig : WebSocketCloseStatus.InvalidMessageType,
                        "Invalid Stage RPC frame.");
                    return;
                }
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            StageEnvelope? frame;
            try
            {
                frame = JsonSerializer.Deserialize<StageEnvelope>(
                    message.GetBuffer().AsSpan(0, (int)message.Length), StageProtocol.Json);
            }
            catch (JsonException) { frame = null; }
            if (frame is null || frame.ProtocolVersion != StageProtocol.Version ||
                !StageProtocol.ValidId(frame.Id) || !StageProtocol.ValidId(frame.Type) ||
                frame.Seq <= previous || frame.TimestampUtc == default || frame.TimestampUtc.Offset != TimeSpan.Zero ||
                frame.Payload.ValueKind != JsonValueKind.Object)
            {
                await CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Invalid Stage RPC envelope.");
                return;
            }
            previous = frame.Seq;
            if (frame.Payload.TryGetProperty("ok", out _))
            {
                CompleteRequest(frame);
                continue;
            }
            if (!incoming.Writer.TryWrite(frame))
            {
                await CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "Too many pending commands.");
                return;
            }
        }
    }

    private async Task DispatchAsync(Func<string, JsonElement, CancellationToken, ValueTask<StageRpcResult>> dispatch)
    {
        await foreach (var frame in incoming.Reader.ReadAllAsync(Disconnected))
        {
            var reply = StageProtocol.IsInboundEvent(frame.Type)
                ? await dispatch(frame.Type, frame.Payload, Disconnected)
                : StageRpcResult.Unsupported();
            if (!TrySend(frame.Type, reply, frame.Id)) return;
        }
    }

    private void CompleteRequest(StageEnvelope frame)
    {
        PendingRequest? pending;
        lock (sendGate) requests.TryGetValue(frame.Id, out pending);
        if (pending is null || pending.Action != frame.Type) return;
        try
        {
            var result = frame.Payload.Deserialize<StageRpcResult>(StageProtocol.Json);
            if (result is null || !frame.Payload.TryGetProperty("data", out _) ||
                !frame.Payload.TryGetProperty("error", out _) ||
                (result.Ok ? result.Error is not null : string.IsNullOrWhiteSpace(result.Error?.Code)))
                result = StageRpcResult.Invalid();
            pending.Response.TrySetResult(result with { StatusCode = result.Ok ? 200 : MapStatus(result.Error!.Code) });
        }
        catch (JsonException) { pending.Response.TrySetResult(StageRpcResult.Invalid()); }
    }

    private static int MapStatus(string code) => code switch
    {
        "STAGE_OFFLINE" => 503,
        "LETTER_STALE" or "LETTER_REVISION_CONFLICT" or "TODO_CONFLICT" => 409,
        "CAPABILITY_NOT_SUPPORTED" => 403,
        _ => 400,
    };

    private async Task CloseOutputAsync(WebSocketCloseStatus status, string description)
    {
        await frameWriter.WaitAsync(Disconnected);
        try { await socket.CloseOutputAsync(status, description, Disconnected); }
        finally { frameWriter.Release(); }
    }

    internal void Disconnect()
    {
        outgoing.Writer.TryComplete();
        incoming.Writer.TryComplete();
        lifetime.Cancel();
    }

    public void Dispose()
    {
        frameWriter.Dispose();
        lifetime.Dispose();
    }

    private sealed record PendingRequest(string Action, TaskCompletionSource<StageRpcResult> Response);
}
