using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Xunit;

namespace FgoPet.StageRpc.Tests;

public sealed class StageRpcHostTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "fgo-stage-test-" + Guid.NewGuid().ToString("N"));
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));

    [Fact]
    public async Task Discovery_is_private_and_is_removed_when_stage_closes()
    {
        string endpointFile = Path.Combine(root, "runtime", "stage-endpoint.json");
        await using (var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token))
        {
            using var endpoint = JsonDocument.Parse(await File.ReadAllTextAsync(endpointFile, timeout.Token));
            Assert.Equal("127.0.0.1", host.BaseUri.Host);
            Assert.Equal(host.BaseUri, new Uri(endpoint.RootElement.GetProperty("baseUrl").GetString()!));
            Assert.Equal(43, endpoint.RootElement.GetProperty("token").GetString()!.Length);
            var access = new FileInfo(endpointFile).GetAccessControl();
            Assert.True(access.AreAccessRulesProtected);
            using var user = WindowsIdentity.GetCurrent();
            var rule = Assert.Single(access.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
            Assert.Equal(user.User, rule.IdentityReference);
        }
        Assert.False(File.Exists(endpointFile));
    }

    [Fact]
    public async Task Rejects_missing_wrong_and_query_tokens_and_any_origin_before_authentication()
    {
        await using var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token);
        using var http = new HttpClient { BaseAddress = host.BaseUri };
        using var missing = await http.PostAsJsonAsync("v1/adapter/hello", Hello("L1"), timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        http.DefaultRequestHeaders.Authorization = new("Bearer", new string('a', 43));
        using var wrong = await http.GetAsync("v1/events", timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        using var browser = new HttpRequestMessage(HttpMethod.Get, "v1/events");
        browser.Headers.TryAddWithoutValidation("Origin", "null");
        using var forbidden = await http.SendAsync(browser, timeout.Token);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var token = await ReadTokenAsync();
        http.DefaultRequestHeaders.Authorization = null;
        using var query = await http.GetAsync("v1/events?token=" + token, timeout.Token);
        Assert.Equal(HttpStatusCode.Unauthorized, query.StatusCode);
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
        socket.Options.SetRequestHeader("Origin", "http://127.0.0.1");
        await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(host.EventsUri, timeout.Token));
    }

    [Theory]
    [InlineData("L1", false, false, "L1")]
    [InlineData("L2", true, false, "L2")]
    [InlineData("L3", true, true, "L3")]
    [InlineData("L3", true, false, "L2")]
    [InlineData("L3", false, true, "L1")]
    public async Task Negotiates_effective_tier_and_rejects_unavailable_commands(
        string tier, bool streaming, bool l3, string expected)
    {
        await using var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token);
        using var http = await CreateClientAsync(host);
        using var wrongVersion = await http.PostAsJsonAsync("v1/adapter/hello", Hello(tier, version: "2.0"), timeout.Token);
        Assert.Equal("PROTOCOL_VERSION_UNSUPPORTED", await ReadCodeAsync(wrongVersion));
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", Hello(tier, streaming, l3), timeout.Token);
        hello.EnsureSuccessStatusCode();
        using var response = JsonDocument.Parse(await hello.Content.ReadAsStringAsync(timeout.Token));
        Assert.Equal(expected, response.RootElement.GetProperty("data").GetProperty("grantedTier").GetString());
        using var offline = await http.PostAsJsonAsync("v1/stage/perform", new { roleId = "official.mash" }, timeout.Token);
        Assert.Equal("STAGE_OFFLINE", await ReadCodeAsync(offline));
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", http.DefaultRequestHeaders.Authorization!.ToString());
        await socket.ConnectAsync(host.EventsUri, timeout.Token);
        using var voice = await http.PostAsJsonAsync("v1/commands/voice.session.state", new { }, timeout.Token);
        Assert.Equal("CAPABILITY_NOT_SUPPORTED", await ReadCodeAsync(voice));
        using var history = await http.GetAsync("v1/letters?roleId=official.mash", timeout.Token);
        if (expected != "L3") Assert.Equal("CAPABILITY_NOT_SUPPORTED", await ReadCodeAsync(history));
        else history.EnsureSuccessStatusCode();
        using var oversized = await http.PostAsync("v1/stage/perform",
            new ByteArrayContent(new byte[1024 * 1024 + 1]), timeout.Token);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        Assert.Equal("PAYLOAD_TOO_LARGE", await ReadCodeAsync(oversized));
        Assert.True(oversized.Headers.ConnectionClose);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DialogueAttachments_ResolveOnlyAfterNegotiation(bool enabled)
    {
        await using var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token);
        using var http = await CreateClientAsync(host);
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", Hello("L3", true, true, managed: enabled), timeout.Token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", http.DefaultRequestHeaders.Authorization!.ToString());
        await socket.ConnectAsync(host.EventsUri, timeout.Token);
        while (host.ConnectedAdapter is null) await Task.Delay(10, timeout.Token);
        Assert.Equal(enabled, host.ConnectedAdapter.Capabilities.OrderedAttachments);
        Assert.Equal(enabled, host.ConnectedAdapter.Capabilities.ManagedAttachments);
        const string action = "letter.attachment.resolve";
        var pending = host.RequestAdapterAsync(action, new { letterId = "ltr", turnId = "msg", attachmentId = "ref" }, timeout.Token);
        if (enabled)
        {
            var frame = await ReceiveAsync(socket);
            Assert.Equal(action, frame.GetProperty("type").GetString());
            await SendReceiptAsync(socket, frame.GetProperty("id").GetString()!, action, 1, "resolved");
            Assert.True((await pending).Ok);
        }
        else Assert.Equal("CAPABILITY_NOT_SUPPORTED", (await pending).Error?.Code);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
    }

    [Fact]
    public async Task Adapter_receipt_matches_both_id_and_type_and_disconnect_releases_a_waiter()
    {
        await using var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token);
        using var http = await CreateClientAsync(host);
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", Hello("L3", true, true), timeout.Token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", http.DefaultRequestHeaders.Authorization!.ToString());
        await socket.ConnectAsync(host.EventsUri, timeout.Token);

        var pending = host.RequestAdapterAsync("letter.tear", new { letterId = "ltr_old" }, timeout.Token);
        var request = await ReceiveAsync(socket);
        var id = request.GetProperty("id").GetString()!;
        Assert.Equal("letter.tear", request.GetProperty("type").GetString());
        await SendReceiptAsync(socket, id, "letter.history.get", 1, "unrelated");
        await SendReceiptAsync(socket, id, "letter.tear", 2, "ltr_new");
        var result = await pending;
        Assert.True(result.Ok);
        Assert.Equal("ltr_new", Assert.IsType<JsonElement>(result.Data).GetString());

        var waiting = host.RequestAdapterAsync("letter.history.get", new { letterId = "ltr_new" }, timeout.Token);
        await ReceiveAsync(socket);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
        Assert.Equal("STAGE_OFFLINE", (await waiting).Error?.Code);
    }

    [Fact]
    public async Task Oversized_websocket_message_closes_with_the_message_too_big_status()
    {
        await using var host = await StageRpcHost.StartAsync(root, new Application(), timeout.Token);
        using var http = await CreateClientAsync(host);
        using var hello = await http.PostAsJsonAsync("v1/adapter/hello", Hello("L1"), timeout.Token);
        hello.EnsureSuccessStatusCode();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", http.DefaultRequestHeaders.Authorization!.ToString());
        await socket.ConnectAsync(host.EventsUri, timeout.Token);
        await socket.SendAsync(Encoding.ASCII.GetBytes(new string(' ', 1024 * 1024 + 1)).AsMemory(),
            WebSocketMessageType.Text, true, timeout.Token);
        var close = await socket.ReceiveAsync(new ArraySegment<byte>(new byte[128]), timeout.Token);
        Assert.Equal(WebSocketCloseStatus.MessageTooBig, close.CloseStatus);
    }

    private async Task<JsonElement> ReceiveAsync(ClientWebSocket socket)
    {
        using var message = new MemoryStream();
        var buffer = new byte[1024];
        ValueWebSocketReceiveResult read;
        do
        {
            read = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, read.MessageType);
            message.Write(buffer, 0, read.Count);
        } while (!read.EndOfMessage);
        using var json = JsonDocument.Parse(message.ToArray());
        return json.RootElement.Clone();
    }

    private async Task SendReceiptAsync(ClientWebSocket socket, string id, string type, long seq, string data)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            id, type, seq, protocolVersion = "1.0", timestampUtc = DateTimeOffset.UtcNow,
            payload = new { ok = true, data, error = (object?)null },
        });
        await socket.SendAsync(body.AsMemory(), WebSocketMessageType.Text, true, timeout.Token);
    }

    private static object Hello(string tier, bool streaming = false, bool l3 = false, string version = "1.0", bool managed = false) => new
    {
        adapterId = "fixture", adapterName = "Fixture", adapterVersion = "1.0.0", harnessKind = managed ? "hermes" : "fixture",
        supportedProtocolVersions = new[] { version }, adapterTier = tier,
        capabilities = new
        {
            orderedAttachments = managed, managedAttachments = managed,
            stageControl = true, streamingChat = streaming, attachments = streaming, approvalBridge = streaming,
            tearCompaction = l3, letterHistory = new { search = l3, @continue = l3 },
            relationshipProfileSync = l3, memoCorrection = l3, proactiveSchedule = l3,
            voice = new { stt = true, realtimeDuplex = true, bargeIn = true },
        },
    };

    private async Task<string> ReadTokenAsync()
    {
        using var endpoint = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(root, "runtime", "stage-endpoint.json"), timeout.Token));
        return endpoint.RootElement.GetProperty("token").GetString()!;
    }

    private async Task<HttpClient> CreateClientAsync(StageRpcHost host) => new()
    {
        BaseAddress = host.BaseUri,
        DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", await ReadTokenAsync()) },
    };

    private async Task<string?> ReadCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
        return document.RootElement.GetProperty("error").GetProperty("code").GetString();
    }

    public void Dispose()
    {
        timeout.Dispose();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed class Application : IStageRpcApplication
    {
        public StageActiveSnapshot GetSnapshot() => new(new { roleId = "official.mash" }, new { },
            "main:official.mash", "ltr_test", "envelope");

        public ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult(StageRpcResult.Success(new { request.Action }));
    }
}
