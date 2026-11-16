using FgoPet.Core.Validation;

namespace FgoPet.Core.Settings;

/// <summary>How a model entry entered a profile: typed by the user or picked from a provider model list.</summary>
public enum ModelEntrySource
{
    Manual,
    Discovered,
}

/// <summary>Non-secret, per-model request parameters stored inside a <see cref="ModelProfile"/>.</summary>
public sealed record ModelEntry
{
    public ModelEntry(string modelId, string? displayName = null, bool enabled = true,
        ModelEntrySource source = ModelEntrySource.Manual, bool toolsSupported = true,
        int? contextWindowOverride = null, int maxOutputTokens = 2048)
    {
        ModelId = Phase3Validation.Id(modelId, nameof(modelId));
        DisplayName = Phase3Validation.OptionalText(displayName, nameof(displayName), 128);
        Enabled = enabled;
        Source = Enum.IsDefined(source) ? source : throw new ArgumentOutOfRangeException(nameof(source));
        ToolsSupported = toolsSupported;
        if (contextWindowOverride is <= 0) throw new ArgumentOutOfRangeException(nameof(contextWindowOverride));
        if (maxOutputTokens <= 0) throw new ArgumentOutOfRangeException(nameof(maxOutputTokens));
        ContextWindowOverride = contextWindowOverride;
        MaxOutputTokens = maxOutputTokens;
    }

    public string ModelId { get; }
    public string DisplayName { get; }
    public bool Enabled { get; init; }
    public ModelEntrySource Source { get; }
    public bool ToolsSupported { get; init; }
    public int? ContextWindowOverride { get; }
    public int MaxOutputTokens { get; }
}

/// <summary>
/// One saved provider connection. <see cref="ProfileId"/> is the stable identity used for the
/// credential target; <see cref="Kind"/> is the provider protocol/catalog id. The API key is never
/// stored here.
/// </summary>
public sealed record ModelProfile
{
    public const int MaxModels = 256;
    private readonly IReadOnlyList<ModelEntry> _models;

    public ModelProfile(string profileId, string kind, string baseUrl, IEnumerable<ModelEntry>? models = null,
        string? displayName = null, string? presetId = null, string? selectedModelId = null,
        IReadOnlyDictionary<string, string>? customHeaders = null)
    {
        ProfileId = Phase3Validation.Id(profileId, nameof(profileId));
        Kind = Phase3Validation.Id(kind, nameof(kind));
        BaseUrl = Phase3Validation.Text(baseUrl, nameof(baseUrl), 512);
        DisplayName = Phase3Validation.OptionalText(displayName, nameof(displayName), 128);
        PresetId = string.IsNullOrWhiteSpace(presetId) ? null : Phase3Validation.Id(presetId, nameof(presetId));
        CustomHeaders = customHeaders is { Count: > 0 } ? ModelConnectionSettings.SanitizeHeaders(customHeaders) : null;
        var unique = new List<ModelEntry>();
        foreach (var model in models ?? [])
        {
            ArgumentNullException.ThrowIfNull(model, nameof(models));
            if (unique.Any(existing => string.Equals(existing.ModelId, model.ModelId, StringComparison.Ordinal)))
                throw new ArgumentException("Model IDs must be unique within a profile.", nameof(models));
            unique.Add(model);
        }
        if (unique.Count > MaxModels) throw new ArgumentException($"A profile holds at most {MaxModels} models.", nameof(models));
        _models = unique.AsReadOnly();
        SelectedModelId = string.IsNullOrWhiteSpace(selectedModelId)
            ? null : Phase3Validation.Id(selectedModelId, nameof(selectedModelId));
    }

    public string ProfileId { get; }
    public string Kind { get; }
    public string BaseUrl { get; }
    public string DisplayName { get; }
    public string? PresetId { get; }
    public IReadOnlyDictionary<string, string>? CustomHeaders { get; }

    /// <summary>The model last activated in this profile; restored when the profile is chosen again.</summary>
    public string? SelectedModelId { get; }

    public IReadOnlyList<ModelEntry> Models => _models;

    public ModelEntry? FindModel(string modelId) =>
        _models.FirstOrDefault(model => string.Equals(model.ModelId, modelId, StringComparison.Ordinal));

    /// <summary>Builds the runtime connection for one entry of this profile.</summary>
    public ModelConnectionSettings ToConnection(ModelEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return new ModelConnectionSettings(Kind, BaseUrl, entry.ModelId, entry.ToolsSupported,
            entry.ContextWindowOverride, entry.MaxOutputTokens)
        {
            ProfileId = ProfileId,
            PresetId = PresetId,
            CustomHeaders = CustomHeaders,
        };
    }

    public bool Equals(ModelProfile? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        var headersEqual = (CustomHeaders == null && other.CustomHeaders == null)
            || (CustomHeaders != null && other.CustomHeaders != null
                && CustomHeaders.Count == other.CustomHeaders.Count
                && CustomHeaders.All(kv => other.CustomHeaders.TryGetValue(kv.Key, out var v) && string.Equals(kv.Value, v, StringComparison.Ordinal)));
        return ProfileId == other.ProfileId && Kind == other.Kind && BaseUrl == other.BaseUrl
            && DisplayName == other.DisplayName && PresetId == other.PresetId
            && SelectedModelId == other.SelectedModelId && _models.SequenceEqual(other._models)
            && headersEqual;
    }

    public override int GetHashCode() => HashCode.Combine(ProfileId, Kind, BaseUrl, _models.Count, CustomHeaders?.Count ?? 0);
}

/// <summary>Points at the active entry of the model library.</summary>
public sealed record ActiveModelRef
{
    public ActiveModelRef(string profileId, string modelId)
    {
        ProfileId = Phase3Validation.Id(profileId, nameof(profileId));
        ModelId = Phase3Validation.Id(modelId, nameof(modelId));
    }

    public string ProfileId { get; }
    public string ModelId { get; }
}

/// <summary>
/// Every saved model connection profile. The dialogue settings' active
/// <see cref="ModelConnectionSettings"/> is the runtime projection of <see cref="Active"/>; use
/// <see cref="Reconcile"/> to keep the two consistent after any writer changes the active connection.
/// </summary>
public sealed record ModelLibrary
{
    public const int MaxProfiles = 32;
    private readonly IReadOnlyList<ModelProfile> _profiles;

    public ModelLibrary(IEnumerable<ModelProfile>? profiles = null, ActiveModelRef? active = null)
    {
        var unique = new List<ModelProfile>();
        foreach (var profile in profiles ?? [])
        {
            ArgumentNullException.ThrowIfNull(profile, nameof(profiles));
            if (unique.Any(existing => string.Equals(existing.ProfileId, profile.ProfileId, StringComparison.Ordinal)))
                throw new ArgumentException("Profile IDs must be unique.", nameof(profiles));
            unique.Add(profile);
        }
        _profiles = unique.AsReadOnly();
        Active = active is not null && unique.FirstOrDefault(p => p.ProfileId == active.ProfileId)?.FindModel(active.ModelId) is not null
            ? active : null;
    }

    public static ModelLibrary Empty { get; } = new();

    public IReadOnlyList<ModelProfile> Profiles => _profiles;
    public ActiveModelRef? Active { get; }

    public ModelProfile? FindProfile(string profileId) =>
        _profiles.FirstOrDefault(profile => string.Equals(profile.ProfileId, profileId, StringComparison.Ordinal));

    /// <summary>Runtime connection for <see cref="Active"/>, or null when nothing is active.</summary>
    public ModelConnectionSettings? ResolveActive()
    {
        if (Active is null) return null;
        var profile = FindProfile(Active.ProfileId);
        var entry = profile?.FindModel(Active.ModelId);
        return profile is null || entry is null ? null : profile.ToConnection(entry);
    }

    /// <summary>
    /// Returns a library whose active entry matches <paramref name="active"/>. The active connection is
    /// authoritative: its endpoint and per-model parameters are written into the matching profile and
    /// entry (creating them when missing). Other profiles are preserved untouched. A null connection
    /// keeps every profile but clears <see cref="Active"/>.
    /// </summary>
    public static ModelLibrary Reconcile(ModelLibrary? library, ModelConnectionSettings? active)
    {
        library ??= Empty;
        if (active is null)
            return library.Active is null ? library : new ModelLibrary(library._profiles);

        var existing = library.FindProfile(active.ProfileId);
        var previousEntry = existing?.FindModel(active.ModelId);
        var entry = new ModelEntry(active.ModelId, previousEntry?.DisplayName, enabled: true,
            previousEntry?.Source ?? ModelEntrySource.Manual, active.ToolsSupported,
            active.ContextWindowOverride, active.MaxOutputTokens);
        var models = (existing?.Models ?? []).ToList();
        var index = models.FindIndex(model => string.Equals(model.ModelId, entry.ModelId, StringComparison.Ordinal));
        if (index >= 0) models[index] = entry;
        else if (models.Count < ModelProfile.MaxModels) models.Add(entry);
        else models[^1] = entry; // Keep the active model even when a profile is full.

        var profile = new ModelProfile(active.ProfileId, active.ProviderId, active.BaseUrl, models,
            existing?.DisplayName, active.PresetId ?? existing?.PresetId, active.ModelId,
            active.CustomHeaders ?? existing?.CustomHeaders);
        if (existing == profile && library.Active is { } current
            && current.ProfileId == active.ProfileId && current.ModelId == active.ModelId)
            return library;

        var profiles = library._profiles.ToList();
        var profileIndex = profiles.FindIndex(p => string.Equals(p.ProfileId, profile.ProfileId, StringComparison.Ordinal));
        if (profileIndex >= 0) profiles[profileIndex] = profile;
        else profiles.Add(profile);
        return new ModelLibrary(profiles, new ActiveModelRef(profile.ProfileId, entry.ModelId));
    }

    public bool Equals(ModelLibrary? other) =>
        other is not null && Active == other.Active && _profiles.SequenceEqual(other._profiles);

    public override int GetHashCode() => HashCode.Combine(Active, _profiles.Count);
}
