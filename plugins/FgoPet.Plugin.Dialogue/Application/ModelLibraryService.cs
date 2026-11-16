using System.Security.Cryptography;
using System.Text;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.Core.Validation;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;

namespace FgoPet.App.Dialogue;

public sealed record ModelLibraryDiagnostic(
    DateTimeOffset TimestampUtc,
    string ProfileCorrelation,
    string Stage,
    string Result,
    string? ErrorCode = null);

/// <summary>
/// Synchronized authority for <see cref="ModelLibrary"/> mutations and credential lifecycle.
/// Projects the active profile entry to <see cref="DialogueSettings.ModelConnection"/>.
/// </summary>
public sealed class ModelLibraryService
{
    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";
    private readonly IDialogueSettingsStore _settings;
    private readonly ICredentialStore _credentials;
    private readonly ProviderCatalog _catalog;
    private readonly TimeProvider _clock;
    private readonly Action<ModelLibraryDiagnostic>? _diagnostic;

    public ModelLibraryService(
        IDialogueSettingsStore settings,
        ICredentialStore credentials,
        ProviderCatalog catalog,
        TimeProvider? clock = null,
        Action<ModelLibraryDiagnostic>? diagnostic = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _clock = clock ?? TimeProvider.System;
        _diagnostic = diagnostic;
    }

    public static string CredentialTarget(string profileId) =>
        $"fgo-pet/provider/{Phase3Validation.Id(profileId, nameof(profileId))}";

    public static string NewProfileId()
    {
        Span<byte> random = stackalloc byte[8];
        RandomNumberGenerator.Fill(random);
        Span<char> chars = stackalloc char[10];
        chars[0] = 'p';
        chars[1] = '-';
        for (var i = 0; i < 8; i++)
        {
            chars[i + 2] = Base32Alphabet[random[i] & 31];
        }
        return new string(chars);
    }

    public ModelLibrary Load() => _settings.Load().ModelLibrary;

    public bool IsKeyOptional(ModelProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _catalog.IsKeyOptional(profile.PresetId, profile.BaseUrl);
    }

    public bool IsKeyOptional(string? presetId, string? baseUrl) =>
        _catalog.IsKeyOptional(presetId, baseUrl);

    public Task<bool> HasKeyAsync(string profileId, CancellationToken cancellationToken = default) =>
        _credentials.ExistsAsync(CredentialTarget(profileId), cancellationToken);

    public async Task<ModelConnectionSettings?> SaveProfileAsync(
        ModelProfile profile,
        string? pendingApiKey,
        bool activate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        _ = _catalog.Get(profile.Kind);
        if (!Uri.TryCreate(profile.BaseUrl, UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("https" or "http")
            || (baseUri.Scheme == Uri.UriSchemeHttp && !baseUri.IsLoopback))
        {
            Record(profile.ProfileId, "save_profile", "rejected", "INVALID_ENDPOINT");
            throw new ArgumentException("模型服务地址无效。");
        }

        var target = CredentialTarget(profile.ProfileId);
        var trimmedKey = pendingApiKey?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(trimmedKey))
        {
            await _credentials.SaveAsync(target, trimmedKey, cancellationToken);
            Record(profile.ProfileId, "save_credential", "saved");
        }
        else if (!IsKeyOptional(profile))
        {
            var exists = await _credentials.ExistsAsync(target, cancellationToken);
            if (!exists)
            {
                Record(profile.ProfileId, "save_profile", "rejected", "MISSING_CREDENTIAL");
                throw new ProviderRequestException(ProviderFailureCategory.Configuration, "请先输入 API Key。");
            }
        }

        lock (_settings)
        {
            var current = _settings.Load();
            var library = current.ModelLibrary;
            var profiles = library.Profiles.ToList();
            var index = profiles.FindIndex(item => string.Equals(item.ProfileId, profile.ProfileId, StringComparison.Ordinal));
            if (index >= 0)
            {
                profiles[index] = profile;
            }
            else
            {
                if (profiles.Count >= ModelLibrary.MaxProfiles)
                {
                    Record(profile.ProfileId, "save_profile", "rejected", "PROFILE_LIMIT");
                    throw new ArgumentException($"最多只能保存 {ModelLibrary.MaxProfiles} 个模型配置。");
                }
                profiles.Add(profile);
            }

            var active = library.Active;
            if (activate)
            {
                var modelId = PickActiveModelId(profile);
                active = modelId is null ? null : new ActiveModelRef(profile.ProfileId, modelId);
            }
            else if (active is not null && string.Equals(active.ProfileId, profile.ProfileId, StringComparison.Ordinal)
                && profile.FindModel(active.ModelId) is not { Enabled: true })
            {
                var replacement = PickActiveModelId(profile);
                active = replacement is null ? null : new ActiveModelRef(profile.ProfileId, replacement);
            }

            var nextLibrary = new ModelLibrary(profiles, active);
            var nextSettings = DialogueSettings.FromLibrary(nextLibrary, current.ShowReasoning);
            _settings.Save(nextSettings);
            Record(profile.ProfileId, "save_profile", activate ? "saved_active" : "saved");
            return nextSettings.ModelConnection;
        }
    }

    public async Task<ModelConnectionSettings?> DeleteProfileAsync(
        string profileId,
        CancellationToken cancellationToken = default)
    {
        var target = CredentialTarget(profileId);
        // Delete the credential first: if Credential Manager fails, abort before removing the profile
        // so the user never ends up with an orphaned secret.
        await _credentials.DeleteAsync(target, cancellationToken);
        Record(profileId, "delete_credential", "deleted");

        lock (_settings)
        {
            var current = _settings.Load();
            var library = current.ModelLibrary;
            var remaining = library.Profiles
                .Where(profile => !string.Equals(profile.ProfileId, profileId, StringComparison.Ordinal))
                .ToArray();
            var active = library.Active;
            if (active is not null && string.Equals(active.ProfileId, profileId, StringComparison.Ordinal))
            {
                active = PickFallbackActive(remaining);
            }

            var nextLibrary = new ModelLibrary(remaining, active);
            var nextSettings = DialogueSettings.FromLibrary(nextLibrary, current.ShowReasoning);
            _settings.Save(nextSettings);
            Record(profileId, "delete_profile", "deleted");
            return nextSettings.ModelConnection;
        }
    }

    public async Task ClearKeyAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await _credentials.DeleteAsync(CredentialTarget(profileId), cancellationToken);
        Record(profileId, "clear_credential", "cleared");
    }

    public ModelConnectionSettings? Activate(string profileId, string modelId)
    {
        Phase3Validation.Id(profileId, nameof(profileId));
        Phase3Validation.Id(modelId, nameof(modelId));
        lock (_settings)
        {
            var current = _settings.Load();
            var library = current.ModelLibrary;
            var profile = library.FindProfile(profileId);
            var entry = profile?.FindModel(modelId);
            if (profile is null || entry is not { Enabled: true })
            {
                Record(profileId, "activate_model", "rejected", "MODEL_NOT_AVAILABLE");
                return null;
            }

            var updatedProfile = new ModelProfile(
                profile.ProfileId,
                profile.Kind,
                profile.BaseUrl,
                profile.Models,
                profile.DisplayName,
                profile.PresetId,
                entry.ModelId);
            var profiles = library.Profiles
                .Select(candidate => string.Equals(candidate.ProfileId, profileId, StringComparison.Ordinal)
                    ? updatedProfile
                    : candidate)
                .ToArray();
            var nextLibrary = new ModelLibrary(profiles, new ActiveModelRef(profileId, entry.ModelId));
            var nextSettings = DialogueSettings.FromLibrary(nextLibrary, current.ShowReasoning);
            _settings.Save(nextSettings);
            Record(profileId, "activate_model", "activated");
            return nextSettings.ModelConnection;
        }
    }

    private static string? PickActiveModelId(ModelProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.SelectedModelId)
            && profile.FindModel(profile.SelectedModelId) is { Enabled: true } selected)
        {
            return selected.ModelId;
        }

        return profile.Models.FirstOrDefault(model => model.Enabled)?.ModelId;
    }

    private static ActiveModelRef? PickFallbackActive(IReadOnlyList<ModelProfile> profiles)
    {
        foreach (var profile in profiles)
        {
            var modelId = PickActiveModelId(profile);
            if (modelId is not null)
            {
                return new ActiveModelRef(profile.ProfileId, modelId);
            }
        }
        return null;
    }

    private void Record(string profileId, string stage, string result, string? errorCode = null)
    {
        if (_diagnostic is null) return;
        var correlation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileId)))[..16];
        _diagnostic(new ModelLibraryDiagnostic(_clock.GetUtcNow(), correlation, stage, result, errorCode));
    }
}
