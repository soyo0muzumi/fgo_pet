using System.Text.Json;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.UiSdk;

namespace FgoPet.App.Settings;

/// <summary>Owns the Web command adapter for the existing model connection settings.</summary>
/// <remarks>
/// Reuses the DI singleton <see cref="ModelConnectionViewModel"/> so the draft survives page
/// navigation exactly like the WPF page. Each Web session gets an independent adapter that shares
/// that same singleton view model (see <see cref="CreateSession"/>).
/// </remarks>
public sealed class ModelConnectionWebPage : ISettingsWebPage
{
    private static readonly string[] PageCommands =
    [
        "modelConnection.get",
        "modelConnection.setDraft",
        "modelConnection.setShowReasoning",
        "modelConnection.test",
        "modelConnection.refreshModels",
        "modelConnection.save",
        "modelConnection.clearKey",
        "modelConnection.selectProfile",
        "modelConnection.createProfile",
        "modelConnection.deleteProfile",
        "modelConnection.applyPreset",
        "modelConnection.upsertModel",
        "modelConnection.toggleModel",
        "modelConnection.removeModel",
        "modelConnection.selectModel",
        "modelConnection.upsertHeader",
        "modelConnection.removeHeader",
    ];

    private readonly ModelConnectionViewModel _viewModel;

    public ModelConnectionWebPage(ModelConnectionViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
    }

    public string SettingsPageId => nameof(SettingsSection.ModelConnection);

    public string ModulePath => "pages/model-connection.js";

    public IReadOnlyList<string> Commands => PageCommands;

    public ISettingsWebPage CreateSession() => new ModelConnectionWebPage(_viewModel);

    public async ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryReadPageId(message.Payload, out var pageId)
                || !string.Equals(pageId, SettingsPageId, StringComparison.Ordinal))
                return Failure("SETTINGS_INVALID_INPUT");

            return message.Type switch
            {
                "modelConnection.get" => await GetAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.setDraft" => await SetDraftAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.setShowReasoning" => SetShowReasoning(message.Payload, cancellationToken),
                "modelConnection.test" => await TestAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.refreshModels" => await RefreshModelsAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.save" => await SaveAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.clearKey" => await ClearKeyAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.selectProfile" => await SelectProfileAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.createProfile" => await CreateProfileAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.deleteProfile" => await DeleteProfileAsync(message.Payload, cancellationToken).ConfigureAwait(true),
                "modelConnection.applyPreset" => ApplyPreset(message.Payload, cancellationToken),
                "modelConnection.upsertModel" => UpsertModel(message.Payload, cancellationToken),
                "modelConnection.toggleModel" => ToggleModel(message.Payload, cancellationToken),
                "modelConnection.removeModel" => RemoveModel(message.Payload, cancellationToken),
                "modelConnection.selectModel" => SelectModel(message.Payload, cancellationToken),
                "modelConnection.upsertHeader" => UpsertHeader(message.Payload, cancellationToken),
                "modelConnection.removeHeader" => RemoveHeader(message.Payload, cancellationToken),
                _ => Failure("SETTINGS_UNKNOWN_COMMAND"),
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure("SETTINGS_UNAVAILABLE");
        }
    }

    private async ValueTask<WebSurfaceCommandResult> GetAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId"))
            return Failure("SETTINGS_INVALID_INPUT");

        await _viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> SetDraftAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "field", "value")
            || !payload.TryGetProperty("field", out var fieldElement)
            || fieldElement.ValueKind != JsonValueKind.String
            || fieldElement.GetString() is not { } field
            || !payload.TryGetProperty("value", out var valueElement))
            return Failure("SETTINGS_INVALID_INPUT");

        switch (field)
        {
            case "providerId" when TryGetString(valueElement, out var providerId)
                && _viewModel.Providers.Any(candidate =>
                    string.Equals(candidate.ProviderId, providerId, StringComparison.Ordinal)):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.SelectedProviderId = providerId;
                await _viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
                break;
            case "displayName" when TryGetString(valueElement, out var displayName):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.ProfileDisplayName = displayName;
                break;
            case "presetId" when TryGetString(valueElement, out var presetId)
                && _viewModel.Presets.Any(candidate =>
                    string.Equals(candidate.PresetId, presetId, StringComparison.Ordinal)):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.SelectedPresetId = presetId;
                break;
            case "baseUrl" when TryGetString(valueElement, out var baseUrl):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.BaseUrl = baseUrl;
                break;
            case "modelId" when TryGetString(valueElement, out var modelId):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.ModelId = modelId;
                break;
            case "contextWindowOverride" when TryGetString(valueElement, out var overrideText):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.ContextWindowOverrideText = overrideText;
                break;
            case "maxOutputTokens" when TryGetString(valueElement, out var maxOutputTokens):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.MaxOutputTokensText = maxOutputTokens;
                break;
            case "apiKey" when TryGetString(valueElement, out var apiKey):
                cancellationToken.ThrowIfCancellationRequested();
                _viewModel.SetApiKey(apiKey);
                break;
            default:
                return Failure("SETTINGS_INVALID_INPUT");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult SetShowReasoning(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "value")
            || !payload.TryGetProperty("value", out var valueElement)
            || valueElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.ShowReasoning = valueElement.GetBoolean();
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> SelectProfileAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "profileId")
            || !payload.TryGetProperty("profileId", out var idElement)
            || !TryGetString(idElement, out var profileId)
            || string.IsNullOrWhiteSpace(profileId))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        if (!_viewModel.SelectProfile(profileId))
            return Failure("SETTINGS_INVALID_INPUT");

        await _viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> CreateProfileAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyAllowedProperties(payload, ["pageId", "presetId"], ["displayName"])
            || !payload.TryGetProperty("presetId", out var presetElement)
            || !TryGetString(presetElement, out var presetId)
            || !_viewModel.Presets.Any(p => string.Equals(p.PresetId, presetId, StringComparison.Ordinal)))
            return Failure("SETTINGS_INVALID_INPUT");

        string? displayName = null;
        if (payload.TryGetProperty("displayName", out var nameElement) && nameElement.ValueKind != JsonValueKind.Null)
        {
            if (!TryGetString(nameElement, out displayName))
                return Failure("SETTINGS_INVALID_INPUT");
        }

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.CreateProfileFromPreset(presetId, displayName);
        await _viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> DeleteProfileAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "profileId")
            || !payload.TryGetProperty("profileId", out var idElement)
            || !TryGetString(idElement, out var profileId)
            || string.IsNullOrWhiteSpace(profileId))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        var deleted = await _viewModel.DeleteProfileAsync(profileId).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!deleted || !string.IsNullOrEmpty(_viewModel.ErrorText))
            return new WebSurfaceCommandResult(false, new { snapshot = Snapshot() }, "SETTINGS_SAVE_FAILED");

        await _viewModel.InitializeAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult ApplyPreset(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "presetId")
            || !payload.TryGetProperty("presetId", out var presetElement)
            || !TryGetString(presetElement, out var presetId)
            || !_viewModel.Presets.Any(p => string.Equals(p.PresetId, presetId, StringComparison.Ordinal)))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.ApplyPresetToCurrentDraft(presetId);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult UpsertModel(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyAllowedProperties(payload, ["pageId", "modelId"], ["displayName", "enabled"])
            || !payload.TryGetProperty("modelId", out var idElement)
            || !TryGetString(idElement, out var modelId)
            || string.IsNullOrWhiteSpace(modelId))
            return Failure("SETTINGS_INVALID_INPUT");

        string? displayName = null;
        if (payload.TryGetProperty("displayName", out var nameElement) && nameElement.ValueKind != JsonValueKind.Null)
        {
            if (!TryGetString(nameElement, out displayName))
                return Failure("SETTINGS_INVALID_INPUT");
        }

        var enabled = true;
        if (payload.TryGetProperty("enabled", out var enabledElement))
        {
            if (enabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return Failure("SETTINGS_INVALID_INPUT");
            enabled = enabledElement.GetBoolean();
        }

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.UpsertDraftModel(modelId, displayName, enabled);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult ToggleModel(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "modelId", "enabled")
            || !payload.TryGetProperty("modelId", out var idElement)
            || !TryGetString(idElement, out var modelId)
            || string.IsNullOrWhiteSpace(modelId)
            || !payload.TryGetProperty("enabled", out var enabledElement)
            || enabledElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.ToggleDraftModel(modelId, enabledElement.GetBoolean());
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult RemoveModel(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "modelId")
            || !payload.TryGetProperty("modelId", out var idElement)
            || !TryGetString(idElement, out var modelId)
            || string.IsNullOrWhiteSpace(modelId))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.RemoveDraftModel(modelId);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult SelectModel(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "modelId")
            || !payload.TryGetProperty("modelId", out var idElement)
            || !TryGetString(idElement, out var modelId)
            || string.IsNullOrWhiteSpace(modelId))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.SelectDraftModel(modelId);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private WebSurfaceCommandResult UpsertHeader(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "name", "value")
            || !payload.TryGetProperty("name", out var nameElement)
            || !TryGetString(nameElement, out var name)
            || string.IsNullOrWhiteSpace(name)
            || !payload.TryGetProperty("value", out var valElement)
            || !TryGetString(valElement, out var value))
            return Failure("SETTINGS_INVALID_INPUT");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            _viewModel.UpsertDraftCustomHeader(name, value);
            cancellationToken.ThrowIfCancellationRequested();
            return Success(Snapshot());
        }
        catch (ArgumentException)
        {
            return Failure("SETTINGS_INVALID_INPUT");
        }
    }

    private WebSurfaceCommandResult RemoveHeader(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId", "name")
            || !payload.TryGetProperty("name", out var nameElement)
            || !TryGetString(nameElement, out var name)
            || string.IsNullOrWhiteSpace(name))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        _viewModel.RemoveDraftCustomHeader(name);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> TestAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId"))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        await _viewModel.TestCommand.ExecuteAsync(null).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(_viewModel.ErrorText))
            return new WebSurfaceCommandResult(false, new { snapshot = Snapshot() }, "SETTINGS_TEST_FAILED");
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> RefreshModelsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId"))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        await _viewModel.EnsureModelsAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(_viewModel.ErrorText))
            return new WebSurfaceCommandResult(false, new { snapshot = Snapshot() }, "SETTINGS_TEST_FAILED");
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> SaveAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId"))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        await _viewModel.SaveCommand.ExecuteAsync(null).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrEmpty(_viewModel.ErrorText))
            return new WebSurfaceCommandResult(false, new { snapshot = Snapshot() }, "SETTINGS_SAVE_FAILED");
        return Success(Snapshot());
    }

    private async ValueTask<WebSurfaceCommandResult> ClearKeyAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!HasOnlyProperties(payload, "pageId"))
            return Failure("SETTINGS_INVALID_INPUT");

        cancellationToken.ThrowIfCancellationRequested();
        await _viewModel.ClearKeyCommand.ExecuteAsync(null).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return Success(Snapshot());
    }

    private object Snapshot() => new
    {
        providerId = _viewModel.SelectedProviderId,
        selectedProfileId = _viewModel.SelectedProfileId,
        activeProfileId = _viewModel.ActiveProfileId ?? string.Empty,
        activeModelId = _viewModel.ActiveModelId ?? string.Empty,
        profileDisplayName = _viewModel.ProfileDisplayName,
        presetId = _viewModel.SelectedPresetId ?? string.Empty,
        isKeyOptional = _viewModel.IsKeyOptional,
        providers = _viewModel.Providers.Select(provider => new
        {
            id = provider.ProviderId,
            displayName = provider.DisplayName,
            defaultBaseUrl = provider.DefaultBaseUrl,
        }).ToArray(),
        presets = _viewModel.Presets.Select(preset => new
        {
            id = preset.PresetId,
            displayName = preset.DisplayName,
            kind = preset.Kind,
            group = preset.Group,
            defaultBaseUrl = preset.DefaultBaseUrl,
            defaultModelId = preset.DefaultModelId,
            supportsModelList = preset.SupportsModelList,
            keyOptional = preset.KeyOptional,
            defaultHeaders = preset.DefaultHeaders is { Count: > 0 }
                ? preset.DefaultHeaders.Select(kv => new { name = kv.Key, value = kv.Value }).ToArray()
                : Array.Empty<object>(),
        }).ToArray(),
        profiles = _viewModel.Profiles.Select(profile => new
        {
            id = profile.ProfileId,
            displayName = profile.DisplayName,
            providerId = profile.ProviderId,
            presetId = profile.PresetId ?? string.Empty,
            baseUrl = profile.BaseUrl,
            selectedModelId = profile.SelectedModelId,
            modelCount = profile.ModelCount,
            isActive = profile.IsActive,
            isSaved = profile.IsSaved,
        }).ToArray(),
        savedModels = _viewModel.SavedModels.Select(model => new
        {
            id = model.ModelId,
            displayName = model.DisplayName,
            enabled = model.Enabled,
            source = model.Source == ModelEntrySource.Discovered ? "discovered" : "manual",
            toolsSupported = model.ToolsSupported,
            contextWindowOverride = model.ContextWindowOverride,
            maxOutputTokens = model.MaxOutputTokens,
        }).ToArray(),
        customHeaders = _viewModel.CustomHeaders.Select(kv => new
        {
            name = kv.Key,
            value = kv.Value,
        }).ToArray(),
        baseUrl = _viewModel.BaseUrl,
        modelId = _viewModel.ModelId,
        availableModels = _viewModel.AvailableModels.Select(model => new
        {
            id = model.Id,
            displayName = model.DisplayName,
            contextWindowTokens = model.ContextWindowTokens,
            maxOutputTokens = model.MaxOutputTokens,
        }).ToArray(),
        contextWindowOverrideText = _viewModel.ContextWindowOverrideText,
        maxOutputTokensText = _viewModel.MaxOutputTokensText,
        contextLimitText = _viewModel.ContextLimitText,
        providerStatusText = _viewModel.ProviderStatusText,
        modelStatusText = _viewModel.ModelStatusText,
        keyStateText = _viewModel.KeyStateText,
        isKeySaved = _viewModel.IsKeySaved,
        showReasoning = _viewModel.ShowReasoning,
        isBusy = _viewModel.IsBusy,
        statusText = _viewModel.StatusText,
        errorText = _viewModel.ErrorText,
    };

    private static bool TryGetString(JsonElement element, out string value)
    {
        if (element.ValueKind == JsonValueKind.String && element.GetString() is { } text)
        {
            value = text;
            return true;
        }
        value = string.Empty;
        return false;
    }

    private static bool TryReadPageId(JsonElement payload, out string pageId)
    {
        pageId = string.Empty;
        return payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("pageId", out var element)
            && element.ValueKind == JsonValueKind.String
            && (pageId = element.GetString() ?? string.Empty).Length > 0;
    }

    private static bool HasOnlyProperties(JsonElement payload, params string[] allowedNames) =>
        HasOnlyAllowedProperties(payload, allowedNames, []);

    private static bool HasOnlyAllowedProperties(JsonElement payload, IReadOnlyList<string> requiredNames, IReadOnlyList<string> optionalNames)
    {
        if (payload.ValueKind != JsonValueKind.Object)
            return false;
        var allowed = new HashSet<string>(requiredNames, StringComparer.Ordinal);
        foreach (var optional in optionalNames)
            allowed.Add(optional);
        return payload.EnumerateObject().All(property => allowed.Contains(property.Name))
            && requiredNames.All(name => payload.TryGetProperty(name, out _));
    }

    private static WebSurfaceCommandResult Success(object payload) => new(true, payload);

    private static WebSurfaceCommandResult Failure(string errorCode) => new(false, ErrorCode: errorCode);
}
