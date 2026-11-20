using System.IO;
using System.Text.Json;
using System.Timers;
using FgoPet.App.CardDeck;
using FgoPet.App.Dialogue;
using FgoPet.App.Focus;
using FgoPet.App.Main;
using FgoPet.App.Runtime;
using FgoPet.App.Services;
using FgoPet.App.Theming;
using FgoPet.App.Windowing;
using FgoPet.Core.Focus;
using FgoPet.Core.Portraits;
using FgoPet.Core.Todo;
using FgoPet.Core.Windowing;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Lifecycle;
using Microsoft.Extensions.DependencyInjection;

namespace FgoPet.App.Bootstrap;

public static class CardDeckRegistration
{
    public static IServiceCollection AddCardDeckShell(this IServiceCollection services, string storageRoot)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageRoot);

        return services
            .AddSingleton<CardDeckIconStore>()
            .AddSingleton<ICardDeckSession>(provider => new CardDeckSession(
                provider.GetService<IFocusSessionService>(),
                provider.GetService<IFocusNativeDispatcher>(),
                provider.GetService<TodoApplicationService>(),
                provider.GetService<ConversationViewModel>(),
                provider.GetService<ICompanionAwarenessControls>(),
                provider.GetService<AppRuntime>(),
                provider.GetService<CompanionPresentation>(),
                provider.GetRequiredService<TimeProvider>(),
                provider.GetRequiredService<IProcessLifetime>().StoppingToken,
                provider.GetRequiredService<CardDeckIconStore>(),
                provider.GetService<IChatWorkspaceSelection>(),
                provider.GetService<IChatImageSelection>(),
                provider.GetService<IChatWindowSelection>()))
            .AddSingleton(provider => new CardDeckWebSurfaceFactory(
                provider.GetRequiredService<ICardDeckSession>(),
                storageRoot,
                provider.GetService<ThemeService>(),
                loadLocalImage: provider.GetRequiredService<CardDeckIconStore>().LoadAsync))
            .AddSingleton(provider => new CardDeckCoordinator(
                provider.GetRequiredService<ICardDeckSession>(),
                provider.GetRequiredService<CardDeckWebSurfaceFactory>(),
                provider.GetRequiredService<IScreenLayoutService>(),
                provider.GetRequiredService<PortraitWindow>(),
                provider.GetRequiredService<PortraitWindowCoordinator>(),
                storageRoot,
                provider.GetRequiredService<CardDeckIconStore>()));
    }
}

/// <summary>Composes Focus, Todo, Dialogue, and CompanionAwareness owners into the neutral Card Shuffle deck contract.</summary>
public sealed class CardDeckSession : ICardDeckSession
{
    private const int MaxTemporaryCards = 8;

    private enum FedBindingKind
    {
        File,
        Folder,
        Pack,
        Window,
    }

    private sealed record FedCardBinding(
        string CardId,
        string DedupeKey,
        FedBindingKind Kind,
        string? FullPath,
        bool IsImage,
        string DisplayName,
        string ApplicationName,
        string? IconAssetId);

    private readonly IFocusSessionService? _focus;
    private readonly IFocusNativeDispatcher? _focusDispatcher;
    private readonly TodoApplicationService? _todos;
    private readonly ConversationViewModel? _conversation;
    private readonly ICompanionAwarenessControls? _awareness;
    private readonly AppRuntime? _runtime;
    private readonly CompanionPresentation? _presentation;
    private readonly TimeProvider _time;
    private readonly CancellationToken _stoppingToken;
    private readonly CancellationTokenRegistration _stoppingRegistration;
    private readonly CardDeckIconStore? _iconStore;
    private readonly IChatWorkspaceSelection? _workspaceSelection;
    private readonly IChatImageSelection? _imageSelection;
    private readonly IChatWindowSelection? _windowSelection;

    private readonly object _gate = new();
    private readonly List<CardDeckItem> _temporaryCards = [];
    private readonly Dictionary<string, FedCardBinding> _fedBindings = new(StringComparer.Ordinal);
    private readonly System.Timers.Timer _focusTicker;
    private CardDeckMode _mode = CardDeckMode.IdlePeek;
    private string _activeCardId = "focus";
    private string _side = "center";
    private double _anchorOffsetX;
    private int _focusMinutes = 25;
    private bool _disposed;

    public CardDeckSession(
        IFocusSessionService? focus = null,
        IFocusNativeDispatcher? focusDispatcher = null,
        TodoApplicationService? todos = null,
        ConversationViewModel? conversation = null,
        ICompanionAwarenessControls? awareness = null,
        AppRuntime? runtime = null,
        CompanionPresentation? presentation = null,
        TimeProvider? time = null,
        CancellationToken stoppingToken = default,
        CardDeckIconStore? iconStore = null,
        IChatWorkspaceSelection? workspaceSelection = null,
        IChatImageSelection? imageSelection = null,
        IChatWindowSelection? windowSelection = null)
    {
        _focus = focus;
        _focusDispatcher = focusDispatcher;
        _todos = todos;
        _conversation = conversation;
        _awareness = awareness;
        _runtime = runtime;
        _presentation = presentation;
        _time = time ?? TimeProvider.System;
        _stoppingToken = stoppingToken;
        _iconStore = iconStore;
        _workspaceSelection = workspaceSelection;
        _imageSelection = imageSelection;
        _windowSelection = windowSelection;

        _focusTicker = new System.Timers.Timer(1000) { AutoReset = true };
        _focusTicker.Elapsed += OnFocusTickerElapsed;

        if (_focus is not null) _focus.SnapshotChanged += OnFocusSnapshotChanged;
        if (_todos is not null) _todos.Changed += OnTodosChanged;
        if (_conversation is not null)
        {
            _conversation.PropertyChanged += OnConversationPropertyChanged;
            _conversation.AssistantReplyCompleted += OnAssistantReplyCompleted;
        }
        if (_runtime is not null) _runtime.ActiveRoleChanged += OnActiveRoleChanged;

        if (stoppingToken.CanBeCanceled)
        {
            _stoppingRegistration = stoppingToken.Register(Dispose);
        }

        UpdateFocusTicker();
    }

    public event Action<CardDeckSnapshot>? Changed;
    public event Action<IReadOnlyList<CardDeckHitRect>>? HitRegionsChanged;
    public event Action<string>? HostNavigationRequested;

    public CardDeckSnapshot ReadSnapshot()
    {
        lock (_gate)
        {
            return BuildSnapshotLocked();
        }
    }

    public void SetMode(CardDeckMode mode, string? cardId = null)
    {
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed) return;
            _mode = mode;
            if (!string.IsNullOrWhiteSpace(cardId))
            {
                _activeCardId = cardId;
            }
            snapshot = BuildSnapshotLocked();
        }
        Changed?.Invoke(snapshot);
    }

    public void SetAnchorSide(string side)
    {
        var normalized = side?.ToLowerInvariant() switch
        {
            "left" => "left",
            "right" => "right",
            _ => "center",
        };
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed || _side == normalized) return;
            _side = normalized;
            snapshot = BuildSnapshotLocked();
        }
        Changed?.Invoke(snapshot);
    }

    public void SetAnchorOffset(double offsetDip)
    {
        var normalized = double.IsFinite(offsetDip) ? Math.Round(offsetDip * 2.0, MidpointRounding.AwayFromZero) / 2.0 : 0.0;
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed || Math.Abs(_anchorOffsetX - normalized) < 0.5) return;
            _anchorOffsetX = normalized;
            snapshot = BuildSnapshotLocked();
        }
        Changed?.Invoke(snapshot);
    }

    public void PresentFedFile(CardDeckFedFileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed
            || string.IsNullOrWhiteSpace(request.FullPath)
            || request.FullPath.StartsWith("\\\\", StringComparison.Ordinal)
            || !Path.IsPathFullyQualified(request.FullPath))
        {
            return;
        }

        var canonical = Path.GetFullPath(request.FullPath);
        var ext = request.IsDirectory ? string.Empty : Path.GetExtension(canonical).ToLowerInvariant();
        var isPack = !request.IsDirectory && ext == ".fgopetpack";
        var bindingKind = request.IsDirectory ? FedBindingKind.Folder : isPack ? FedBindingKind.Pack : FedBindingKind.File;
        var sourceKind = request.IsDirectory ? "folder" : request.IsImage ? "image" : "file";
        var actionLabel = bindingKind switch
        {
            FedBindingKind.Folder => "绑定工作区",
            FedBindingKind.Pack => "角色包设置",
            _ when request.IsImage => "发给玛修看",
            _ => "去对话聊",
        };
        var subtitle = !string.IsNullOrWhiteSpace(request.PreviewNote)
            ? request.PreviewNote!
            : bindingKind switch
            {
                FedBindingKind.Folder => "点击设为当前对话工作区",
                FedBindingKind.Pack => "角色包文件 · 点击前往设置导入",
                _ when request.IsImage => "已接住图片 · 点击带入对话",
                _ => "已接住文件 · 点击带入对话",
            };

        var cardId = "fed-file-" + Guid.NewGuid().ToString("N")[..10];
        var badge = string.IsNullOrWhiteSpace(request.ExtensionBadge) ? "FILE" : request.ExtensionBadge;
        var accent = string.IsNullOrWhiteSpace(request.AccentToken) ? "cobalt" : request.AccentToken;
        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.FedFile,
            Pill: Limit(badge, 10),
            Title: Limit(request.DisplayName, 44),
            Subtitle: Limit(subtitle, 64),
            PrimaryActionLabel: actionLabel,
            PrimaryActive: false,
            CanExpand: true,
            IsTemporary: true,
            VisualShell: new CardVisualShell(request.IconAssetId, accent, PreferBlurTextPane: true),
            FedDetail: new CardFedDetail(sourceKind, Limit(request.SizeMeta, 28), Limit(badge, 10)));

        var binding = new FedCardBinding(
            cardId,
            "file:" + canonical.ToUpperInvariant(),
            bindingKind,
            canonical,
            request.IsImage,
            request.DisplayName,
            string.Empty,
            request.IconAssetId);

        InsertFedCard(item, binding);
    }

    public void PresentFedWindow(CardDeckFedWindowRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed) return;

        var title = string.IsNullOrWhiteSpace(request.WindowTitle)
            ? (string.IsNullOrWhiteSpace(request.ApplicationName) ? "桌面窗口" : request.ApplicationName.Trim())
            : request.WindowTitle.Trim();
        var app = string.IsNullOrWhiteSpace(request.ApplicationName) ? "Window" : request.ApplicationName.Trim();
        var cardId = "fed-win-" + Guid.NewGuid().ToString("N")[..10];
        var accent = string.IsNullOrWhiteSpace(request.AccentToken) ? "violet" : request.AccentToken;

        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.FedWindow,
            Pill: "窗口",
            Title: Limit(title, 44),
            Subtitle: Limit($"{app} · 点击读取并聊", 64),
            PrimaryActionLabel: "读取并聊",
            PrimaryActive: false,
            CanExpand: true,
            IsTemporary: true,
            VisualShell: new CardVisualShell(request.IconAssetId, accent, PreferBlurTextPane: true),
            FedDetail: new CardFedDetail("window", "桌面窗口", "WIN"));

        var binding = new FedCardBinding(
            cardId,
            $"window:{app.ToUpperInvariant()}|{title.ToUpperInvariant()}",
            FedBindingKind.Window,
            null,
            false,
            title,
            app,
            request.IconAssetId);

        InsertFedCard(item, binding);
    }

    private void InsertFedCard(CardDeckItem item, FedCardBinding binding)
    {
        List<string> staleIcons;
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed) return;
            staleIcons = [];

            for (var i = _temporaryCards.Count - 1; i >= 0; i--)
            {
                var existing = _temporaryCards[i];
                if (_fedBindings.TryGetValue(existing.Id, out var oldBinding)
                    && string.Equals(oldBinding.DedupeKey, binding.DedupeKey, StringComparison.Ordinal))
                {
                    _temporaryCards.RemoveAt(i);
                    _fedBindings.Remove(existing.Id);
                    if (!string.IsNullOrWhiteSpace(oldBinding.IconAssetId)
                        && !string.Equals(oldBinding.IconAssetId, binding.IconAssetId, StringComparison.Ordinal))
                    {
                        staleIcons.Add(oldBinding.IconAssetId);
                    }
                }
            }

            _temporaryCards.Insert(0, item);
            _fedBindings[item.Id] = binding;

            while (_temporaryCards.Count > MaxTemporaryCards)
            {
                var lastIdx = _temporaryCards.Count - 1;
                var evicted = _temporaryCards[lastIdx];
                _temporaryCards.RemoveAt(lastIdx);
                if (_fedBindings.Remove(evicted.Id, out var evictedBinding)
                    && !string.IsNullOrWhiteSpace(evictedBinding.IconAssetId))
                {
                    staleIcons.Add(evictedBinding.IconAssetId);
                }
            }

            _activeCardId = item.Id;
            _mode = CardDeckMode.Stack;
            snapshot = BuildSnapshotLocked();
        }

        foreach (var iconId in staleIcons)
        {
            _iconStore?.Remove(iconId);
        }

        TriggerHappyReaction();
        Changed?.Invoke(snapshot);
    }

    public async ValueTask<CardDeckCommandResult> HandleCommandAsync(CardDeckCommand command, CancellationToken cancellationToken)
    {
        if (_disposed || _stoppingToken.IsCancellationRequested)
            return new CardDeckCommandResult(false, ErrorCode: "DECK_DISPOSED");

        ArgumentNullException.ThrowIfNull(command);

        switch (command.Type)
        {
            case CardDeckCommands.Get:
                return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });

            case CardDeckCommands.Mode:
                return HandleModeCommand(command.Payload);

            case CardDeckCommands.Shuffle:
                return HandleSelectCommand(command.Payload, "nextCardId");

            case CardDeckCommands.Select:
                return HandleSelectCommand(command.Payload, "cardId");

            case CardDeckCommands.Dismiss:
                return HandleDismissCommand(command.Payload);

            case CardDeckCommands.FocusToggle:
                return await HandleFocusToggleAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.FocusPreset:
                return HandleFocusPreset(command.Payload);

            case CardDeckCommands.TodoToggleComplete:
                return HandleTodoToggleComplete(command.Payload);

            case CardDeckCommands.TodoQuickAdd:
                return HandleTodoQuickAdd(command.Payload);

            case CardDeckCommands.ScreenToggle:
                return await HandleScreenToggleAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.FedAction:
                return await HandleFedActionAsync(command.Payload, cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ExpandDialogue:
                SetMode(CardDeckMode.IdlePeek);
                HostNavigationRequested?.Invoke(CardDeckHostNavigationTargets.Dialogue);
                return new CardDeckCommandResult(true);

            case CardDeckCommands.ExpandTodoWorkspace:
                SetMode(CardDeckMode.IdlePeek);
                HostNavigationRequested?.Invoke(CardDeckHostNavigationTargets.TodoWorkspace);
                return new CardDeckCommandResult(true);

            case CardDeckCommands.ExpandSettings:
                var target = ReadOptionalString(command.Payload, "target") == CardDeckHostNavigationTargets.SettingsAwareness
                    ? CardDeckHostNavigationTargets.SettingsAwareness
                    : CardDeckHostNavigationTargets.Settings;
                SetMode(CardDeckMode.IdlePeek);
                HostNavigationRequested?.Invoke(target);
                return new CardDeckCommandResult(true);

            case CardDeckCommands.HitRegions:
                return HandleHitRegionsCommand(command.Payload);

            default:
                return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_UNKNOWN");
        }
    }

    private CardDeckCommandResult HandleModeCommand(JsonElement payload)
    {
        var rawMode = ReadOptionalString(payload, "mode");
        if (string.IsNullOrWhiteSpace(rawMode) || !Enum.TryParse<CardDeckMode>(rawMode, ignoreCase: true, out var mode))
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        var cardId = ReadOptionalString(payload, "cardId");
        SetMode(mode, cardId);
        return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
    }

    private CardDeckCommandResult HandleSelectCommand(JsonElement payload, string propertyName)
    {
        var id = ReadOptionalString(payload, propertyName);
        if (string.IsNullOrWhiteSpace(id))
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            var built = BuildSnapshotLocked();
            if (!built.Cards.Any(c => string.Equals(c.Id, id, StringComparison.Ordinal)))
                return new CardDeckCommandResult(false, ErrorCode: "DECK_CARD_NOT_FOUND");
            _activeCardId = id;
            snapshot = BuildSnapshotLocked();
        }
        Changed?.Invoke(snapshot);
        return new CardDeckCommandResult(true, new { snapshot });
    }

    private CardDeckCommandResult HandleDismissCommand(JsonElement payload)
    {
        var id = ReadOptionalString(payload, "cardId");
        if (string.IsNullOrWhiteSpace(id))
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        string? dismissedIconId = null;
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            var removed = _temporaryCards.RemoveAll(c => string.Equals(c.Id, id, StringComparison.Ordinal));
            if (removed > 0)
            {
                if (_fedBindings.Remove(id, out var removedBinding))
                {
                    dismissedIconId = removedBinding.IconAssetId;
                }
            }
            else
            {
                // Base cards are rotated rather than destroyed
                var currentCards = BuildSnapshotLocked().Cards;
                var idx = currentCards.ToList().FindIndex(c => c.Id == id);
                if (idx >= 0 && currentCards.Count > 1)
                    _activeCardId = currentCards[(idx + 1) % currentCards.Count].Id;
            }
            snapshot = BuildSnapshotLocked();
        }
        if (dismissedIconId is not null) _iconStore?.Remove(dismissedIconId);
        Changed?.Invoke(snapshot);
        return new CardDeckCommandResult(true, new { snapshot });
    }

    private async ValueTask<CardDeckCommandResult> HandleFedActionAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var cardId = ReadOptionalString(payload, "cardId");
        if (string.IsNullOrWhiteSpace(cardId))
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        FedCardBinding? binding;
        lock (_gate)
        {
            _fedBindings.TryGetValue(cardId, out binding);
        }
        if (binding is null)
            return new CardDeckCommandResult(false, ErrorCode: "DECK_CARD_NOT_FOUND");

        SetMode(CardDeckMode.IdlePeek);
        string target = CardDeckHostNavigationTargets.Dialogue;
        switch (binding.Kind)
        {
            case FedBindingKind.Folder:
                await RunOnUiAsync(() =>
                {
                    if (_workspaceSelection is { CanChoose: true } && binding.FullPath is not null)
                    {
                        _workspaceSelection.Choose(() => binding.FullPath);
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.Pack:
                target = CardDeckHostNavigationTargets.Settings;
                break;

            case FedBindingKind.File:
                await RunOnUiAsync(async () =>
                {
                    if (binding.IsImage)
                    {
                        if (_imageSelection is { CanChoose: true } && binding.FullPath is not null)
                        {
                            await _imageSelection.ChooseAsync(() => binding.FullPath, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    else if (_conversation is not null && string.IsNullOrWhiteSpace(_conversation.InputText))
                    {
                        _conversation.InputText = $"帮我看看这个文件：{binding.DisplayName}";
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.Window:
                await RunOnUiAsync(async () =>
                {
                    if (_windowSelection is { CanChoose: true })
                    {
                        var candidates = _windowSelection.ListCandidates();
                        var match = candidates.FirstOrDefault(c =>
                                string.Equals(c.Application, binding.ApplicationName, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(c.Title, binding.DisplayName, StringComparison.Ordinal))
                            ?? candidates.FirstOrDefault(c =>
                                string.Equals(c.Application, binding.ApplicationName, StringComparison.OrdinalIgnoreCase));
                        if (match is not null)
                        {
                            var preview = await _windowSelection.PreviewAsync(match.Token, cancellationToken).ConfigureAwait(false);
                            if (preview is { CanAttach: true })
                            {
                                _windowSelection.AttachPreview();
                            }
                        }
                    }

                    if (_conversation is not null && string.IsNullOrWhiteSpace(_conversation.InputText))
                    {
                        _conversation.InputText = $"帮我看看「{binding.DisplayName}」这个窗口";
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;
        }

        HostNavigationRequested?.Invoke(target);
        return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
    }

    private static Task RunOnUiAsync(Action action, CancellationToken cancellationToken)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }
        return dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Send, cancellationToken).Task;
    }

    private static async Task RunOnUiAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            await action().ConfigureAwait(false);
            return;
        }
        await await dispatcher.InvokeAsync(action, System.Windows.Threading.DispatcherPriority.Send, cancellationToken).Task.ConfigureAwait(false);
    }

    private async ValueTask<CardDeckCommandResult> HandleFocusToggleAsync(CancellationToken cancellationToken)
    {
        if (_focus is null) return new CardDeckCommandResult(false, ErrorCode: "FOCUS_UNAVAILABLE");

        var errorCode = await InvokeFocusAsync(() =>
        {
            var current = _focus.Current;
            switch (current.Status)
            {
                case FocusStatus.Focusing:
                case FocusStatus.Breaking:
                    _focus.Pause();
                    return (string?)null;
                case FocusStatus.PausedFocus:
                case FocusStatus.PausedBreak:
                    _focus.Resume();
                    return null;
                default:
                    var servantId = _runtime?.ActiveRole?.ServantId;
                    if (string.IsNullOrWhiteSpace(servantId))
                        return "FOCUS_ROLE_REQUIRED";
                    int mins;
                    lock (_gate) mins = _focusMinutes;
                    _focus.Start(FocusPreset.Create(mins, 5, 1), servantId);
                    return null;
            }
        }, cancellationToken).ConfigureAwait(false);

        if (errorCode is not null)
            return new CardDeckCommandResult(false, ErrorCode: errorCode);

        UpdateFocusTicker();
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private CardDeckCommandResult HandleFocusPreset(JsonElement payload)
    {
        if (!payload.TryGetProperty("minutes", out var minutesEl) || !minutesEl.TryGetInt32(out var minutes)
            || minutes < 5 || minutes > 180)
        {
            return new CardDeckCommandResult(false, ErrorCode: "FOCUS_PRESET_INVALID");
        }

        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            _focusMinutes = minutes;
            snapshot = BuildSnapshotLocked();
        }
        Changed?.Invoke(snapshot);
        return new CardDeckCommandResult(true, new { snapshot });
    }

    private CardDeckCommandResult HandleTodoToggleComplete(JsonElement payload)
    {
        if (_todos is null) return new CardDeckCommandResult(false, ErrorCode: "TODO_UNAVAILABLE");
        var id = ReadOptionalString(payload, "id");
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
            return new CardDeckCommandResult(false, ErrorCode: "TODO_ID_INVALID");

        var item = _todos.Get(id);
        if (item is null)
            return new CardDeckCommandResult(false, ErrorCode: "TODO_NOT_FOUND");
        if (item.Steps.Any(step => !step.IsCompleted))
            return new CardDeckCommandResult(false, ErrorCode: "TODO_HAS_INCOMPLETE_STEPS");

        _todos.Complete(item);
        TriggerHappyReaction();
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private CardDeckCommandResult HandleTodoQuickAdd(JsonElement payload)
    {
        if (_todos is null) return new CardDeckCommandResult(false, ErrorCode: "TODO_UNAVAILABLE");
        var rawTitle = ReadOptionalString(payload, "title")?.Trim();
        if (string.IsNullOrWhiteSpace(rawTitle) || rawTitle.Length > 160)
            return new CardDeckCommandResult(false, ErrorCode: "TODO_TITLE_INVALID");

        _todos.Create(rawTitle, description: null, TodoPriority.Normal, dueAt: null);
        TriggerHappyReaction();
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleScreenToggleAsync(CancellationToken cancellationToken)
    {
        if (_awareness is null)
            return new CardDeckCommandResult(false, ErrorCode: "SCREEN_UNAVAILABLE");

        var status = _awareness.GetStatus();
        if (!status.Available || !status.ModelApprovalCurrent)
        {
            HostNavigationRequested?.Invoke(CardDeckHostNavigationTargets.SettingsAwareness);
            return new CardDeckCommandResult(false, ErrorCode: "SCREEN_APPROVAL_REQUIRED");
        }

        var nextOptions = status.Options with { ApplicationsEnabled = !status.Options.ApplicationsEnabled };
        await _awareness.ConfigureAsync(status.ContextToken, status.Revision, nextOptions, cancellationToken).ConfigureAwait(false);
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private CardDeckCommandResult HandleHitRegionsCommand(JsonElement payload)
    {
        if (!payload.TryGetProperty("rects", out var rectsEl) || rectsEl.ValueKind != JsonValueKind.Array)
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        var list = new List<CardDeckHitRect>();
        foreach (var item in rectsEl.EnumerateArray())
        {
            if (list.Count >= 64) break;
            if (item.ValueKind != JsonValueKind.Object) continue;
            if (!TryReadFinite(item, "x", out var x)
                || !TryReadFinite(item, "y", out var y)
                || !TryReadFinite(item, "width", out var w)
                || !TryReadFinite(item, "height", out var h)
                || w <= 0 || h <= 0)
            {
                continue;
            }
            list.Add(new CardDeckHitRect(Math.Max(0, x), Math.Max(0, y), w, h));
        }

        HitRegionsChanged?.Invoke(list);
        return new CardDeckCommandResult(true);
    }

    private CardDeckSnapshot BuildSnapshotLocked()
    {
        var focusCard = BuildFocusCardLocked();
        var todoCard = BuildTodoCard();
        var topicCard = BuildTopicCard();
        var screenCard = BuildScreenCard();

        var cards = new List<CardDeckItem>(_temporaryCards.Count + 4);
        cards.AddRange(_temporaryCards);
        cards.Add(focusCard);
        cards.Add(todoCard);
        cards.Add(topicCard);
        cards.Add(screenCard);

        var activeId = cards.Any(c => string.Equals(c.Id, _activeCardId, StringComparison.Ordinal))
            ? _activeCardId
            : cards[0].Id;

        var screenActive = screenCard.PrimaryActive;
        var screenLabel = screenActive ? "伴看中" : "已回避";
        var isOfflineModel = _conversation?.IsConfigurationRequired ?? true;

        return new CardDeckSnapshot(
            _mode,
            activeId,
            cards,
            _temporaryCards.Count,
            screenActive,
            screenLabel,
            isOfflineModel,
            _side,
            _anchorOffsetX);
    }

    private CardDeckItem BuildFocusCardLocked()
    {
        var session = _focus?.Current ?? FocusSession.Idle;
        var isRunning = session.Status is FocusStatus.Focusing or FocusStatus.Breaking;
        var remaining = session.IsCurrent ? session.RemainingSeconds : _focusMinutes * 60;
        var statusText = session.Status switch
        {
            FocusStatus.Focusing => "专注中",
            FocusStatus.PausedFocus => "已暂停",
            FocusStatus.Breaking => "休息中",
            FocusStatus.PausedBreak => "休息暂停",
            FocusStatus.Completed => "刚完成",
            _ => "就绪",
        };
        var canStart = !string.IsNullOrWhiteSpace(_runtime?.ActiveRole?.ServantId);
        var actionLabel = isRunning
            ? "暂停"
            : session.Status is FocusStatus.PausedFocus or FocusStatus.PausedBreak ? "继续" : "开始专注";

        return new CardDeckItem(
            Id: "focus",
            IndexLabel: "01",
            Kind: CardKind.Focus,
            Pill: isRunning ? "进行中" : "Focus",
            Title: "专注节律",
            Subtitle: $"{FormatClock(remaining)} · {statusText}",
            PrimaryActionLabel: actionLabel,
            PrimaryActive: isRunning,
            CanExpand: true,
            IsTemporary: false,
            FocusDetail: new CardFocusDetail(statusText, remaining, _focusMinutes, isRunning, canStart));
    }

    private CardDeckItem BuildTodoCard()
    {
        var nowLocal = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), TimeZoneInfo.Local);
        var active = (_todos?.ListActive() ?? [])
            .OrderBy(t => t.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.UpdatedAt)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToArray();

        var topEntries = active.Take(5).Select(t => new CardTodoEntry(
            t.Id,
            Limit(t.Title, 48),
            FormatDueMeta(t.DueAt, nowLocal),
            t.Steps.Any(s => !s.IsCompleted))).ToArray();

        var top = topEntries.FirstOrDefault();
        return new CardDeckItem(
            Id: "todo",
            IndexLabel: "02",
            Kind: CardKind.Todo,
            Pill: active.Length > 0 ? $"待办 · {active.Length}" : "已清空",
            Title: "今日待办",
            Subtitle: top is not null ? top.Title : "今日暂无待办",
            PrimaryActionLabel: top is not null ? "标为完成" : "新建待办",
            PrimaryActive: active.Length > 0,
            CanExpand: true,
            IsTemporary: false,
            TodoDetail: new CardTodoDetail(active.Length, topEntries));
    }

    private CardDeckItem BuildTopicCard()
    {
        var isOffline = _conversation?.IsConfigurationRequired ?? true;
        var latestReply = _conversation?.Turns
            .LastOrDefault(t => t.IsAssistant && t.HasVisibleText)?.Text;

        var subtitle = isOffline
            ? "未配模型 · 专注与待办可离线用"
            : string.IsNullOrWhiteSpace(latestReply)
                ? "轻触展开，和她随便聊聊"
                : Limit(latestReply.ReplaceLineEndings(" "), 64);

        return new CardDeckItem(
            Id: "topic",
            IndexLabel: "03",
            Kind: CardKind.Topic,
            Pill: isOffline ? "离线模式" : "Topic",
            Title: "桌边对话",
            Subtitle: subtitle,
            PrimaryActionLabel: "打开对话",
            PrimaryActive: !isOffline,
            CanExpand: true,
            IsTemporary: false);
    }

    private CardDeckItem BuildScreenCard()
    {
        var status = _awareness?.GetStatus();
        var available = status?.Available ?? false;
        var approved = status?.ModelApprovalCurrent ?? false;
        var enabled = available && approved && (status?.Options.ApplicationsEnabled ?? false);

        var summary = !available
            ? "桌面感知未初始化"
            : !approved
                ? "需先在设置授权桌面应用概览"
                : enabled
                    ? "已开启白名单应用概览"
                    : "已暂停桌面感知，隐私回避中";

        return new CardDeckItem(
            Id: "screen",
            IndexLabel: "04",
            Kind: CardKind.Screen,
            Pill: enabled ? "伴看中" : "已回避",
            Title: "桌面视角",
            Subtitle: summary,
            PrimaryActionLabel: enabled ? "回避桌面" : "开启伴看",
            PrimaryActive: enabled,
            CanExpand: true,
            IsTemporary: false,
            ScreenDetail: new CardScreenDetail(available, enabled, approved, summary));
    }

    private void TriggerHappyReaction()
    {
        if (_runtime?.ActiveRole is { } role)
        {
            _presentation?.Apply(role, ExpressionSemantic.Happy);
        }
    }

    private Task<T> InvokeFocusAsync<T>(Func<T> op, CancellationToken ct)
    {
        if (_focusDispatcher is null) return Task.FromResult(op());
        return _focusDispatcher.InvokeAsync(op, ct).AsTask();
    }

    private void UpdateFocusTicker()
    {
        var status = _focus?.Current.Status ?? FocusStatus.Idle;
        var running = status is FocusStatus.Focusing or FocusStatus.Breaking;
        if (running && !_disposed) _focusTicker.Start();
        else _focusTicker.Stop();
    }

    private void OnFocusTickerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (_disposed || _stoppingToken.IsCancellationRequested)
        {
            _focusTicker.Stop();
            return;
        }
        PublishCurrentSnapshot();
    }

    private void OnFocusSnapshotChanged(object? sender, EventArgs e)
    {
        UpdateFocusTicker();
        PublishCurrentSnapshot();
    }

    private void OnTodosChanged() => PublishCurrentSnapshot();

    private void OnConversationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ConversationViewModel.IsConfigurationRequired)
            or nameof(ConversationViewModel.IsConversationEmpty))
        {
            PublishCurrentSnapshot();
        }
    }

    private void OnAssistantReplyCompleted(ConversationTurnViewModel _) => PublishCurrentSnapshot();

    private void OnActiveRoleChanged(object? sender, AppStateChangedEventArgs<ActiveRoleState> e) => PublishCurrentSnapshot();

    private void PublishCurrentSnapshot()
    {
        if (_disposed) return;
        Changed?.Invoke(ReadSnapshot());
    }

    private static string? ReadOptionalString(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object
        && payload.TryGetProperty(name, out var prop)
        && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static bool TryReadFinite(JsonElement obj, string name, out double value)
    {
        value = 0;
        return obj.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static string FormatClock(int seconds)
    {
        var safe = Math.Max(0, seconds);
        return $"{safe / 60:00}:{safe % 60:00}";
    }

    private static string FormatDueMeta(DateTimeOffset? dueAtUtc, DateTimeOffset nowLocal)
    {
        if (dueAtUtc is null) return "待办";
        var local = TimeZoneInfo.ConvertTime(dueAtUtc.Value, TimeZoneInfo.Local);
        if (local < nowLocal) return "已逾期";
        if (local.Date == nowLocal.Date) return $"今日 {local:HH:mm}";
        return local.ToString("MM-dd HH:mm");
    }

    private static string Limit(string text, int maxChars) =>
        text.Length <= maxChars ? text : text[..(maxChars - 1)] + "…";

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _stoppingRegistration.Dispose();
        _focusTicker.Stop();
        _focusTicker.Elapsed -= OnFocusTickerElapsed;
        _focusTicker.Dispose();
        if (_focus is not null) _focus.SnapshotChanged -= OnFocusSnapshotChanged;
        if (_todos is not null) _todos.Changed -= OnTodosChanged;
        if (_conversation is not null)
        {
            _conversation.PropertyChanged -= OnConversationPropertyChanged;
            _conversation.AssistantReplyCompleted -= OnAssistantReplyCompleted;
        }
        if (_runtime is not null) _runtime.ActiveRoleChanged -= OnActiveRoleChanged;
    }
}
