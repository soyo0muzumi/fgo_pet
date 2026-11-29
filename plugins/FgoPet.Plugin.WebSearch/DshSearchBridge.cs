using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace FgoPet.Plugin.WebSearch;

/// <summary>Transport for the optional local CodeBuddy search connector.</summary>
public sealed class DshSearchBridge : IDisposable
{
    private static readonly Uri Endpoint = new("http://127.0.0.1:8327/v1/search");
    private readonly HttpClient _client;
    private readonly string _token;

    private DshSearchBridge(string token, HttpMessageHandler handler)
    {
        _token = token;
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static DshSearchBridge? Create(string? token) => Create(token, null);

    public static bool ValidToken(string? token) => token is { Length: 43 }
        && token.All(value => char.IsAsciiLetterOrDigit(value) || value is '-' or '_');

    internal static DshSearchBridge? Create(string? token, HttpMessageHandler? handler)
    {
        if (!ValidToken(token)) return null;
        return new(token!, handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false });
    }

    internal async Task<(byte[]? Bytes, string? ErrorCode)> SearchAsync(string query, int maxResults, int limit,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = JsonContent.Create(new { protocolVersion = 1, query, maxResults })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
                return (null, await ReadFailureAsync(response, cancellationToken));
            if (response.Content.Headers.ContentType?.MediaType != "application/json")
                return (null, "WEB_SEARCH_RESPONSE_INVALID");
            if (response.Content.Headers.ContentLength > limit)
                return (null, "WEB_SEARCH_RESPONSE_TOO_LARGE");
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[limit + 1];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken);
            return length <= limit ? (buffer[..length], null) : (null, "WEB_SEARCH_RESPONSE_TOO_LARGE");
        }
        catch (HttpRequestException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return (null, "WEB_SEARCH_DSH_BRIDGE_UNAVAILABLE");
        }
    }

    private static async Task<string> ReadFailureAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadGateway
            && response.Content.Headers.ContentType?.MediaType == "application/json"
            && response.Content.Headers.ContentLength is not > 4096)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            var buffer = new byte[4097];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token);
            if (length <= 4096)
            {
                try
                {
                    using var document = JsonDocument.Parse(buffer.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 4 });
                    var root = document.RootElement;
                    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("errorCode", out var code)
                        && code.ValueKind == JsonValueKind.String)
                    {
                        if (response.StatusCode == HttpStatusCode.Unauthorized && code.ValueEquals("WEB_SEARCH_ACCOUNT_REQUIRED"))
                            return "WEB_SEARCH_ACCOUNT_REQUIRED";
                        if (response.StatusCode == HttpStatusCode.BadGateway && code.ValueEquals("WEB_SEARCH_CREDENTIAL_STORE_FAILED"))
                            return "WEB_SEARCH_CREDENTIAL_STORE_FAILED";
                    }
                }
                catch (JsonException) { /* An invalid body retains the safe HTTP status mapping. */ }
            }
        }
        return response.StatusCode switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized => "WEB_SEARCH_DSH_BRIDGE_AUTH_FAILED",
            HttpStatusCode.ServiceUnavailable => "WEB_SEARCH_DSH_SCOPE_UNAVAILABLE",
            HttpStatusCode.TooManyRequests => "WEB_SEARCH_RATE_LIMITED",
            HttpStatusCode.GatewayTimeout => "WEB_SEARCH_TIMEOUT",
            HttpStatusCode.BadGateway => "WEB_SEARCH_NETWORK_FAILED",
            _ => "WEB_SEARCH_RESPONSE_INVALID"
        };
    }

    public void Dispose() => _client.Dispose();
}
