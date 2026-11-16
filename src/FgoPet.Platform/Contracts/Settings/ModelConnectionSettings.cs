using FgoPet.Core.Validation;

namespace FgoPet.Core.Settings;

/// <summary>Non-secret model connection metadata. API keys are stored separately.</summary>
public sealed record ModelConnectionSettings
{
    public ModelConnectionSettings(string providerId, string baseUrl, string modelId, bool toolsSupported = true,
        int? contextWindowOverride = null, int maxOutputTokens = 2048)
    {
        ProviderId = Phase3Validation.Id(providerId, nameof(providerId));
        BaseUrl = Phase3Validation.Text(baseUrl, nameof(baseUrl), 512);
        ModelId = Phase3Validation.Id(modelId, nameof(modelId));
        ToolsSupported = toolsSupported;
        if (contextWindowOverride is <= 0) throw new ArgumentOutOfRangeException(nameof(contextWindowOverride));
        if (maxOutputTokens <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
        ContextWindowOverride = contextWindowOverride;
        MaxOutputTokens = maxOutputTokens;
    }

    private readonly string? _profileId;
    private readonly string? _presetId;
    private readonly IReadOnlyDictionary<string, string>? _customHeaders;

    public string ProviderId { get; }

    /// <summary>
    /// Saved profile this connection belongs to; it names the credential target. Defaults to
    /// <see cref="ProviderId"/>, which is how connections saved before model profiles existed are keyed.
    /// </summary>
    public string ProfileId
    {
        get => _profileId ?? ProviderId;
        init
        {
            var normalized = Phase3Validation.Id(value, nameof(ProfileId));
            _profileId = string.Equals(normalized, ProviderId, StringComparison.Ordinal) ? null : normalized;
        }
    }

    /// <summary>Optional catalog preset the profile was created from (used for local loopback key rules).</summary>
    public string? PresetId
    {
        get => _presetId;
        init => _presetId = string.IsNullOrWhiteSpace(value) ? null : Phase3Validation.Id(value, nameof(PresetId));
    }

    /// <summary>Optional custom HTTP request headers attached to outgoing requests for this profile.</summary>
    public IReadOnlyDictionary<string, string>? CustomHeaders
    {
        get => _customHeaders;
        init => _customHeaders = value is { Count: > 0 } ? SanitizeHeaders(value) : null;
    }

    public string BaseUrl { get; }
    public string ModelId { get; }
    public int? ContextWindowOverride { get; }
    public int MaxOutputTokens { get; }

    /// <summary>
    /// Per-connection memory of whether the service accepts the tools parameter.
    /// A rejected request (e.g. HTTP 400 "unknown parameter") flips this to false so
    /// later turns skip tools without retrying; changing the endpoint resets the flag.
    /// </summary>
    public bool ToolsSupported { get; init; } = true;

    public static IReadOnlyDictionary<string, string> SanitizeHeaders(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        if (headers.Count > 16)
            throw new ArgumentException("A profile holds at most 16 custom headers.", nameof(headers));
        var sanitized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, val) in headers)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Header names must not be empty.", nameof(headers));
            var trimmedName = name.Trim();
            if (trimmedName.Length > 64)
                throw new ArgumentException($"Header name '{trimmedName}' exceeds 64 characters.", nameof(headers));
            if (trimmedName.Contains('\r') || trimmedName.Contains('\n'))
                throw new ArgumentException("Header names must not contain CRLF.", nameof(headers));
            if (string.Equals(trimmedName, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmedName, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmedName, "Content-Length", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmedName, "Host", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Header '{trimmedName}' is reserved and cannot be customized.", nameof(headers));
            }
            var trimmedVal = (val ?? string.Empty).Trim();
            if (trimmedVal.Length > 512)
                throw new ArgumentException($"Header value for '{trimmedName}' exceeds 512 characters.", nameof(headers));
            if (trimmedVal.Contains('\r') || trimmedVal.Contains('\n'))
                throw new ArgumentException("Header values must not contain CRLF.", nameof(headers));
            sanitized[trimmedName] = trimmedVal;
        }
        return sanitized;
    }

    public bool Equals(ModelConnectionSettings? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        var headersEqual = (_customHeaders == null && other._customHeaders == null)
            || (_customHeaders != null && other._customHeaders != null
                && _customHeaders.Count == other._customHeaders.Count
                && _customHeaders.All(kv => other._customHeaders.TryGetValue(kv.Key, out var v) && string.Equals(kv.Value, v, StringComparison.Ordinal)));
        return ProviderId == other.ProviderId
            && ProfileId == other.ProfileId
            && PresetId == other.PresetId
            && BaseUrl == other.BaseUrl
            && ModelId == other.ModelId
            && ContextWindowOverride == other.ContextWindowOverride
            && MaxOutputTokens == other.MaxOutputTokens
            && ToolsSupported == other.ToolsSupported
            && headersEqual;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ProviderId);
        hash.Add(ProfileId);
        hash.Add(PresetId);
        hash.Add(BaseUrl);
        hash.Add(ModelId);
        hash.Add(ContextWindowOverride);
        hash.Add(MaxOutputTokens);
        hash.Add(ToolsSupported);
        hash.Add(_customHeaders?.Count ?? 0);
        return hash.ToHashCode();
    }
}
