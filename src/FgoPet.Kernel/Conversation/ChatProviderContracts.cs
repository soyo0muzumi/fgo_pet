using FgoPet.Core.Validation;

namespace FgoPet.Core.Dialogue;

public sealed record ProviderModel
{
    public ProviderModel(string id, string? displayName = null, int? contextWindowTokens = null, int? maxOutputTokens = null)
    {
        Id = Phase3Validation.Id(id, nameof(id));
        if (contextWindowTokens is <= 0 || maxOutputTokens is <= 0)
            throw new ArgumentOutOfRangeException(nameof(contextWindowTokens));
        ContextWindowTokens = contextWindowTokens;
        MaxOutputTokens = maxOutputTokens;
        DisplayName = string.IsNullOrWhiteSpace(displayName)
            ? Id
            : Phase3Validation.Text(displayName, nameof(displayName), 128);
    }

    public string Id { get; }
    public string DisplayName { get; }
    public int? ContextWindowTokens { get; }
    public int? MaxOutputTokens { get; }
}

public sealed record ProviderDescriptor
{
    public ProviderDescriptor(string providerId, string displayName, string defaultBaseUrl)
    {
        ProviderId = Phase3Validation.Id(providerId, nameof(providerId));
        DisplayName = Phase3Validation.Text(displayName, nameof(displayName), 128);
        DefaultBaseUrl = Phase3Validation.Text(defaultBaseUrl, nameof(defaultBaseUrl), 512);
    }

    public string ProviderId { get; }
    public string DisplayName { get; }
    public string DefaultBaseUrl { get; }
}

/// <summary>Fill-in template for a <see cref="FgoPet.Core.Settings.ModelProfile"/>. Pure data; never holds keys or executes code.</summary>
public sealed record ProviderPresetDescriptor
{
    public ProviderPresetDescriptor(string presetId, string kind, string group, string displayName,
        string defaultBaseUrl, string defaultModelId, bool supportsModelList = true, bool keyOptional = false,
        IReadOnlyDictionary<string, string>? defaultHeaders = null)
    {
        PresetId = Phase3Validation.Id(presetId, nameof(presetId));
        Kind = Phase3Validation.Id(kind, nameof(kind));
        Group = Phase3Validation.Id(group, nameof(group), 32);
        DisplayName = Phase3Validation.Text(displayName, nameof(displayName), 128);
        DefaultBaseUrl = Phase3Validation.OptionalText(defaultBaseUrl, nameof(defaultBaseUrl), 512);
        DefaultModelId = Phase3Validation.OptionalText(defaultModelId, nameof(defaultModelId), 128);
        SupportsModelList = supportsModelList;
        KeyOptional = keyOptional;
        DefaultHeaders = defaultHeaders is { Count: > 0 } ? new Dictionary<string, string>(defaultHeaders) : null;
    }

    public string PresetId { get; }
    public string Kind { get; }
    public string Group { get; }
    public string DisplayName { get; }
    public string DefaultBaseUrl { get; }
    public string DefaultModelId { get; }
    public bool SupportsModelList { get; }
    public bool KeyOptional { get; }
    public IReadOnlyDictionary<string, string>? DefaultHeaders { get; }
}

public interface IChatProvider
{
    string ProviderId { get; }
    string ModelId { get; }

    IAsyncEnumerable<ChatStreamChunk> StreamAsync(ChatRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<ProviderModel>> ListModelsAsync(CancellationToken cancellationToken);
}

/// <summary>An explicitly bound task's input ceiling, independent of the provider's context capacity.</summary>
public interface IChatInputLimit
{
    int MaxInputTokens { get; }
}

/// <summary>Trusted host per-turn call policy; null removes the count ceiling, cancellation still applies.</summary>
public interface IChatRequestLimit
{
    int? MaxRequestsPerTurn { get; }
}
