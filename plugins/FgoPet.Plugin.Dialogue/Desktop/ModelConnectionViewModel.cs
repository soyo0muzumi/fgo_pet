using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FgoPet.App.Providers;
using FgoPet.App.Dialogue;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Settings;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;

namespace FgoPet.App.Settings;

public sealed record ModelProfileSummary(
    string ProfileId,
    string DisplayName,
    string ProviderId,
    string? PresetId,
    string BaseUrl,
    string SelectedModelId,
    int ModelCount,
    bool IsActive,
    bool IsSaved);

public sealed partial class ModelConnectionViewModel : ObservableObject
{
    private readonly IDialogueSettingsStore _settings;
    private readonly ICredentialStore _credentials;
    private readonly ProviderCatalog _catalog;
    private readonly ChatProviderFactory _providerFactory;
    private readonly TimeProvider _clock;
    private readonly Dictionary<string, ProfileDraft> _drafts = new(StringComparer.Ordinal);
    private readonly List<string> _profileOrder = [];
    private bool _applyingDraft;
    private string _pendingApiKey = string.Empty;
    private long _draftVersion;
    private long _connectionVersion;
    private long _keyCheckVersion;
    private long _operationVersion;
    private DateTimeOffset _modelsRetryAfter;
    private ModelQuery? _modelQuery;

    public static readonly TimeSpan ModelsCacheLifetime = TimeSpan.FromMinutes(5);

    public ModelConnectionViewModel(
        IDialogueSettingsStore settings,
        ICredentialStore credentials,
        ProviderCatalog catalog,
        ChatProviderFactory providerFactory,
        TimeProvider? clock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _credentials = credentials ?? throw new ArgumentNullException(nameof(credentials));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _providerFactory = providerFactory ?? throw new ArgumentNullException(nameof(providerFactory));
        _clock = clock ?? TimeProvider.System;
        ConfiguredModels = new(() => _settings.Load().ModelConnection,
            (connection, token) => _providerFactory.Create(connection).ListModelsAsync(token));
        Providers = _catalog.Providers;
        Presets = _catalog.Presets;

        var loaded = _settings.Load();
        SeedDraftsFromSettings(loaded);
        var initialProfileId = loaded.ModelLibrary.Active?.ProfileId
            ?? loaded.ModelConnection?.ProfileId
            ?? _profileOrder.FirstOrDefault()
            ?? Providers[0].ProviderId;
        var initialDraft = GetOrCreateDraft(initialProfileId);

        _selectedProfileId = initialDraft.ProfileId;
        _selectedProviderId = initialDraft.ProviderId;
        _selectedPresetId = initialDraft.PresetId;
        _profileDisplayName = initialDraft.DisplayName;
        _baseUrl = initialDraft.BaseUrl;
        _modelId = initialDraft.ModelId;
        _contextWindowOverrideText = initialDraft.ContextWindowOverrideText;
        _maxOutputTokensText = initialDraft.MaxOutputTokensText;
        _toolsSupported = initialDraft.ToolsSupported;
        _savedModels = initialDraft.SavedModels.ToArray();
        _customHeaders = new Dictionary<string, string>(initialDraft.CustomHeaders, StringComparer.OrdinalIgnoreCase);
        _showReasoning = loaded.ShowReasoning;
        _availableModels = Array.Empty<ProviderModel>();
        _statusText = "未测试连接。";
        TestCommand = new AsyncRelayCommand(TestAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        ClearKeyCommand = new AsyncRelayCommand(ClearKeyAsync);
        RefreshModelsCommand = new AsyncRelayCommand(RefreshModelsAsync);
    }

    public IReadOnlyList<ProviderDescriptor> Providers { get; }

    public IReadOnlyList<ProviderPresetDescriptor> Presets { get; }

    /// <summary>Raised after the persisted connection becomes the active app configuration.</summary>
    public event Action<ModelConnectionSettings>? ConnectionSaved;
    public ConfiguredModelCatalog ConfiguredModels { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderStatusText))]
    [NotifyPropertyChangedFor(nameof(IsKeyOptional))]
    [NotifyPropertyChangedFor(nameof(KeyStateText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string _selectedProfileId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderStatusText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string _selectedProviderId;

    partial void OnSelectedProviderIdChanged(string? oldValue, string newValue)
    {
        if (_applyingDraft)
        {
            return;
        }

        var provider = Providers.FirstOrDefault(candidate => candidate.ProviderId == newValue);
        if (provider is null)
        {
            return;
        }

        if (IsLegacyProviderProfileId(SelectedProfileId))
        {
            CaptureCurrentDraft(providerIdOverride: oldValue);
            var target = GetOrCreateDraft(provider.ProviderId);
            ApplyDraft(target);
            return;
        }

        _pendingApiKey = string.Empty;
        IsKeySaved = false;
        InvalidateDraftConnection();
        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            BaseUrl = provider.DefaultBaseUrl;
        }

        if (string.IsNullOrWhiteSpace(ModelId))
        {
            ModelId = DefaultModel(provider.ProviderId);
        }

        AvailableModels = Array.Empty<ProviderModel>();
        IsModelPickerOpen = false;
        CaptureCurrentDraft();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeyOptional))]
    [NotifyPropertyChangedFor(nameof(KeyStateText))]
    [NotifyPropertyChangedFor(nameof(ProviderStatusText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string? _selectedPresetId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProviderStatusText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string _profileDisplayName = string.Empty;

    partial void OnProfileDisplayNameChanged(string value)
    {
        if (_applyingDraft) return;
        _draftVersion++;
        CaptureCurrentDraft();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsKeyOptional))]
    [NotifyPropertyChangedFor(nameof(KeyStateText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string _baseUrl;

    partial void OnBaseUrlChanged(string value)
    {
        if (_applyingDraft) return;
        InvalidateDraftConnection();
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(ContextLimitText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelStatusText))]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private string _modelId;

    partial void OnModelIdChanged(string value)
    {
        if (_applyingDraft) return;
        _draftVersion++;
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(ContextLimitText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContextLimitText))]
    private IReadOnlyList<ProviderModel> _availableModels;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Profiles))]
    private IReadOnlyList<ModelEntry> _savedModels = Array.Empty<ModelEntry>();

    [ObservableProperty]
    private bool? _toolsSupported;

    partial void OnToolsSupportedChanged(bool? value)
    {
        if (_applyingDraft) return;
        _draftVersion++;
        CaptureCurrentDraft();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContextLimitText))]
    private string _contextWindowOverrideText = string.Empty;
    partial void OnContextWindowOverrideTextChanged(string value)
    {
        if (_applyingDraft) return;
        _draftVersion++;
        CaptureCurrentDraft();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContextLimitText))]
    private string _maxOutputTokensText = "2048";
    partial void OnMaxOutputTokensTextChanged(string value)
    {
        if (_applyingDraft) return;
        _draftVersion++;
        CaptureCurrentDraft();
    }

    private Dictionary<string, string> _customHeaders = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> CustomHeaders => _customHeaders;

    public void SetDraftCustomHeaders(IReadOnlyDictionary<string, string>? headers)
    {
        _customHeaders = headers is { Count: > 0 }
            ? ModelConnectionSettings.SanitizeHeaders(headers).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _draftVersion++;
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(CustomHeaders));
    }

    public void UpsertDraftCustomHeader(string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("请求头名称不能为空。", nameof(name));
        var dict = new Dictionary<string, string>(_customHeaders, StringComparer.OrdinalIgnoreCase)
        {
            [name.Trim()] = value?.Trim() ?? string.Empty,
        };
        var sanitized = ModelConnectionSettings.SanitizeHeaders(dict);
        _customHeaders = sanitized.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        _draftVersion++;
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(CustomHeaders));
    }

    public bool RemoveDraftCustomHeader(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var trimmed = name.Trim();
        if (_customHeaders.Remove(trimmed))
        {
            _draftVersion++;
            CaptureCurrentDraft();
            OnPropertyChanged(nameof(CustomHeaders));
            return true;
        }
        return false;
    }

    public void ApplyPresetToCurrentDraft(string presetId)
    {
        if (string.IsNullOrWhiteSpace(presetId)) return;
        var preset = _catalog.FindPreset(presetId.Trim());
        if (preset is null) return;

        SelectedProviderId = preset.Kind;
        SelectedPresetId = preset.PresetId;
        BaseUrl = preset.DefaultBaseUrl;
        if (!string.IsNullOrWhiteSpace(preset.DefaultModelId))
        {
            ModelId = preset.DefaultModelId;
        }
        if (preset.DefaultHeaders is { Count: > 0 })
        {
            SetDraftCustomHeaders(preset.DefaultHeaders);
        }
        else
        {
            SetDraftCustomHeaders(null);
        }
        _draftVersion++;
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(ProviderStatusText));
        OnPropertyChanged(nameof(Profiles));
    }

    public bool IsKeyOptional => _catalog.IsKeyOptional(SelectedPresetId ?? SelectedProfileId, BaseUrl);

    public string? ActiveProfileId
    {
        get
        {
            var loaded = _settings.Load();
            return loaded.ModelLibrary.Active?.ProfileId ?? loaded.ModelConnection?.ProfileId;
        }
    }

    public string? ActiveModelId
    {
        get
        {
            var loaded = _settings.Load();
            return loaded.ModelLibrary.Active?.ModelId ?? loaded.ModelConnection?.ModelId;
        }
    }

    public IReadOnlyList<DialogueModelChoice> GetActiveProfileChoices()
    {
        var loaded = _settings.Load();
        var activeProfile = loaded.ModelLibrary.Active is { } activeRef
            ? loaded.ModelLibrary.FindProfile(activeRef.ProfileId)
            : null;
        var discovered = ConfiguredModels.Models;
        if (activeProfile is null)
        {
            return discovered;
        }

        var hasCuratedModels = activeProfile.Models.Count > 1
            || !string.IsNullOrWhiteSpace(activeProfile.PresetId)
            || !string.Equals(activeProfile.ProfileId, activeProfile.Kind, StringComparison.Ordinal)
            || activeProfile.Models.Any(m => !string.IsNullOrWhiteSpace(m.DisplayName) && !string.Equals(m.DisplayName, m.ModelId, StringComparison.Ordinal));

        if (!hasCuratedModels)
        {
            return discovered;
        }

        var disabledIds = activeProfile.Models
            .Where(m => !m.Enabled)
            .Select(m => m.ModelId)
            .ToHashSet(StringComparer.Ordinal);
        var result = new List<DialogueModelChoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in activeProfile.Models)
        {
            if (!entry.Enabled) continue;
            if (seen.Add(entry.ModelId))
            {
                result.Add(new DialogueModelChoice(
                    entry.ModelId,
                    string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.ModelId : entry.DisplayName));
            }
        }

        foreach (var model in discovered)
        {
            if (disabledIds.Contains(model.Id)) continue;
            if (seen.Add(model.Id))
            {
                result.Add(model);
            }
        }

        return result;
    }

    public IReadOnlyList<ModelProfileSummary> Profiles
    {
        get
        {
            CaptureCurrentDraft();
            var loaded = _settings.Load();
            var savedIds = loaded.ModelLibrary.Profiles
                .Select(profile => profile.ProfileId)
                .ToHashSet(StringComparer.Ordinal);
            var activeProfileId = loaded.ModelLibrary.Active?.ProfileId ?? loaded.ModelConnection?.ProfileId;
            var list = new List<ModelProfileSummary>(_profileOrder.Count);
            foreach (var profileId in _profileOrder)
            {
                if (!_drafts.TryGetValue(profileId, out var draft)) continue;
                var modelCount = draft.SavedModels.Count > 0
                    ? draft.SavedModels.Count
                    : string.IsNullOrWhiteSpace(draft.ModelId) ? 0 : 1;
                list.Add(new ModelProfileSummary(
                    draft.ProfileId,
                    string.IsNullOrWhiteSpace(draft.DisplayName)
                        ? ResolveDefaultDisplayName(draft.PresetId, draft.ProviderId, draft.ProfileId)
                        : draft.DisplayName,
                    draft.ProviderId,
                    draft.PresetId,
                    draft.BaseUrl,
                    draft.ModelId,
                    modelCount,
                    string.Equals(draft.ProfileId, activeProfileId, StringComparison.Ordinal),
                    savedIds.Contains(draft.ProfileId)));
            }
            return list;
        }
    }

    public string ContextLimitText
    {
        get
        {
            try { return CurrentLimit(BuildConnection()).DisplayText + "；输入按完整请求保守估算。"; }
            catch (ArgumentException) { return "请输入有效的上下文上限和最大输出。"; }
        }
    }

    private ModelConnectionSettings BuildConnection()
    {
        int? capacity = null;
        if (!string.IsNullOrWhiteSpace(ContextWindowOverrideText))
        {
            if (!int.TryParse(ContextWindowOverrideText, out var parsed) || parsed <= 0)
                throw new ArgumentException("上下文上限须为正整数。");
            capacity = parsed;
        }
        if (!int.TryParse(MaxOutputTokensText, out var output) || output <= 0)
            throw new ArgumentException("最大输出须为正整数。");

        bool supportsTools;
        if (ToolsSupported is bool explicitTools)
        {
            supportsTools = explicitTools;
        }
        else if (SavedModels.FirstOrDefault(m => string.Equals(m.ModelId, ModelId, StringComparison.Ordinal)) is { } savedEntry)
        {
            supportsTools = savedEntry.ToolsSupported;
        }
        else
        {
            var previous = _settings.Load().ModelConnection;
            supportsTools = previous is null || previous.ProfileId != SelectedProfileId ||
                previous.BaseUrl != BaseUrl || previous.ModelId != ModelId || previous.ToolsSupported;
        }

        return new ModelConnectionSettings(SelectedProviderId, BaseUrl, ModelId, supportsTools, capacity, output)
        {
            ProfileId = SelectedProfileId,
            PresetId = SelectedPresetId,
            CustomHeaders = _customHeaders.Count > 0 ? new Dictionary<string, string>(_customHeaders, StringComparer.OrdinalIgnoreCase) : null,
        };
    }

    private ModelContextLimit CurrentLimit(ModelConnectionSettings connection)
    {
        var route = ModelRouteKey.From(connection);
        if (connection.ContextWindowOverride is int capacity)
            return new(route, capacity, null, ContextLimitSource.Override, "manual");
        var metadata = AvailableModels?.FirstOrDefault(model => model.Id == connection.ModelId);
        if (metadata?.ContextWindowTokens is int window)
            return new(route, window, metadata.MaxOutputTokens, ContextLimitSource.ProviderMetadata, "provider-model-list");
        return KnownModelContextCatalog.Find(connection) ??
            ModelContextLimit.CreateFallback(route);
    }

    [ObservableProperty]
    private bool _isModelPickerOpen;

    [ObservableProperty]
    private bool _isKeySaved;

    partial void OnIsKeySavedChanged(bool value) => OnPropertyChanged(nameof(KeyStateText));

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText;

    [ObservableProperty]
    private string _errorText = string.Empty;

    /// <summary>Dialogue window reasoning well toggle (spec §9.3); persists immediately.</summary>
    [ObservableProperty]
    private bool _showReasoning = true;

    partial void OnShowReasoningChanged(bool value)
    {
        // Serialize the read-modify-write of the shared DialogueSettings document so a concurrent
        // Save (ModelConnection) or another owner writing the same document cannot lose this update.
        lock (_settings)
        {
            _settings.Save(_settings.Load() with { ShowReasoning = value });
        }
        ShowReasoningChanged?.Invoke(value);
    }

    /// <summary>Raised so the live conversation view applies the toggle without a round-trip.</summary>
    public event Action<bool>? ShowReasoningChanged;

    public IAsyncRelayCommand TestCommand { get; }

    public IAsyncRelayCommand SaveCommand { get; }

    public IAsyncRelayCommand ClearKeyCommand { get; }

    public IAsyncRelayCommand RefreshModelsCommand { get; }

    public string ProviderStatusText =>
        !string.IsNullOrWhiteSpace(ProfileDisplayName)
            ? ProfileDisplayName
            : ResolveDefaultDisplayName(SelectedPresetId, SelectedProviderId, SelectedProfileId);

    public string ModelStatusText => string.IsNullOrWhiteSpace(ModelId) ? "未选择模型" : ModelId;

    public string KeyStateText => IsKeySaved
        ? "已保存密钥（存储在 Windows Credential Manager）"
        : IsKeyOptional
            ? "本机回环地址可免填密钥，也可按需保存。"
            : "尚未保存密钥。";

    public void SetApiKey(string value)
    {
        var pending = value?.Trim() ?? string.Empty;
        if (string.Equals(_pendingApiKey, pending, StringComparison.Ordinal)) return;
        _pendingApiKey = pending;
        InvalidateDraftConnection();
    }

    public bool SelectProfile(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        var trimmed = profileId.Trim();
        if (string.Equals(SelectedProfileId, trimmed, StringComparison.Ordinal)) return true;

        CaptureCurrentDraft();
        if (!_drafts.TryGetValue(trimmed, out var target))
        {
            var saved = _settings.Load().ModelLibrary.FindProfile(trimmed);
            if (saved is not null)
            {
                target = CreateDraftFromProfile(saved, _settings.Load().ModelLibrary.Active);
                RegisterDraft(target);
            }
            else if (_catalog.FindPreset(trimmed) is { } preset)
            {
                target = CreateDraftFromPreset(preset, trimmed, preset.DisplayName, seedRecommendedModels: !IsLegacyProviderProfileId(trimmed));
                RegisterDraft(target);
            }
            else if (Providers.FirstOrDefault(p => string.Equals(p.ProviderId, trimmed, StringComparison.Ordinal)) is { } provider)
            {
                target = CreateDraftFromProvider(provider, trimmed);
                RegisterDraft(target);
            }
            else
            {
                return false;
            }
        }

        ApplyDraft(target);
        return true;
    }

    public string CreateProfileFromPreset(string presetId, string? displayName = null)
    {
        var preset = _catalog.GetPreset(presetId);
        CaptureCurrentDraft();
        var profileId = ModelLibraryService.NewProfileId();
        var resolvedName = !string.IsNullOrWhiteSpace(displayName)
            ? displayName.Trim()
            : NextUniqueDisplayName(preset.DisplayName);
        var draft = CreateDraftFromPreset(preset, profileId, resolvedName, seedRecommendedModels: true);
        RegisterDraft(draft);
        ApplyDraft(draft);
        return profileId;
    }

    public async Task<bool> DeleteProfileAsync(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return false;
        var trimmed = profileId.Trim();
        var operationVersion = BeginOperation();
        try
        {
            await _credentials.DeleteAsync(CredentialTarget(trimmed), CancellationToken.None);
            ConfiguredModels.Invalidate();

            ModelConnectionSettings? nextActiveConnection = null;
            var wasSaved = false;
            lock (_settings)
            {
                var current = _settings.Load();
                wasSaved = current.ModelLibrary.FindProfile(trimmed) is not null;
                if (wasSaved)
                {
                    var remaining = current.ModelLibrary.Profiles
                        .Where(p => !string.Equals(p.ProfileId, trimmed, StringComparison.Ordinal))
                        .ToArray();
                    var active = current.ModelLibrary.Active;
                    if (active is not null && string.Equals(active.ProfileId, trimmed, StringComparison.Ordinal))
                    {
                        var fallbackProfile = remaining.FirstOrDefault(p => p.Models.Any(m => m.Enabled));
                        var fallbackModel = fallbackProfile?.Models.FirstOrDefault(m => m.Enabled);
                        active = fallbackProfile is not null && fallbackModel is not null
                            ? new ActiveModelRef(fallbackProfile.ProfileId, fallbackModel.ModelId)
                            : null;
                    }
                    var nextLibrary = new ModelLibrary(remaining, active);
                    var nextSettings = DialogueSettings.FromLibrary(nextLibrary, current.ShowReasoning);
                    _settings.Save(nextSettings);
                    nextActiveConnection = nextSettings.ModelConnection;
                }
            }

            _drafts.Remove(trimmed);
            _profileOrder.RemoveAll(id => string.Equals(id, trimmed, StringComparison.Ordinal));
            if (_profileOrder.Count == 0)
            {
                var fallback = CreateDraftFromProvider(Providers[0], Providers[0].ProviderId);
                RegisterDraft(fallback);
            }

            if (string.Equals(SelectedProfileId, trimmed, StringComparison.Ordinal))
            {
                var targetId = ActiveProfileId ?? _profileOrder[0];
                var target = GetOrCreateDraft(targetId);
                ApplyDraft(target);
            }
            else
            {
                OnPropertyChanged(nameof(Profiles));
            }

            if (wasSaved && nextActiveConnection is not null)
            {
                ConnectionSaved?.Invoke(nextActiveConnection);
            }

            StatusText = "已删除配置。";
            return true;
        }
        catch (Exception error) when (IsProviderOperationFailure(error))
        {
            ErrorText = ProviderOperationError("删除配置", error);
            return false;
        }
        finally
        {
            EndOperation(operationVersion);
        }
    }

    public void UpsertDraftModel(
        string modelId,
        string? displayName = null,
        bool enabled = true,
        ModelEntrySource source = ModelEntrySource.Manual,
        bool? toolsSupported = null,
        int? contextWindowOverride = null,
        int? maxOutputTokens = null)
    {
        if (string.IsNullOrWhiteSpace(modelId))
            throw new ArgumentException("ModelId must not be empty.", nameof(modelId));

        var trimmedId = modelId.Trim();
        SyncActiveModelParametersIntoSavedModels();
        var list = SavedModels.ToList();
        var existingIndex = list.FindIndex(m => string.Equals(m.ModelId, trimmedId, StringComparison.Ordinal));
        var existing = existingIndex >= 0 ? list[existingIndex] : null;
        var entry = new ModelEntry(
            trimmedId,
            !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim() : existing?.DisplayName ?? trimmedId,
            enabled: enabled,
            source: existing?.Source ?? source,
            toolsSupported: toolsSupported ?? existing?.ToolsSupported ?? true,
            contextWindowOverride: contextWindowOverride ?? existing?.ContextWindowOverride,
            maxOutputTokens: maxOutputTokens ?? existing?.MaxOutputTokens ?? 2048);

        if (existingIndex >= 0)
        {
            list[existingIndex] = entry;
        }
        else
        {
            list.Add(entry);
        }

        SavedModels = list;
        if (enabled || string.IsNullOrWhiteSpace(ModelId) || string.Equals(ModelId, trimmedId, StringComparison.Ordinal))
        {
            SelectDraftModel(trimmedId);
        }
        else
        {
            _draftVersion++;
            CaptureCurrentDraft();
        }
    }

    public void ToggleDraftModel(string modelId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return;
        var trimmedId = modelId.Trim();
        SyncActiveModelParametersIntoSavedModels();
        var list = SavedModels.ToList();
        var index = list.FindIndex(m => string.Equals(m.ModelId, trimmedId, StringComparison.Ordinal));
        if (index >= 0)
        {
            list[index] = list[index] with { Enabled = enabled };
            SavedModels = list;
            if (!enabled && string.Equals(ModelId, trimmedId, StringComparison.Ordinal))
            {
                var fallback = list.FirstOrDefault(m => m.Enabled);
                if (fallback is not null)
                {
                    SelectDraftModel(fallback.ModelId);
                    return;
                }
            }
            _draftVersion++;
            CaptureCurrentDraft();
            return;
        }

        if (!enabled) return;
        var discovered = AvailableModels.FirstOrDefault(m => string.Equals(m.Id, trimmedId, StringComparison.Ordinal));
        var newEntry = new ModelEntry(
            trimmedId,
            discovered?.DisplayName ?? trimmedId,
            enabled: true,
            source: discovered is not null ? ModelEntrySource.Discovered : ModelEntrySource.Manual,
            toolsSupported: true,
            contextWindowOverride: null,
            maxOutputTokens: discovered?.MaxOutputTokens is int maxOut and > 0 ? maxOut : 2048);
        list.Add(newEntry);
        SavedModels = list;
        if (string.IsNullOrWhiteSpace(ModelId))
        {
            SelectDraftModel(trimmedId);
        }
        else
        {
            _draftVersion++;
            CaptureCurrentDraft();
        }
    }

    public bool RemoveDraftModel(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return false;
        var trimmedId = modelId.Trim();
        SyncActiveModelParametersIntoSavedModels();
        var list = SavedModels.ToList();
        var removed = list.RemoveAll(m => string.Equals(m.ModelId, trimmedId, StringComparison.Ordinal)) > 0;
        if (!removed) return false;

        SavedModels = list;
        if (string.Equals(ModelId, trimmedId, StringComparison.Ordinal))
        {
            var next = list.FirstOrDefault(m => m.Enabled) ?? list.FirstOrDefault();
            if (next is not null)
            {
                SelectDraftModel(next.ModelId);
                return true;
            }
        }

        _draftVersion++;
        CaptureCurrentDraft();
        return true;
    }

    public void SelectDraftModel(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId)) return;
        var trimmedId = modelId.Trim();
        SyncActiveModelParametersIntoSavedModels();
        var entry = SavedModels.FirstOrDefault(m => string.Equals(m.ModelId, trimmedId, StringComparison.Ordinal));
        _applyingDraft = true;
        try
        {
            ModelId = trimmedId;
            if (entry is not null)
            {
                ContextWindowOverrideText = entry.ContextWindowOverride?.ToString() ?? string.Empty;
                MaxOutputTokensText = entry.MaxOutputTokens.ToString();
                ToolsSupported = entry.ToolsSupported;
            }
        }
        finally
        {
            _applyingDraft = false;
        }

        _draftVersion++;
        CaptureCurrentDraft();
        OnPropertyChanged(nameof(ModelStatusText));
        OnPropertyChanged(nameof(ContextLimitText));
        OnPropertyChanged(nameof(Profiles));
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var profileId = SelectedProfileId;
        var connectionVersion = _connectionVersion;
        var checkVersion = ++_keyCheckVersion;
        var exists = await _credentials.ExistsAsync(CredentialTarget(profileId), cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (connectionVersion == _connectionVersion && checkVersion == _keyCheckVersion
            && string.Equals(profileId, SelectedProfileId, StringComparison.Ordinal))
            IsKeySaved = exists;
    }

    private Task TestAsync() => QueryModelsAsync(explicitRequest: true, test: true);

    private Task RefreshModelsAsync() => QueryModelsAsync(explicitRequest: true);

    /// <summary>Loads models for this draft on demand without saving or selecting anything.</summary>
    public Task EnsureModelsAsync(CancellationToken cancellationToken = default) =>
        QueryModelsAsync(explicitRequest: false, cancellationToken: cancellationToken);

    private Task QueryModelsAsync(bool explicitRequest, bool test = false,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_modelQuery is { } current && current.ConnectionVersion == _connectionVersion
            && current.DraftVersion == _draftVersion)
        {
            current.ExplicitRequest |= explicitRequest;
            current.Test |= test;
            return WaitForQuery(current.Completion.Task, cancellationToken);
        }
        if (!explicitRequest && _clock.GetUtcNow() < _modelsRetryAfter) return Task.CompletedTask;
        // A passive page refresh must not supersede an explicit credential save/delete.
        if (!explicitRequest && IsBusy && _modelQuery is null) return Task.CompletedTask;

        var operationVersion = BeginOperation();
        var query = new ModelQuery(_connectionVersion, _draftVersion, operationVersion,
            SelectedProfileId, SelectedProviderId, SelectedPresetId, BaseUrl, ModelId,
            _customHeaders.Count > 0 ? new Dictionary<string, string>(_customHeaders, StringComparer.OrdinalIgnoreCase) : null,
            _pendingApiKey,
            IsKeyOptional, explicitRequest, test,
            new CancellationTokenSource(TimeSpan.FromSeconds(15), _clock));
        _modelQuery = query;
        _ = RunModelQueryAsync(query);
        // Closing one page cancels its wait, not the shared request used by another page.
        return WaitForQuery(query.Completion.Task, cancellationToken);
    }

    private static Task WaitForQuery(Task task, CancellationToken cancellationToken) =>
        cancellationToken.CanBeCanceled ? task.WaitAsync(cancellationToken) : task;

    private bool OwnsQuery(ModelQuery query) => ReferenceEquals(_modelQuery, query)
        && query.ConnectionVersion == _connectionVersion && query.OperationVersion == _operationVersion;

    private async Task RunModelQueryAsync(ModelQuery query)
    {
        try
        {
            var token = query.Cancellation.Token;
            if (string.IsNullOrEmpty(query.PendingKey))
            {
                var exists = await _credentials.ExistsAsync(CredentialTarget(query.ProfileId), token).WaitAsync(token);
                if (!OwnsQuery(query)) return;
                IsKeySaved = exists;
                if (!exists && !query.IsKeyOptional)
                {
                    if (!query.ExplicitRequest) return;
                    throw new ProviderRequestException(ProviderFailureCategory.Configuration, "尚未配置模型 API Key。");
                }
            }

            // Listing models does not require a selected model. This fallback is request metadata only.
            var connection = new ModelConnectionSettings(
                query.ProviderId,
                query.BaseUrl,
                string.IsNullOrWhiteSpace(query.ModelId) ? DefaultModel(query.ProviderId) : query.ModelId)
            {
                ProfileId = query.ProfileId,
                PresetId = query.PresetId,
                CustomHeaders = query.CustomHeaders,
            };
            var models = await _providerFactory.Create(connection, query.PendingKey)
                .ListModelsAsync(token).WaitAsync(token);
            if (!OwnsQuery(query)) return;
            if (query.DraftVersion != _draftVersion)
            {
                StatusText = query.Test ? "测试完成，但草稿已更改；结果未应用。" : "刷新完成，但草稿已更改；结果未应用。";
                return;
            }
            AvailableModels = models;
            CaptureCurrentDraft();
            _modelsRetryAfter = _clock.GetUtcNow() + ModelsCacheLifetime;
            StatusText = query.Test ? $"连接成功（尚未保存） · {ProviderStatusText} · {ModelStatusText}"
                : $"已刷新 {AvailableModels.Count} 个模型。";
        }
        catch (Exception error) when (IsProviderOperationFailure(error))
        {
            if (!OwnsQuery(query) || query.DraftVersion != _draftVersion) return;
            _modelsRetryAfter = _clock.GetUtcNow() + TimeSpan.FromSeconds(30);
            ErrorText = ProviderOperationError(query.Test ? "测试连接" : "刷新模型", error);
        }
        catch (Exception error)
        {
            if (OwnsQuery(query) && query.DraftVersion == _draftVersion)
                query.Completion.TrySetException(error);
        }
        finally
        {
            if (ReferenceEquals(_modelQuery, query)) _modelQuery = null;
            EndOperation(query.OperationVersion);
            query.Cancellation.Dispose();
            query.Completion.TrySetResult();
        }
    }

    private async Task SaveAsync()
    {
        var operationVersion = BeginOperation();
        var connectionVersion = _connectionVersion;
        var draftVersion = _draftVersion;
        bool OwnsSave() => operationVersion == _operationVersion && connectionVersion == _connectionVersion
            && draftVersion == _draftVersion;
        try
        {
            var connection = BuildConnection();
            _ = PromptBudget.Resolve(CurrentLimit(connection), connection.MaxOutputTokens);
            var pendingKey = _pendingApiKey;
            var target = CredentialTarget(connection.ProfileId);
            var keyOptional = _catalog.IsKeyOptional(connection.PresetId ?? connection.ProfileId, connection.BaseUrl);
            if (!string.IsNullOrEmpty(pendingKey))
            {
                await _credentials.SaveAsync(target, pendingKey, CancellationToken.None);
                // The captured credential may have changed even if the user has since moved to another draft.
                ConfiguredModels.Invalidate();
                if (!OwnsSave()) return;
                _keyCheckVersion++;
                IsKeySaved = true;
                _pendingApiKey = string.Empty;
                _draftVersion++;
                _connectionVersion++;
                draftVersion = _draftVersion;
                connectionVersion = _connectionVersion;
                _modelsRetryAfter = default;
            }
            else
            {
                var exists = await _credentials.ExistsAsync(target, CancellationToken.None);
                if (!OwnsSave()) return;
                _keyCheckVersion++;
                IsKeySaved = exists;
                if (!exists && !keyOptional)
                    throw new ProviderRequestException(ProviderFailureCategory.Configuration, "请先输入 API Key。");
            }

            ModelConnectionSettings savedConnection;
            IReadOnlyList<ModelEntry> updatedModels;
            lock (_settings)
            {
                var current = _settings.Load();
                var profile = BuildProfileForSave(connection);
                updatedModels = profile.Models;
                var profiles = current.ModelLibrary.Profiles.ToList();
                var idx = profiles.FindIndex(p => string.Equals(p.ProfileId, profile.ProfileId, StringComparison.Ordinal));
                if (idx >= 0) profiles[idx] = profile;
                else profiles.Add(profile);
                var nextLibrary = new ModelLibrary(profiles, new ActiveModelRef(profile.ProfileId, connection.ModelId));
                var nextSettings = DialogueSettings.FromLibrary(nextLibrary, current.ShowReasoning) with
                {
                    ModelConnection = connection,
                };
                _settings.Save(nextSettings);
                savedConnection = nextSettings.ModelConnection!;
            }

            SavedModels = updatedModels;
            CaptureCurrentDraft();
            OnPropertyChanged(nameof(ActiveProfileId));
            OnPropertyChanged(nameof(ActiveModelId));
            OnPropertyChanged(nameof(Profiles));
            ConnectionSaved?.Invoke(savedConnection);
            StatusText = $"已保存 · {ProviderStatusText} · {ModelStatusText}";
        }
        catch (ArgumentException error)
        {
            if (OwnsSave()) ErrorText = $"设置无效：{error.Message}";
        }
        catch (PromptBudgetException)
        {
            if (OwnsSave()) ErrorText = "最大输出超出模型限制，或没有为输入留下空间。";
        }
        catch (ProviderRequestException error)
        {
            if (OwnsSave()) ErrorText = error.Message;
        }
        finally
        {
            EndOperation(operationVersion);
        }
    }

    private async Task ClearKeyAsync()
    {
        var operationVersion = BeginOperation();
        var connectionVersion = _connectionVersion;
        var profileId = SelectedProfileId;
        try
        {
            await _credentials.DeleteAsync(CredentialTarget(profileId), CancellationToken.None);
            ConfiguredModels.Invalidate();
            if (operationVersion != _operationVersion || connectionVersion != _connectionVersion) return;
            _pendingApiKey = string.Empty;
            IsKeySaved = false;
            InvalidateDraftConnection();
            StatusText = "API Key 已清除。";
        }
        finally { EndOperation(operationVersion); }
    }

    private void SeedDraftsFromSettings(DialogueSettings settings)
    {
        foreach (var profile in settings.ModelLibrary.Profiles)
        {
            var draft = CreateDraftFromProfile(profile, settings.ModelLibrary.Active);
            RegisterDraft(draft);
        }

        if (_drafts.Count == 0 && settings.ModelConnection is { } connection)
        {
            var reconciled = ModelLibrary.Reconcile(ModelLibrary.Empty, connection);
            foreach (var profile in reconciled.Profiles)
            {
                var draft = CreateDraftFromProfile(profile, reconciled.Active);
                RegisterDraft(draft);
            }
        }

        if (_drafts.Count == 0)
        {
            var fallback = CreateDraftFromProvider(Providers[0], Providers[0].ProviderId);
            RegisterDraft(fallback);
        }
    }

    private ProfileDraft GetOrCreateDraft(string profileId)
    {
        if (_drafts.TryGetValue(profileId, out var existing))
        {
            return existing;
        }

        var loaded = _settings.Load();
        if (loaded.ModelLibrary.FindProfile(profileId) is { } profile)
        {
            var fromProfile = CreateDraftFromProfile(profile, loaded.ModelLibrary.Active);
            RegisterDraft(fromProfile);
            return fromProfile;
        }

        if (_catalog.FindPreset(profileId) is { } preset)
        {
            var fromPreset = CreateDraftFromPreset(preset, profileId, preset.DisplayName, seedRecommendedModels: !IsLegacyProviderProfileId(profileId));
            RegisterDraft(fromPreset);
            return fromPreset;
        }

        var provider = Providers.FirstOrDefault(p => string.Equals(p.ProviderId, profileId, StringComparison.Ordinal))
            ?? Providers[0];
        var created = CreateDraftFromProvider(provider, profileId);
        RegisterDraft(created);
        return created;
    }

    private void RegisterDraft(ProfileDraft draft)
    {
        _drafts[draft.ProfileId] = draft;
        if (!_profileOrder.Contains(draft.ProfileId, StringComparer.Ordinal))
        {
            _profileOrder.Add(draft.ProfileId);
        }
    }

    private ProfileDraft CreateDraftFromProfile(ModelProfile profile, ActiveModelRef? active)
    {
        var selectedEntry = (active is not null && string.Equals(active.ProfileId, profile.ProfileId, StringComparison.Ordinal)
                ? profile.FindModel(active.ModelId)
                : null)
            ?? profile.Models.FirstOrDefault(m => m.Enabled)
            ?? profile.Models.FirstOrDefault();

        var modelId = selectedEntry?.ModelId ?? DefaultModel(profile.Kind);
        var displayName = !string.IsNullOrWhiteSpace(profile.DisplayName)
            ? profile.DisplayName
            : ResolveDefaultDisplayName(profile.PresetId, profile.Kind, profile.ProfileId);
        var headers = profile.CustomHeaders is { Count: > 0 }
            ? new Dictionary<string, string>(profile.CustomHeaders, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        return new ProfileDraft
        {
            ProfileId = profile.ProfileId,
            ProviderId = profile.Kind,
            PresetId = profile.PresetId ?? (_catalog.FindPreset(profile.ProfileId)?.PresetId),
            DisplayName = displayName,
            BaseUrl = profile.BaseUrl,
            ModelId = modelId,
            ContextWindowOverrideText = selectedEntry?.ContextWindowOverride?.ToString() ?? string.Empty,
            MaxOutputTokensText = (selectedEntry?.MaxOutputTokens ?? 2048).ToString(),
            ToolsSupported = selectedEntry?.ToolsSupported,
            SavedModels = profile.Models.ToList(),
            CustomHeaders = headers,
        };
    }

    private ProfileDraft CreateDraftFromPreset(
        ProviderPresetDescriptor preset,
        string profileId,
        string displayName,
        bool seedRecommendedModels)
    {
        var defaultModel = !string.IsNullOrWhiteSpace(preset.DefaultModelId)
            ? preset.DefaultModelId
            : DefaultModel(preset.Kind);
        var models = seedRecommendedModels && !string.IsNullOrWhiteSpace(preset.DefaultModelId)
            ? new List<ModelEntry>
            {
                new(preset.DefaultModelId, preset.DefaultModelId, enabled: true, source: ModelEntrySource.Manual),
            }
            : [];
        var headers = preset.DefaultHeaders is { Count: > 0 }
            ? new Dictionary<string, string>(preset.DefaultHeaders, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return new ProfileDraft
        {
            ProfileId = profileId,
            ProviderId = preset.Kind,
            PresetId = preset.PresetId,
            DisplayName = displayName,
            BaseUrl = preset.DefaultBaseUrl,
            ModelId = defaultModel,
            ContextWindowOverrideText = string.Empty,
            MaxOutputTokensText = "2048",
            SavedModels = models,
            CustomHeaders = headers,
        };
    }

    private ProfileDraft CreateDraftFromProvider(ProviderDescriptor provider, string profileId)
    {
        return new ProfileDraft
        {
            ProfileId = profileId,
            ProviderId = provider.ProviderId,
            PresetId = _catalog.FindPreset(provider.ProviderId)?.PresetId,
            DisplayName = provider.DisplayName,
            BaseUrl = provider.DefaultBaseUrl,
            ModelId = DefaultModel(provider.ProviderId),
            ContextWindowOverrideText = string.Empty,
            MaxOutputTokensText = "2048",
            SavedModels = [],
            CustomHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
        };
    }

    private void CaptureCurrentDraft(string? providerIdOverride = null)
    {
        if (_applyingDraft || string.IsNullOrWhiteSpace(SelectedProfileId)) return;
        SyncActiveModelParametersIntoSavedModels();
        var draft = new ProfileDraft
        {
            ProfileId = SelectedProfileId,
            ProviderId = providerIdOverride ?? SelectedProviderId,
            PresetId = SelectedPresetId,
            DisplayName = ProfileDisplayName,
            BaseUrl = BaseUrl,
            ModelId = ModelId,
            ContextWindowOverrideText = ContextWindowOverrideText,
            MaxOutputTokensText = MaxOutputTokensText,
            ToolsSupported = ToolsSupported,
            SavedModels = SavedModels.ToList(),
            AvailableModels = AvailableModels,
            CustomHeaders = new Dictionary<string, string>(_customHeaders, StringComparer.OrdinalIgnoreCase),
        };
        RegisterDraft(draft);
    }

    private void SyncActiveModelParametersIntoSavedModels()
    {
        if (string.IsNullOrWhiteSpace(ModelId) || SavedModels.Count == 0) return;
        var index = -1;
        for (var i = 0; i < SavedModels.Count; i++)
        {
            if (string.Equals(SavedModels[i].ModelId, ModelId, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }
        if (index < 0) return;

        int? capacity = null;
        if (!string.IsNullOrWhiteSpace(ContextWindowOverrideText))
        {
            if (!int.TryParse(ContextWindowOverrideText, out var parsed) || parsed <= 0) return;
            capacity = parsed;
        }
        if (!int.TryParse(MaxOutputTokensText, out var output) || output <= 0) return;

        var existing = SavedModels[index];
        var updated = new ModelEntry(
            existing.ModelId,
            existing.DisplayName,
            enabled: existing.Enabled,
            source: existing.Source,
            toolsSupported: ToolsSupported ?? existing.ToolsSupported,
            contextWindowOverride: capacity,
            maxOutputTokens: output);
        if (Equals(existing, updated)) return;
        var copy = SavedModels.ToList();
        copy[index] = updated;
        var previousApplying = _applyingDraft;
        _applyingDraft = true;
        try
        {
            SavedModels = copy;
        }
        finally
        {
            _applyingDraft = previousApplying;
        }
    }

    private void ApplyDraft(ProfileDraft draft)
    {
        _pendingApiKey = string.Empty;
        IsKeySaved = false;
        InvalidateDraftConnection();
        _applyingDraft = true;
        try
        {
            SelectedProfileId = draft.ProfileId;
            SelectedProviderId = draft.ProviderId;
            SelectedPresetId = draft.PresetId;
            ProfileDisplayName = draft.DisplayName;
            BaseUrl = draft.BaseUrl;
            ModelId = draft.ModelId;
            ContextWindowOverrideText = draft.ContextWindowOverrideText;
            MaxOutputTokensText = draft.MaxOutputTokensText;
            ToolsSupported = draft.ToolsSupported;
            SavedModels = draft.SavedModels.ToArray();
            AvailableModels = draft.AvailableModels;
            _customHeaders = new Dictionary<string, string>(draft.CustomHeaders, StringComparer.OrdinalIgnoreCase);
            IsModelPickerOpen = false;
        }
        finally
        {
            _applyingDraft = false;
        }

        OnPropertyChanged(nameof(CustomHeaders));
        OnPropertyChanged(nameof(ProviderStatusText));
        OnPropertyChanged(nameof(ModelStatusText));
        OnPropertyChanged(nameof(ContextLimitText));
        OnPropertyChanged(nameof(IsKeyOptional));
        OnPropertyChanged(nameof(KeyStateText));
        OnPropertyChanged(nameof(Profiles));
    }

    private ModelProfile BuildProfileForSave(ModelConnectionSettings connection)
    {
        SyncActiveModelParametersIntoSavedModels();
        var models = SavedModels.ToList();
        var activeIndex = models.FindIndex(m => string.Equals(m.ModelId, connection.ModelId, StringComparison.Ordinal));
        var discovered = AvailableModels.FirstOrDefault(m => string.Equals(m.Id, connection.ModelId, StringComparison.Ordinal));
        if (activeIndex >= 0)
        {
            var existing = models[activeIndex];
            models[activeIndex] = new ModelEntry(
                existing.ModelId,
                existing.DisplayName,
                enabled: true,
                source: existing.Source,
                toolsSupported: connection.ToolsSupported,
                contextWindowOverride: connection.ContextWindowOverride,
                maxOutputTokens: connection.MaxOutputTokens);
        }
        else
        {
            models.Add(new ModelEntry(
                connection.ModelId,
                discovered?.DisplayName ?? connection.ModelId,
                enabled: true,
                source: discovered is not null ? ModelEntrySource.Discovered : ModelEntrySource.Manual,
                toolsSupported: connection.ToolsSupported,
                contextWindowOverride: connection.ContextWindowOverride,
                maxOutputTokens: connection.MaxOutputTokens));
        }

        var displayName = !string.IsNullOrWhiteSpace(ProfileDisplayName)
            ? ProfileDisplayName.Trim()
            : ResolveDefaultDisplayName(connection.PresetId, connection.ProviderId, connection.ProfileId);

        return new ModelProfile(
            connection.ProfileId,
            connection.ProviderId,
            connection.BaseUrl,
            models,
            displayName,
            connection.PresetId,
            connection.ModelId,
            connection.CustomHeaders);
    }

    private string ResolveDefaultDisplayName(string? presetId, string providerId, string profileId)
    {
        if (!string.IsNullOrWhiteSpace(presetId) && _catalog.FindPreset(presetId) is { } preset)
            return preset.DisplayName;
        if (_catalog.FindPreset(profileId) is { } profilePreset)
            return profilePreset.DisplayName;
        return Providers.FirstOrDefault(provider => provider.ProviderId == providerId)?.DisplayName ?? providerId;
    }

    private string NextUniqueDisplayName(string baseName)
    {
        var existingNames = _drafts.Values
            .Select(d => d.DisplayName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!existingNames.Contains(baseName)) return baseName;
        var suffix = 2;
        while (existingNames.Contains($"{baseName} {suffix}"))
        {
            suffix++;
        }
        return $"{baseName} {suffix}";
    }

    private static bool IsLegacyProviderProfileId(string profileId) =>
        string.Equals(profileId, "openai", StringComparison.Ordinal) ||
        string.Equals(profileId, "deepseek", StringComparison.Ordinal) ||
        string.Equals(profileId, "custom-openai-compatible", StringComparison.Ordinal);

    private long BeginOperation()
    {
        var version = ++_operationVersion;
        CancelModelQuery();
        IsBusy = true;
        ErrorText = string.Empty;
        return version;
    }

    private void EndOperation(long version)
    {
        if (version == _operationVersion) IsBusy = false;
    }

    private void InvalidateDraftConnection()
    {
        _draftVersion++;
        _connectionVersion++;
        _keyCheckVersion++;
        _operationVersion++;
        CancelModelQuery();
        _modelsRetryAfter = default;
        AvailableModels = Array.Empty<ProviderModel>();
        IsBusy = false;
        ErrorText = string.Empty;
        StatusText = "未测试连接。";
    }

    private void CancelModelQuery()
    {
        var query = _modelQuery;
        _modelQuery = null;
        try { query?.Cancellation.Cancel(); }
        catch (ObjectDisposedException) { /* Completion raced with detaching the old query. */ }
    }

    private static bool IsProviderOperationFailure(Exception error) => error is ArgumentException
        or ProviderRequestException or OperationCanceledException or System.Net.Http.HttpRequestException
        or System.IO.IOException or System.ComponentModel.Win32Exception;

    private static string ProviderOperationError(string operation, Exception error) => error switch
    {
        ArgumentException => $"{operation}失败：设置无效。",
        ProviderRequestException providerError => $"{operation}失败：{providerError.Message}",
        OperationCanceledException => $"{operation}失败：请求超时，请重试。",
        System.ComponentModel.Win32Exception => $"{operation}失败：无法读取已保存的凭据。",
        _ => $"{operation}失败：无法连接模型服务。",
    };

    private sealed class ProfileDraft
    {
        public required string ProfileId { get; init; }
        public required string ProviderId { get; set; }
        public string? PresetId { get; set; }
        public required string DisplayName { get; set; }
        public required string BaseUrl { get; set; }
        public required string ModelId { get; set; }
        public string ContextWindowOverrideText { get; set; } = string.Empty;
        public string MaxOutputTokensText { get; set; } = "2048";
        public bool? ToolsSupported { get; set; }
        public List<ModelEntry> SavedModels { get; set; } = [];
        public IReadOnlyList<ProviderModel> AvailableModels { get; set; } = Array.Empty<ProviderModel>();
        public Dictionary<string, string> CustomHeaders { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ModelQuery(long connectionVersion, long draftVersion, long operationVersion,
        string profileId, string providerId, string? presetId, string baseUrl, string modelId,
        IReadOnlyDictionary<string, string>? customHeaders,
        string pendingKey, bool isKeyOptional, bool explicitRequest, bool test, CancellationTokenSource cancellation)
    {
        public long ConnectionVersion { get; } = connectionVersion;
        public long DraftVersion { get; } = draftVersion;
        public long OperationVersion { get; } = operationVersion;
        public string ProfileId { get; } = profileId;
        public string ProviderId { get; } = providerId;
        public string? PresetId { get; } = presetId;
        public string BaseUrl { get; } = baseUrl;
        public string ModelId { get; } = modelId;
        public IReadOnlyDictionary<string, string>? CustomHeaders { get; } = customHeaders;
        public string PendingKey { get; } = pendingKey;
        public bool IsKeyOptional { get; } = isKeyOptional;
        public bool ExplicitRequest { get; set; } = explicitRequest;
        public bool Test { get; set; } = test;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static string CredentialTarget(string profileId) => $"fgo-pet/provider/{profileId}";

    private static string DefaultModel(string providerId) =>
        providerId switch
        {
            "deepseek" => "deepseek-chat",
            _ => "gpt-4o-mini",
        };
}
