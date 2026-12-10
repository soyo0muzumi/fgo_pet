using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FgoPet.StageRpc;

/// <summary>Owns the local listener, discovery file and at most one negotiated adapter event stream.</summary>
public sealed class StageRpcHost : IAsyncDisposable
{
    private readonly IStageRpcApplication application;
    private readonly StageEndpointFile endpoint;
    private readonly string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private readonly LockState state = new();
    private readonly WebApplication listener;
    private int disposed;

    private StageRpcHost(StageEndpointFile endpoint, IStageRpcApplication application)
    {
        this.endpoint = endpoint;
        this.application = application;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
        builder.Logging.ClearProviders();
        builder.WebHost.UseSetting(WebHostDefaults.PreferHostingUrlsKey, "false");
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Only the explicit listener participates. App configuration must never add sockets.
            options.Configure(new ConfigurationBuilder().Build());
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = StageProtocol.MaxMessageBytes;
            options.Limits.MaxConcurrentConnections = 32;
            options.Limits.MaxConcurrentUpgradedConnections = 1;
            options.Listen(IPAddress.Loopback, 0, address => address.Protocols = HttpProtocols.Http1);
        });
        listener = builder.Build();
        listener.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        listener.Run(HandleAsync);
    }

    public Uri BaseUri { get; private set; } = null!;
    public Uri EventsUri { get; private set; } = null!;

    public StageAdapterConnection? ConnectedAdapter
    {
        get { lock (state) return state.Peer is { IsOpen: true } peer ? peer.Adapter : null; }
    }

    public static async Task<StageRpcHost> StartAsync(string stageRoot, IStageRpcApplication application,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        var endpoint = new StageEndpointFile(stageRoot);
        StageRpcHost? host = null;
        try
        {
            host = new StageRpcHost(endpoint, application);
            await host.listener.StartAsync(cancellationToken).ConfigureAwait(false);
            host.BaseUri = new Uri(host.listener.Urls.Single());
            host.EventsUri = new UriBuilder(host.BaseUri) { Scheme = "ws", Path = "/v1/events" }.Uri;
            host.endpoint.Publish(host.BaseUri, host.EventsUri, host.token);
            return host;
        }
        catch
        {
            if (host is null) endpoint.Dispose();
            else await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static string GetStageRoot()
    {
        var root = Environment.GetEnvironmentVariable("FGO_PET_STAGE_ROOT") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FgoPet");
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("FGO_PET_STAGE_ROOT must be absolute.");
        return root;
    }

    public bool TryPublish(string action, object payload)
    {
        if (!StageProtocol.IsOutboundEvent(action)) return false;
        lock (state)
        {
            return state.Peer is { IsOpen: true } peer && peer.TryPublish(action, payload);
        }
    }

    public async Task<StageRpcResult> RequestAdapterAsync(string action, object payload,
        CancellationToken cancellationToken = default)
    {
        var peer = await GetPeerAsync(cancellationToken);
        return peer is null
            ? StageRpcResult.Offline()
            : await peer.RequestAsync(action, payload, cancellationToken);
    }

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Headers.ContainsKey("Origin"))
        {
            await WriteAsync(context, StageRpcResult.Failure(403, "STAGE_UNAUTHORIZED", "Origin headers are forbidden."));
            return;
        }
        if (!string.Equals(request.Host.Host, "127.0.0.1", StringComparison.Ordinal) ||
            !HasToken(request) || request.Query.ContainsKey("token") || request.Query.ContainsKey("access_token"))
        {
            await WriteAsync(context, StageRpcResult.Failure(401, "STAGE_UNAUTHORIZED", "Valid Bearer authentication is required."));
            return;
        }
        if (request.ContentLength > StageProtocol.MaxMessageBytes)
        {
            await WriteOversizedAsync(context);
            return;
        }

        try
        {
            if (request.Path == "/v1/events" && HttpMethods.IsGet(request.Method))
            {
                await HandleEventStreamAsync(context);
                return;
            }
            var route = StageHttpRoute.Resolve(request.Method, request.Path.Value);
            if (route is null)
            {
                await WriteAsync(context, StageRpcResult.Failure(404, "NOT_FOUND", "Unknown Stage RPC endpoint."));
                return;
            }
            var payload = await ReadPayloadAsync(request, context.RequestAborted);
            if (route.Action == "adapter.hello")
            {
                await WriteAsync(context, Hello(payload));
                return;
            }
            var peer = await GetPeerAsync(context.RequestAborted);
            var query = request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(),
                StringComparer.Ordinal);
            await WriteAsync(context, await ExecuteAsync(peer, route.Action, payload, context.RequestAborted,
                route.ResourceId, query));
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException error) when (error.StatusCode == 413)
        {
            await WriteOversizedAsync(context);
        }
        catch (JsonException)
        {
            await WriteAsync(context, StageRpcResult.Invalid());
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested) { }
        catch (Exception) when (!context.Response.HasStarted)
        {
            await WriteAsync(context, StageRpcResult.Failure(500, "STAGE_INTERNAL_ERROR", "The stage could not complete the request."));
        }
    }

    private bool HasToken(HttpRequest request)
    {
        const string prefix = "Bearer ";
        var values = request.Headers.Authorization;
        if (values.Count != 1 || values[0] is not { } header || header.Length != prefix.Length + token.Length ||
            !header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (char c in header.AsSpan(prefix.Length))
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
                return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(header[prefix.Length..]),
            Encoding.ASCII.GetBytes(token));
    }

    private StageRpcResult Hello(JsonElement payload)
    {
        var hello = payload.Deserialize<StageHello>(StageProtocol.Json);
        if (hello?.SupportedProtocolVersions is not { Length: > 0 and <= 16 } versions)
            return StageRpcResult.Invalid();
        if (!versions.Contains(StageProtocol.Version, StringComparer.Ordinal))
            return StageRpcResult.Failure(400, "PROTOCOL_VERSION_UNSUPPORTED", "No common Stage RPC protocol version.");
        if (hello.Negotiate() is not { } adapter)
            return StageRpcResult.Invalid();
        var snapshot = application.GetSnapshot(adapter);
        if (adapter.Tier < StageAdapterTier.L3)
            snapshot = snapshot with { Persona = new { }, RelationshipProfile = null };
        lock (state)
        {
            if (state.Connecting is not null || state.Peer is { IsOpen: true })
                return StageRpcResult.Failure(409, "ADAPTER_ALREADY_CONNECTED", "An adapter event stream is already active.");
            state.Pending = adapter;
            state.PendingUntil = DateTimeOffset.UtcNow.AddSeconds(30);
        }
        return StageRpcResult.Success(new
        {
            selectedProtocolVersion = StageProtocol.Version,
            stageVersion = typeof(StageRpcHost).Assembly.GetName().Version!.ToString(3),
            grantedTier = adapter.Tier.ToString(),
            activeSnapshot = snapshot,
        });
    }

    private async Task HandleEventStreamAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            await WriteAsync(context, StageRpcResult.Invalid());
            return;
        }
        StageAdapterConnection? adapter = null;
        lock (state)
        {
            if (state.Connecting is null && state.Peer is not { IsOpen: true } &&
                state.PendingUntil >= DateTimeOffset.UtcNow && state.Pending is not null)
            {
                adapter = state.Pending;
                state.Pending = null;
                state.Connecting = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        if (adapter is null)
        {
            await WriteAsync(context, StageRpcResult.Offline());
            return;
        }

        StageRpcPeer? peer = null;
        try
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            peer = new StageRpcPeer(adapter, socket, context.RequestAborted);
            lock (state)
            {
                state.Peer = peer;
                if (Volatile.Read(ref disposed) != 0) peer.Disconnect();
                state.Connecting?.TrySetResult(peer);
                state.Connecting = null;
            }
            await peer.RunAsync((action, payload, token) => ExecuteAsync(peer, action, payload, token),
                connected => application.OnConnectedAsync(connected, connected.Disconnected));
        }
        finally
        {
            lock (state)
            {
                if (peer is null)
                {
                    state.Connecting?.TrySetResult(null);
                    state.Connecting = null;
                }
                if (ReferenceEquals(state.Peer, peer)) state.Peer = null;
            }
            peer?.Dispose();
        }
    }

    private ValueTask<StageRpcPeer?> GetPeerAsync(CancellationToken cancellationToken)
    {
        lock (state)
        {
            return state.Connecting is { } handshake
                ? new(handshake.Task.WaitAsync(cancellationToken))
                : ValueTask.FromResult(state.Peer);
        }
    }

    private async ValueTask<StageRpcResult> ExecuteAsync(StageRpcPeer? peer, string action,
        JsonElement payload, CancellationToken cancellationToken, string? id = null,
        IReadOnlyDictionary<string, string>? query = null)
    {
        if (peer is not { IsOpen: true }) return StageRpcResult.Offline();
        if (!IsAllowed(action, peer.Adapter)) return StageRpcResult.Unsupported();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, peer.Disconnected);
        try
        {
            lifetime.Token.ThrowIfCancellationRequested();
            return await application.ExecuteAsync(new(action, payload, peer.Adapter, id, query, peer), lifetime.Token);
        }
        catch (OperationCanceledException) when (peer.Disconnected.IsCancellationRequested)
        {
            return StageRpcResult.Offline();
        }
        catch (JsonException)
        {
            return StageRpcResult.Invalid();
        }
        catch (ArgumentException)
        {
            return StageRpcResult.Invalid();
        }
    }

    private static bool IsAllowed(string action, StageAdapterConnection adapter) =>
        StageProtocol.RequiredTier(action) is { } required && adapter.Tier >= required;

    private static async Task<JsonElement> ReadPayloadAsync(HttpRequest request, CancellationToken token)
    {
        if (!HttpMethods.IsPost(request.Method) && !HttpMethods.IsPatch(request.Method) &&
            !HttpMethods.IsDelete(request.Method))
            return JsonSerializer.SerializeToElement(new { });
        if (request.ContentLength is 0 ||
            (request.ContentLength is null && !request.Headers.ContainsKey("Transfer-Encoding")))
            return JsonSerializer.SerializeToElement(new { });
        using var document = await JsonDocument.ParseAsync(request.Body, new JsonDocumentOptions { MaxDepth = 32 }, token);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
        return document.RootElement.Clone();
    }

    private static async Task WriteOversizedAsync(HttpContext context)
    {
        // The unread request body makes this HTTP/1.1 connection ineligible for reuse.
        // Frame the small error response before closing so it is complete without a final chunk.
        var result = StageRpcResult.Oversized();
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(result, StageProtocol.Json);
        var response = context.Response;
        response.StatusCode = result.StatusCode;
        response.Headers.CacheControl = "no-store";
        response.Headers.Connection = "close";
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, context.RequestAborted);
        await response.CompleteAsync();
    }

    private static Task WriteAsync(HttpContext context, StageRpcResult result)
    {
        context.Response.StatusCode = result.StatusCode;
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(result, StageProtocol.Json, cancellationToken: context.RequestAborted);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lock (state) state.Peer?.Disconnect();
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await listener.StopAsync(deadline.Token).ConfigureAwait(false);
        }
        finally
        {
            try { await listener.DisposeAsync().ConfigureAwait(false); }
            finally { endpoint.Dispose(); }
        }
    }

    private sealed class LockState
    {
        internal StageAdapterConnection? Pending;
        internal DateTimeOffset PendingUntil;
        internal TaskCompletionSource<StageRpcPeer?>? Connecting;
        internal StageRpcPeer? Peer;
    }
}

internal sealed record StageHttpRoute(string Action, string? ResourceId = null)
{
    internal static StageHttpRoute? Resolve(string method, string? path)
    {
        var action = (method, path) switch
        {
            ("POST", "/v1/adapter/hello") => "adapter.hello",
            ("POST", "/v1/stage/perform") => "stage.perform",
            ("POST", "/v1/stage/propose-proactive") => "stage.propose_proactive",
            ("GET", "/v1/letters") => "letter.history.list",
            ("POST", "/v1/letters/tear") => "letter.tear",
            ("POST", "/v1/letters/continue") => "letter.history.continue",
            ("GET", "/v1/journal/entries") => "journal.list",
            ("POST", "/v1/journal/entries") => "journal.upsert",
            ("POST", "/v1/journal/sync-snapshot") => "journal.sync-snapshot",
            ("GET", "/v1/focus/state") => "focus.state",
            ("POST", "/v1/focus/command") => "focus.command",
            ("GET", "/v1/todo/items") => "todo.list",
            ("POST", "/v1/todo/items") => "todo.create",
            _ => null,
        };
        if (action is not null) return new(action);
        if (path is null) return null;
        var segments = path.Split('/');
        if (segments.Length < 4 || segments[1] != "v1") return null;
        if (segments is [_, _, "commands", var command] && method == "POST" &&
            (StageProtocol.IsInboundEvent(command) || command.StartsWith("voice.", StringComparison.Ordinal)))
            return new(command);
        if (!StageProtocol.ValidId(segments[^1])) return null;
        return (method, segments) switch
        {
            ("GET", [_, _, "letters", var id]) => new("letter.history.get", id),
            ("DELETE", [_, _, "letters", var id]) => new("letter.history.delete", id),
            ("DELETE", [_, _, "journal", "entries", var id]) => new("journal.remove", id),
            ("PATCH", [_, _, "todo", "items", var id]) => new("todo.update", id),
            ("POST", [_, _, "todo", "items", var id, "completion"]) when StageProtocol.ValidId(id)
                => new("todo.completion", id),
            _ => null,
        };
    }
}
