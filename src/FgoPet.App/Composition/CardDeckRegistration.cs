using System.Collections.Specialized;
using System.IO;
using System.Security.Cryptography;
using System.Text;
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
using FgoPet.Core.Dialogue;
using FgoPet.Core.Focus;
using FgoPet.Core.Portraits;
using FgoPet.Core.Todo;
using FgoPet.Core.Windowing;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Lifecycle;
using FgoPet.Platform.WindowText;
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
                provider.GetService<IChatWindowSelection>(),
                provider.GetService<IChatFileSelection>()))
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
    internal const string CompanionTopicKnockKey = "companion-topic";
    private const string PendingDialogueKnockKey = "pending-dialogue";
    private const int MaxTemporaryCards = 8;
    private const int MaxImageBytes = 8 * 1024 * 1024;
    private static readonly TimeSpan KnockAutoFadeDelay = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ClipboardPromptDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FeedHoverReactionCooldown = TimeSpan.FromSeconds(3);

    private enum FedBindingKind
    {
        File,
        Folder,
        Pack,
        Window,
        Text,
        ImageBytes,
        Knock,
    }

    private sealed record FedCardBinding(
        string CardId,
        string DedupeKey,
        FedBindingKind Kind,
        string? FullPath,
        bool IsImage,
        string DisplayName,
        string? WindowToken,
        string? IconAssetId,
        string? TextContent = null,
        CardDeckKnockRequest? KnockRequest = null,
        byte[]? ImageBytes = null);

    private sealed record TopicSnapshotCache(
        string? LatestReply,
        CardTopicDetail Detail);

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
    private readonly IChatFileSelection? _fileSelection;

    private readonly object _gate = new();
    private readonly List<CardDeckItem> _temporaryCards = [];
    private readonly Dictionary<string, FedCardBinding> _fedBindings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _notifiedDdlTodoIds = new(StringComparer.Ordinal);
    private readonly System.Timers.Timer _focusTicker;
    private CardDeckMode _mode = CardDeckMode.IdlePeek;
    private string _activeCardId = "focus";
    private string _side = "center";
    private double _anchorOffsetX;
    private int _focusMinutes = 25;
    private TopicSnapshotCache? _topicCache;
    private DateTimeOffset _lastDdlCheckUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _knockAutoOpenedAtUtc = DateTimeOffset.MinValue;
    private bool _knockAutoOpenActive;
    private DateTimeOffset _clipboardPromptExpiresAtUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastFeedHoverReactionUtc = DateTimeOffset.MinValue;
    private bool _externalDoNotDisturb;
    private Func<bool>? _externalDndProbe;
    private Func<CardDeckFedImageBytesRequest?>? _clipboardImageReader;
    private Action? _screenCaptureStarter;
    private bool _disposed;
    private string? _pendingDialogueRequestId;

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
        IChatWindowSelection? windowSelection = null,
        IChatFileSelection? fileSelection = null)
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
        _fileSelection = fileSelection;

        _focusTicker = new System.Timers.Timer(1000) { AutoReset = true };
        _focusTicker.Elapsed += OnFocusTickerElapsed;

        if (_focus is not null) _focus.SnapshotChanged += OnFocusSnapshotChanged;
        if (_todos is not null) _todos.Changed += OnTodosChanged;
        if (_conversation is not null)
        {
            _conversation.PropertyChanged += OnConversationPropertyChanged;
            _conversation.AssistantReplyCompleted += OnAssistantReplyCompleted;
            _conversation.Turns.CollectionChanged += OnConversationTurnsChanged;
            RefreshTopicCacheOnCurrentThread();
        }
        if (_runtime is not null) _runtime.ActiveRoleChanged += OnActiveRoleChanged;

        if (stoppingToken.CanBeCanceled)
        {
            _stoppingRegistration = stoppingToken.Register(Dispose);
        }

        UpdateFocusTicker();
        EvaluateDdlKnocks();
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
            _knockAutoOpenActive = false;
            if (!string.IsNullOrWhiteSpace(cardId))
            {
                _activeCardId = cardId;
            }
            snapshot = BuildSnapshotLocked();
        }
        UpdateFocusTicker();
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

        var previewSnippet = string.IsNullOrWhiteSpace(request.PreviewNote)
            ? null
            : Limit(request.PreviewNote.Trim(), 120);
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
            FedDetail: new CardFedDetail(sourceKind, Limit(request.SizeMeta, 28), Limit(badge, 10), previewSnippet));

        var binding = new FedCardBinding(
            cardId,
            "file:" + canonical.ToUpperInvariant(),
            bindingKind,
            canonical,
            request.IsImage,
            request.DisplayName,
            null,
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
        var token = ResolveWindowToken(request, title, app);
        var cardId = "fed-win-" + Guid.NewGuid().ToString("N")[..10];
        var accent = string.IsNullOrWhiteSpace(request.AccentToken) ? "violet" : request.AccentToken;

        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.FedWindow,
            Pill: "窗口",
            Title: Limit(title, 44),
            Subtitle: Limit($"无文字时附上此窗口截图 · {app}", 64),
            PrimaryActionLabel: "读取，无文字时截图",
            PrimaryActive: false,
            CanExpand: true,
            IsTemporary: true,
            VisualShell: new CardVisualShell(request.IconAssetId, accent, PreferBlurTextPane: true),
            FedDetail: new CardFedDetail("window", "桌面窗口", "WIN"));

        var binding = new FedCardBinding(
            cardId,
            token is null ? $"window:{app.ToUpperInvariant()}|{title.ToUpperInvariant()}" : $"window-token:{token}",
            FedBindingKind.Window,
            null,
            false,
            title,
            token,
            request.IconAssetId);

        InsertFedCard(item, binding);
    }

    public void PresentFedText(string text)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text)) return;

        var trimmed = text.Trim();
        if (trimmed.Length > 4000) trimmed = trimmed[..4000];

        Uri? uri = null;
        var isUrl = !trimmed.Any(char.IsWhiteSpace)
            && Uri.TryCreate(trimmed, UriKind.Absolute, out uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

        var firstLine = trimmed.ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim() ?? trimmed;

        string badge;
        string sourceKind;
        string title;
        string subtitle;
        string displayMeta;
        string actionLabel;
        string dedupeKey;

        if (isUrl && uri is not null)
        {
            badge = "URL";
            sourceKind = "url";
            title = Limit(string.IsNullOrWhiteSpace(uri.Host) ? trimmed : uri.Host, 44);
            subtitle = Limit(trimmed, 64);
            displayMeta = uri.Scheme.ToUpperInvariant();
            actionLabel = "发给玛修看";
            dedupeKey = "url:" + trimmed;
        }
        else
        {
            badge = "TEXT";
            sourceKind = "text";
            title = Limit(firstLine, 44);
            subtitle = Limit(trimmed.ReplaceLineEndings(" "), 64);
            displayMeta = $"{trimmed.Length} 字";
            actionLabel = "带入对话";
            dedupeKey = "text:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)))[..16];
        }

        var cardId = "fed-text-" + Guid.NewGuid().ToString("N")[..10];
        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.FedFile,
            Pill: badge,
            Title: title,
            Subtitle: subtitle,
            PrimaryActionLabel: actionLabel,
            PrimaryActive: false,
            CanExpand: true,
            IsTemporary: true,
            VisualShell: new CardVisualShell(null, "cobalt", PreferBlurTextPane: true),
            FedDetail: new CardFedDetail(sourceKind, displayMeta, badge, Limit(firstLine, 120)));

        var binding = new FedCardBinding(
            cardId,
            dedupeKey,
            FedBindingKind.Text,
            null,
            false,
            title,
            null,
            null,
            TextContent: trimmed);

        InsertFedCard(item, binding);
    }

    public void PresentFedImageBytes(CardDeckFedImageBytesRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed
            || request.PngBytes is not { Length: > 0 and <= MaxImageBytes }
            || request.Width <= 0
            || request.Height <= 0)
        {
            return;
        }

        var badge = string.IsNullOrWhiteSpace(request.SourceBadge) ? "SNAP" : Limit(request.SourceBadge.Trim(), 10);
        var accent = string.IsNullOrWhiteSpace(request.AccentToken) ? "emerald" : request.AccentToken.Trim();
        var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? "区域截图" : request.DisplayName.Trim();
        var sizeKb = Math.Max(1, (int)Math.Round(request.PngBytes.Length / 1024.0));
        var meta = $"{request.Width}×{request.Height} · {sizeKb} KB";
        var cardId = "fed-img-" + Guid.NewGuid().ToString("N")[..10];
        var dedupeKey = string.IsNullOrWhiteSpace(request.DedupeKey)
            ? "img-bytes:" + Convert.ToHexString(SHA256.HashData(request.PngBytes))[..16]
            : request.DedupeKey.Trim();

        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.FedFile,
            Pill: badge,
            Title: Limit(displayName, 44),
            Subtitle: Limit($"已接住图片 · {meta}", 64),
            PrimaryActionLabel: "发给玛修看",
            PrimaryActive: false,
            CanExpand: true,
            IsTemporary: true,
            VisualShell: new CardVisualShell(request.IconAssetId, accent, PreferBlurTextPane: true),
            FedDetail: new CardFedDetail("image", meta, badge));

        var binding = new FedCardBinding(
            cardId,
            dedupeKey,
            FedBindingKind.ImageBytes,
            null,
            true,
            displayName,
            null,
            request.IconAssetId,
            ImageBytes: request.PngBytes);

        InsertFedCard(item, binding);
    }

    public void NotifyClipboardImageDetected()
    {
        if (_disposed) return;

        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed) return;
            _clipboardPromptExpiresAtUtc = _time.GetUtcNow().Add(ClipboardPromptDuration);
            snapshot = BuildSnapshotLocked();
        }
        UpdateFocusTicker();
        Changed?.Invoke(snapshot);
    }

    public void RegisterClipboardImageReader(Func<CardDeckFedImageBytesRequest?>? reader)
    {
        lock (_gate)
        {
            _clipboardImageReader = reader;
        }
    }

    public void RegisterScreenCaptureStarter(Action? starter)
    {
        lock (_gate)
        {
            _screenCaptureStarter = starter;
        }
    }

    public void SetExternalDoNotDisturb(bool active)
    {
        lock (_gate)
        {
            _externalDoNotDisturb = active;
        }
    }

    public void RegisterExternalDndProbe(Func<bool>? probe)
    {
        lock (_gate)
        {
            _externalDndProbe = probe;
        }
    }

    public void NotifyFeedHover(bool active)
    {
        if (!active || _disposed) return;

        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_disposed || (now - _lastFeedHoverReactionUtc) < FeedHoverReactionCooldown)
                return;
            _lastFeedHoverReactionUtc = now;
        }

        TriggerReaction(ExpressionSemantic.WantsToTalk);
    }

    public bool EvaluateKnockAutoFade(TimeSpan? timeout = null)
    {
        if (_disposed) return false;

        var now = _time.GetUtcNow();
        var threshold = timeout ?? KnockAutoFadeDelay;
        CardDeckSnapshot? snapshot = null;
        lock (_gate)
        {
            if (!_disposed
                && _knockAutoOpenActive
                && _mode == CardDeckMode.Stack
                && (now - _knockAutoOpenedAtUtc) >= threshold)
            {
                _knockAutoOpenActive = false;
                _mode = CardDeckMode.IdlePeek;
                snapshot = BuildSnapshotLocked();
            }
        }

        if (snapshot is null) return false;
        UpdateFocusTicker();
        Changed?.Invoke(snapshot);
        return true;
    }

    public bool EvaluateClipboardPromptExpiry()
    {
        if (_disposed) return false;

        var now = _time.GetUtcNow();
        CardDeckSnapshot? snapshot = null;
        lock (_gate)
        {
            if (!_disposed
                && _clipboardPromptExpiresAtUtc != DateTimeOffset.MinValue
                && now >= _clipboardPromptExpiresAtUtc)
            {
                _clipboardPromptExpiresAtUtc = DateTimeOffset.MinValue;
                snapshot = BuildSnapshotLocked();
            }
        }

        if (snapshot is null) return false;
        UpdateFocusTicker();
        Changed?.Invoke(snapshot);
        return true;
    }

    private bool IsDoNotDisturb()
    {
        if (_focus?.Current.Status is FocusStatus.Focusing or FocusStatus.Breaking)
            return true;

        Func<bool>? probe;
        lock (_gate)
        {
            if (_externalDoNotDisturb) return true;
            probe = _externalDndProbe;
        }

        try
        {
            return probe?.Invoke() ?? false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void PresentKnock(CardDeckKnockRequest request)
    {
        PresentKnockInternal(request, ExpressionSemantic.WantsToTalk);
    }

    private void PresentKnockInternal(CardDeckKnockRequest request, ExpressionSemantic activeReaction)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed || string.IsNullOrWhiteSpace(request.DedupeKey) || string.IsNullOrWhiteSpace(request.Title)
            || !IsCurrentKnock(request))
            return;

        var openDeck = !request.RespectDoNotDisturb || !IsDoNotDisturb();
        var cardId = "knock-" + Guid.NewGuid().ToString("N")[..10];
        var pill = string.IsNullOrWhiteSpace(request.Pill) ? "提醒" : Limit(request.Pill.Trim(), 10);
        var title = Limit(request.Title.Trim(), 44);
        var subtitle = Limit(request.Subtitle.Trim(), 64);
        var actionLabel = string.IsNullOrWhiteSpace(request.PrimaryActionLabel)
            ? "打开查看"
            : Limit(request.PrimaryActionLabel.Trim(), 16);

        var item = new CardDeckItem(
            Id: cardId,
            IndexLabel: "NEW",
            Kind: CardKind.Knock,
            Pill: pill,
            Title: title,
            Subtitle: subtitle,
            PrimaryActionLabel: actionLabel,
            PrimaryActive: true,
            CanExpand: true,
            IsTemporary: true);

        var binding = new FedCardBinding(
            cardId,
            "knock:" + request.DedupeKey.Trim(),
            FedBindingKind.Knock,
            null,
            false,
            title,
            null,
            null,
            KnockRequest: request);

        InsertFedCard(item, binding, openDeck: openDeck, reaction: openDeck ? activeReaction : null, isKnockAutoOpen: openDeck);
    }

    private string? ResolveWindowToken(CardDeckFedWindowRequest request, string title, string app)
    {
        if (_windowSelection is null) return null;
        if (request.TrustedWindowHandle != 0)
        {
            var exact = _windowSelection.IdentifyWindow(request.TrustedWindowHandle);
            return exact is not null && exact.Matches(title, app) ? exact.Token : null;
        }
        // Older shell versions provide only title and application. Bind only a unique exact match
        // at feed time and never resolve to another window when the user activates the card.
        return _windowSelection.FindUniqueWindow(title, app)?.Token;
    }

    private void InsertFedCard(
        CardDeckItem item,
        FedCardBinding binding,
        bool openDeck = true,
        ExpressionSemantic? reaction = ExpressionSemantic.Happy,
        bool isKnockAutoOpen = false)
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

            if (openDeck)
            {
                var wasIdle = _mode == CardDeckMode.IdlePeek;
                _activeCardId = item.Id;
                _mode = CardDeckMode.Stack;
                if (isKnockAutoOpen && (wasIdle || _knockAutoOpenActive))
                {
                    _knockAutoOpenActive = true;
                    _knockAutoOpenedAtUtc = _time.GetUtcNow();
                }
                else if (!isKnockAutoOpen)
                {
                    _knockAutoOpenActive = false;
                }
            }
            snapshot = BuildSnapshotLocked();
        }

        foreach (var iconId in staleIcons)
        {
            _iconStore?.Remove(iconId);
        }

        UpdateFocusTicker();
        if (reaction is { } semantic) TriggerReaction(semantic);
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

            case CardDeckCommands.FocusStop:
                return await HandleFocusStopAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.TodoToggleComplete:
                return HandleTodoToggleComplete(command.Payload);

            case CardDeckCommands.TodoToggleStep:
                return HandleTodoToggleStep(command.Payload);

            case CardDeckCommands.TodoQuickAdd:
                return HandleTodoQuickAdd(command.Payload);

            case CardDeckCommands.TopicQuickSend:
                return await HandleTopicQuickSendAsync(command.Payload, cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.TopicNewConversation:
                return await HandleTopicNewConversationAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenToggle:
                return await HandleScreenToggleAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenConfigure:
                return await HandleScreenConfigureAsync(command.Payload, cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenListWindows:
                return await HandleScreenListWindowsAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenAllowWindow:
                return await HandleScreenAllowWindowAsync(command.Payload, cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenClearWindows:
                return await HandleScreenClearWindowsAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ScreenStartCapture:
                return await HandleScreenStartCaptureAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ClipboardAccept:
                return await HandleClipboardAcceptAsync(cancellationToken).ConfigureAwait(false);

            case CardDeckCommands.ClipboardDismiss:
                return HandleClipboardDismiss();

            case CardDeckCommands.KnockAction:
                return await HandleKnockActionAsync(command.Payload, cancellationToken).ConfigureAwait(false);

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
                var target = ReadOptionalString(command.Payload, "target") switch
                {
                    CardDeckHostNavigationTargets.SettingsAwareness => CardDeckHostNavigationTargets.SettingsAwareness,
                    CardDeckHostNavigationTargets.SettingsMemory => CardDeckHostNavigationTargets.SettingsMemory,
                    CardDeckHostNavigationTargets.SettingsTopics => CardDeckHostNavigationTargets.SettingsTopics,
                    _ => CardDeckHostNavigationTargets.Settings,
                };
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
            _knockAutoOpenActive = false;
            snapshot = BuildSnapshotLocked();
        }
        UpdateFocusTicker();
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
            _knockAutoOpenActive = false;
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
        cancellationToken.ThrowIfCancellationRequested();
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

        var rawPrompt = ReadOptionalString(payload, "prompt")?.Trim();
        var customPrompt = string.IsNullOrEmpty(rawPrompt) ? null : Limit(rawPrompt, 240);

        string target = CardDeckHostNavigationTargets.Dialogue;
        string? errorCode = null;
        switch (binding.Kind)
        {
            case FedBindingKind.Folder:
                await RunOnUiAsync(() =>
                {
                    if (_workspaceSelection is { CanChoose: true } && binding.FullPath is not null)
                    {
                        _workspaceSelection.Choose(() => binding.FullPath);
                        if (customPrompt is not null && _conversation is not null)
                            _conversation.InputText = customPrompt;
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
                            if (customPrompt is not null && _conversation is not null)
                                _conversation.InputText = customPrompt;
                        }
                    }
                    else if (_fileSelection is not { CanChoose: true } || binding.FullPath is null)
                    {
                        errorCode = "FILE_SELECTION_UNAVAILABLE";
                    }
                    else
                    {
                        var result = await _fileSelection.AttachAsync(binding.FullPath, cancellationToken);
                        if (!result.Success) errorCode = result.ErrorCode ?? "FILE_READ_FAILED";
                        else if (_conversation is not null && (customPrompt is not null || string.IsNullOrWhiteSpace(_conversation.InputText)))
                            _conversation.InputText = customPrompt ?? $"帮我看看这个文件：{binding.DisplayName}";
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.Window:
                await RunOnUiAsync(async () =>
                {
                    if (binding.WindowToken is not { } token)
                    {
                        errorCode = "WINDOW_TARGET_UNAVAILABLE";
                        return;
                    }
                    if (_windowSelection is not { CanChoose: true })
                    {
                        errorCode = "WINDOW_SELECTION_UNAVAILABLE";
                        return;
                    }
                    // This action already discloses and authorizes fallback capture for this card's bound window.
                    var preview = await _windowSelection.PreviewWithVisualFallbackAsync(token,
                        static (_, _) => true, cancellationToken);
                    if (preview is not { CanAttach: true })
                    {
                        errorCode = WindowReadError(preview?.Status);
                        return;
                    }
                    if (!await _windowSelection.AttachPreviewAsync(cancellationToken))
                    {
                        errorCode = "WINDOW_ATTACH_FAILED";
                        return;
                    }

                    if (_conversation is not null && (customPrompt is not null || string.IsNullOrWhiteSpace(_conversation.InputText)))
                    {
                        _conversation.InputText = customPrompt ?? $"帮我看看「{binding.DisplayName}」这个窗口";
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.Text:
                await RunOnUiAsync(() =>
                {
                    if (_conversation is not null && binding.TextContent is not null)
                    {
                        _conversation.InputText = customPrompt is not null
                            ? $"{customPrompt}\n\n{binding.TextContent}"
                            : binding.TextContent;
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.ImageBytes:
                await RunOnUiAsync(async () =>
                {
                    if (_imageSelection is not { CanChoose: true } || binding.ImageBytes is not { Length: > 0 } pngBytes)
                    {
                        errorCode = "IMAGE_ROUTE_UNSUPPORTED";
                        return;
                    }
                    var imported = await _imageSelection.ImportAsync(pngBytes, "image/png", cancellationToken).ConfigureAwait(false);
                    if (!imported)
                    {
                        errorCode = "IMAGE_IMPORT_FAILED";
                        return;
                    }
                    if (_conversation is not null && (customPrompt is not null || string.IsNullOrWhiteSpace(_conversation.InputText)))
                    {
                        _conversation.InputText = customPrompt ?? $"帮我看看这张图：{binding.DisplayName}";
                    }
                }, cancellationToken).ConfigureAwait(false);
                break;

            case FedBindingKind.Knock:
                return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");
        }

        if (errorCode is not null) return new CardDeckCommandResult(false, ErrorCode: errorCode);
        await RunOnUiAsync(() =>
        {
            if (_disposed || _stoppingToken.IsCancellationRequested) return;
            SetMode(CardDeckMode.IdlePeek);
            HostNavigationRequested?.Invoke(target);
        }, CancellationToken.None).ConfigureAwait(false);
        return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
    }

    private async ValueTask<CardDeckCommandResult> HandleKnockActionAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cardId = ReadOptionalString(payload, "cardId");
        if (string.IsNullOrWhiteSpace(cardId))
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        FedCardBinding? binding;
        lock (_gate)
        {
            _fedBindings.TryGetValue(cardId, out binding);
            if (binding is { Kind: FedBindingKind.Knock })
            {
                _temporaryCards.RemoveAll(c => string.Equals(c.Id, cardId, StringComparison.Ordinal));
                _fedBindings.Remove(cardId);
                if (_mode == CardDeckMode.Expanded && string.Equals(_activeCardId, cardId, StringComparison.Ordinal))
                {
                    _mode = CardDeckMode.Stack;
                }
            }
        }

        if (binding is not { Kind: FedBindingKind.Knock, KnockRequest: { } knock })
            return new CardDeckCommandResult(false, ErrorCode: "DECK_CARD_NOT_FOUND");
        if (!IsCurrentKnock(knock))
        {
            PublishCurrentSnapshot();
            return new CardDeckCommandResult(false, ErrorCode: "DECK_CARD_NOT_FOUND");
        }

        if (!string.IsNullOrWhiteSpace(knock.TodoId) && _todos is not null)
        {
            var todo = _todos.Get(knock.TodoId);
            if (todo is null)
            {
                var removedSnap = ReadSnapshot();
                Changed?.Invoke(removedSnap);
                return new CardDeckCommandResult(true, new { snapshot = removedSnap });
            }

            if (!todo.Steps.Any(s => !s.IsCompleted))
            {
                _todos.Complete(todo);
                TriggerHappyReaction();
                var completedSnap = ReadSnapshot();
                Changed?.Invoke(completedSnap);
                return new CardDeckCommandResult(true, new { snapshot = completedSnap });
            }
        }

        var target = string.IsNullOrWhiteSpace(knock.TargetNavigation)
            ? CardDeckHostNavigationTargets.Dialogue
            : knock.TargetNavigation;

        var navigated = false;
        await RunOnUiAsync(() =>
        {
            if (_disposed || _stoppingToken.IsCancellationRequested || !IsCurrentKnock(knock)
                || knock.DedupeKey.StartsWith(PendingDialogueKnockKey + ":", StringComparison.Ordinal)
                    && knock.DedupeKey != PendingDialogueKnockKey + ":" + _conversation?.ReadPendingAttention()?.RequestId)
                return;
            if (!string.IsNullOrWhiteSpace(knock.SuggestedPrompt) && _conversation is not null
                && (knock.DedupeKey != CompanionTopicKnockKey || string.IsNullOrWhiteSpace(_conversation.InputText)))
            {
                _conversation.InputText = knock.SuggestedPrompt;
            }
            SetMode(CardDeckMode.IdlePeek);
            HostNavigationRequested?.Invoke(target);
            navigated = true;
        }, CancellationToken.None).ConfigureAwait(false);

        if (navigated) return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
        PublishCurrentSnapshot();
        return new CardDeckCommandResult(false, ErrorCode: "DECK_CARD_NOT_FOUND");
    }

    private static string WindowReadError(WindowTextReadStatus? status) => status switch
    {
        WindowTextReadStatus.PermissionDenied => "WINDOW_PERMISSION_DENIED",
        WindowTextReadStatus.CaptureFailed => "WINDOW_CAPTURE_FAILED",
        WindowTextReadStatus.VisualUnavailable => "WINDOW_VISUAL_ROUTE_UNSUPPORTED",
        WindowTextReadStatus.NoReadableText => "WINDOW_NO_READABLE_TEXT",
        WindowTextReadStatus.TimedOut => "WINDOW_READ_TIMEOUT",
        WindowTextReadStatus.Busy => "WINDOW_READ_BUSY",
        WindowTextReadStatus.Unavailable => "WINDOW_TARGET_UNAVAILABLE",
        _ => "WINDOW_SELECTION_STALE",
    };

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
        if (!payload.TryGetProperty("minutes", out var minutesEl) || minutesEl.ValueKind != JsonValueKind.Number
            || !minutesEl.TryGetInt32(out var minutes)
            || minutes is < FocusPreset.MinimumFocusMinutes or > FocusPreset.MaximumFocusMinutes)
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

    private async ValueTask<CardDeckCommandResult> HandleFocusStopAsync(CancellationToken cancellationToken)
    {
        if (_focus is null) return new CardDeckCommandResult(false, ErrorCode: "FOCUS_UNAVAILABLE");

        await InvokeFocusAsync(() =>
        {
            if (_focus.Current.Status != FocusStatus.Idle)
            {
                _focus.Stop();
            }
            return true;
        }, cancellationToken).ConfigureAwait(false);

        UpdateFocusTicker();
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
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

    private CardDeckCommandResult HandleTodoToggleStep(JsonElement payload)
    {
        if (_todos is null) return new CardDeckCommandResult(false, ErrorCode: "TODO_UNAVAILABLE");
        var todoId = ReadOptionalString(payload, "todoId");
        var stepId = ReadOptionalString(payload, "stepId");
        if (string.IsNullOrWhiteSpace(todoId) || todoId.Length > 128
            || string.IsNullOrWhiteSpace(stepId) || stepId.Length > 128)
        {
            return new CardDeckCommandResult(false, ErrorCode: "TODO_ID_INVALID");
        }

        var item = _todos.Get(todoId);
        if (item is null)
            return new CardDeckCommandResult(false, ErrorCode: "TODO_NOT_FOUND");

        var ordered = item.Steps.OrderBy(s => s.Order).ToArray();
        var idx = Array.FindIndex(ordered, s => string.Equals(s.Id, stepId, StringComparison.Ordinal));
        if (idx < 0)
            return new CardDeckCommandResult(false, ErrorCode: "TODO_STEP_NOT_FOUND");

        var targetStep = ordered[idx];
        var nextCompleted = !targetStep.IsCompleted;
        ordered[idx] = new TodoStep(targetStep.Id, targetStep.Title, targetStep.Order, nextCompleted);
        try
        {
            _todos.UpdateSteps(item, ordered);
        }
        catch (InvalidOperationException)
        {
            return new CardDeckCommandResult(false, ErrorCode: "TODO_CONFLICT");
        }

        if (nextCompleted) TriggerHappyReaction();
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

        var priority = ReadOptionalString(payload, "priority")?.ToLowerInvariant() switch
        {
            "high" => TodoPriority.High,
            "low" => TodoPriority.Low,
            _ => TodoPriority.Normal,
        };
        DateTimeOffset? dueAt = null;
        if (ReadOptionalBool(payload, "dueToday") == true)
        {
            var nowLocal = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), TimeZoneInfo.Local);
            var endOfDayLocal = new DateTimeOffset(nowLocal.Year, nowLocal.Month, nowLocal.Day, 23, 59, 0, nowLocal.Offset);
            dueAt = (endOfDayLocal > nowLocal ? endOfDayLocal : nowLocal.AddHours(1)).ToUniversalTime();
        }

        _todos.Create(rawTitle, description: null, priority, dueAt);
        TriggerHappyReaction();
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleTopicQuickSendAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = ReadOptionalString(payload, "text")?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 500)
            return new CardDeckCommandResult(false, ErrorCode: "TOPIC_TEXT_INVALID");

        if (_conversation is null || _conversation.IsConfigurationRequired)
            return new CardDeckCommandResult(false, ErrorCode: "TOPIC_MODEL_OFFLINE");

        string? errorCode = null;
        await RunOnUiAsync(() =>
        {
            if (_disposed || _stoppingToken.IsCancellationRequested)
            {
                errorCode = "DECK_DISPOSED";
                return;
            }
            if (_conversation.IsStreaming || _conversation.HasPendingRun)
            {
                errorCode = "TOPIC_BUSY";
                return;
            }
            if (string.IsNullOrWhiteSpace(_conversation.ActiveServantId))
            {
                errorCode = "TOPIC_SEND_UNAVAILABLE";
                return;
            }
            _conversation.InputText = text;
            if (!_conversation.CanSend)
            {
                errorCode = "TOPIC_SEND_UNAVAILABLE";
                return;
            }
            _ = _conversation.SendCommand.ExecuteAsync(null);
            RefreshTopicCacheOnCurrentThread();
        }, cancellationToken).ConfigureAwait(false);

        if (errorCode is not null)
            return new CardDeckCommandResult(false, ErrorCode: errorCode);

        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleTopicNewConversationAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_conversation is null) return new CardDeckCommandResult(false, ErrorCode: "TOPIC_SEND_UNAVAILABLE");

        string? errorCode = null;
        await RunOnUiAsync(() =>
        {
            if (_disposed || _stoppingToken.IsCancellationRequested)
                errorCode = "DECK_DISPOSED";
            else if (_conversation.IsStreaming || _conversation.HasPendingRun)
                errorCode = "TOPIC_BUSY";
            else if (string.IsNullOrWhiteSpace(_conversation.ActiveServantId)
                     || !_conversation.NewConversationCommand.CanExecute(null))
                errorCode = "TOPIC_SEND_UNAVAILABLE";
            else
            {
                _conversation.NewConversationCommand.Execute(null);
                RefreshTopicCacheOnCurrentThread();
            }
        }, cancellationToken).ConfigureAwait(false);

        if (errorCode is not null) return new CardDeckCommandResult(false, ErrorCode: errorCode);
        var snapshot = ReadSnapshot();
        Changed?.Invoke(snapshot);
        return new CardDeckCommandResult(true, new { snapshot });
    }

    private ValueTask<CardDeckCommandResult> HandleScreenToggleAsync(CancellationToken cancellationToken) =>
        ConfigureAwarenessAsync(opts => opts with { ApplicationsEnabled = !opts.ApplicationsEnabled }, cancellationToken);

    private ValueTask<CardDeckCommandResult> HandleScreenConfigureAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var apps = ReadOptionalBool(payload, "applicationsEnabled");
        var activity = ReadOptionalBool(payload, "activityContextEnabled");
        var background = ReadOptionalBool(payload, "backgroundEnabled");
        if (apps is null && activity is null && background is null)
            return ValueTask.FromResult(new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID"));

        return ConfigureAwarenessAsync(opts => opts with
        {
            ApplicationsEnabled = apps ?? opts.ApplicationsEnabled,
            ActivityContextEnabled = activity ?? opts.ActivityContextEnabled,
            BackgroundEnabled = background ?? opts.BackgroundEnabled,
        }, cancellationToken);
    }

    private async ValueTask<CardDeckCommandResult> ConfigureAwarenessAsync(
        Func<CompanionAwarenessOptions, CompanionAwarenessOptions> transform,
        CancellationToken cancellationToken)
    {
        if (!TryGetApprovedAwareness(out var status, out var failure))
            return failure!;

        var nextOptions = transform(status.Options);
        await _awareness!.ConfigureAsync(status.ContextToken, status.Revision, nextOptions, cancellationToken).ConfigureAwait(false);
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleScreenListWindowsAsync(CancellationToken cancellationToken)
    {
        if (!TryGetApprovedAwareness(out var status, out var failure))
            return failure!;

        var raw = await _awareness!.ListWindowsAsync(status.ContextToken, cancellationToken).ConfigureAwait(false);
        var windows = raw
            .Select(w => new CardScreenWindowEntry(w.Token, Limit(w.Title, 44), Limit(w.Application, 24)))
            .ToArray();
        return new CardDeckCommandResult(true, new { windows });
    }

    private async ValueTask<CardDeckCommandResult> HandleScreenAllowWindowAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var token = ReadOptionalString(payload, "token");
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
            return new CardDeckCommandResult(false, ErrorCode: "DECK_COMMAND_INVALID");

        if (!TryGetApprovedAwareness(out var status, out var failure))
            return failure!;

        try
        {
            await _awareness!.AllowWindowAsync(status.ContextToken, status.Revision, token, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            return new CardDeckCommandResult(false, ErrorCode: "SCREEN_WINDOW_STALE");
        }

        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleScreenClearWindowsAsync(CancellationToken cancellationToken)
    {
        if (!TryGetApprovedAwareness(out var status, out var failure))
            return failure!;

        await _awareness!.ClearWindowsAsync(status.ContextToken, status.Revision, cancellationToken).ConfigureAwait(false);
        var snap = ReadSnapshot();
        Changed?.Invoke(snap);
        return new CardDeckCommandResult(true, new { snapshot = snap });
    }

    private async ValueTask<CardDeckCommandResult> HandleScreenStartCaptureAsync(CancellationToken cancellationToken)
    {
        Action? starter;
        lock (_gate)
        {
            starter = _screenCaptureStarter;
        }
        if (starter is null)
        {
            return new CardDeckCommandResult(false, ErrorCode: "SCREEN_CAPTURE_UNAVAILABLE");
        }

        SetMode(CardDeckMode.IdlePeek);
        await RunOnUiAsync(starter, cancellationToken).ConfigureAwait(false);
        return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
    }

    private async ValueTask<CardDeckCommandResult> HandleClipboardAcceptAsync(CancellationToken cancellationToken)
    {
        Func<CardDeckFedImageBytesRequest?>? reader;
        lock (_gate)
        {
            _clipboardPromptExpiresAtUtc = DateTimeOffset.MinValue;
            reader = _clipboardImageReader;
        }

        UpdateFocusTicker();
        if (reader is null)
        {
            PublishCurrentSnapshot();
            return new CardDeckCommandResult(false, ErrorCode: "CLIPBOARD_IMAGE_UNAVAILABLE");
        }

        CardDeckFedImageBytesRequest? extracted = null;
        await RunOnUiAsync(() =>
        {
            extracted = reader();
        }, cancellationToken).ConfigureAwait(false);

        if (extracted is null)
        {
            PublishCurrentSnapshot();
            return new CardDeckCommandResult(false, ErrorCode: "CLIPBOARD_IMAGE_UNAVAILABLE");
        }

        PresentFedImageBytes(extracted);
        return new CardDeckCommandResult(true, new { snapshot = ReadSnapshot() });
    }

    private CardDeckCommandResult HandleClipboardDismiss()
    {
        CardDeckSnapshot snapshot;
        lock (_gate)
        {
            _clipboardPromptExpiresAtUtc = DateTimeOffset.MinValue;
            snapshot = BuildSnapshotLocked();
        }
        UpdateFocusTicker();
        Changed?.Invoke(snapshot);
        return new CardDeckCommandResult(true, new { snapshot });
    }

    private bool TryGetApprovedAwareness(out CompanionAwarenessStatus status, out CardDeckCommandResult? failure)
    {
        if (_awareness is null)
        {
            status = null!;
            failure = new CardDeckCommandResult(false, ErrorCode: "SCREEN_UNAVAILABLE");
            return false;
        }

        status = _awareness.GetStatus();
        if (!status.Available || !status.ModelApprovalCurrent)
        {
            HostNavigationRequested?.Invoke(CardDeckHostNavigationTargets.SettingsAwareness);
            failure = new CardDeckCommandResult(false, ErrorCode: "SCREEN_APPROVAL_REQUIRED");
            return false;
        }

        failure = null;
        return true;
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
        PruneStaleKnocksLocked();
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
        var hasClipboardPrompt = _clipboardPromptExpiresAtUtc != DateTimeOffset.MinValue
            && _time.GetUtcNow() < _clipboardPromptExpiresAtUtc;

        return new CardDeckSnapshot(
            _mode,
            activeId,
            cards,
            _temporaryCards.Count,
            screenActive,
            screenLabel,
            isOfflineModel,
            _side,
            _anchorOffsetX,
            hasClipboardPrompt);
    }

    private CardDeckItem BuildFocusCardLocked()
    {
        var session = _focus?.Current ?? FocusSession.Idle;
        var isRunning = session.Status is FocusStatus.Focusing or FocusStatus.Breaking;
        var isPaused = session.Status is FocusStatus.PausedFocus or FocusStatus.PausedBreak;
        var canStop = session.IsCurrent && (isRunning || isPaused);
        var isBreak = session.Phase == FocusPhase.Break || session.Status is FocusStatus.Breaking or FocusStatus.PausedBreak;
        var totalSeconds = session.IsCurrent
            ? Math.Max(1, isBreak ? session.BreakSeconds : session.FocusSeconds)
            : Math.Max(60, _focusMinutes * 60);
        var remaining = session.IsCurrent ? session.RemainingSeconds : _focusMinutes * 60;
        var phaseLabel = isBreak ? "休息阶段" : "专注阶段";
        var currentCycle = session.IsCurrent ? Math.Max(1, session.CurrentCycle) : 1;
        var totalCycles = session.IsCurrent ? Math.Max(1, session.TotalCycles) : 1;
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
            : isPaused ? "继续" : "开始专注";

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
            FocusDetail: new CardFocusDetail(
                statusText,
                remaining,
                _focusMinutes,
                isRunning,
                canStart,
                isPaused,
                canStop,
                totalSeconds,
                phaseLabel,
                currentCycle,
                totalCycles));
    }

    private CardDeckItem BuildTodoCard()
    {
        var nowLocal = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), TimeZoneInfo.Local);
        var active = (TryListActiveTodos(out var activeTodos) ? activeTodos : [])
            .OrderBy(t => t.DueAt ?? DateTimeOffset.MaxValue)
            .ThenByDescending(t => t.Priority)
            .ThenByDescending(t => t.UpdatedAt)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToArray();

        CardTodoEntry ToEntry(TodoItem t)
        {
            var priority = t.Priority switch
            {
                TodoPriority.High => "high",
                TodoPriority.Low => "low",
                _ => "normal",
            };
            DateTimeOffset? due = t.DueAt is { } value ? TimeZoneInfo.ConvertTime(value, TimeZoneInfo.Local) : null;
            var steps = t.Steps
                .OrderBy(s => s.Order)
                .Select(s => new CardTodoStepEntry(s.Id, Limit(s.Title, 48), s.IsCompleted))
                .ToArray();
            return new CardTodoEntry(
                t.Id,
                Limit(t.Title, 48),
                FormatDueMeta(t.DueAt, nowLocal),
                t.Steps.Any(s => !s.IsCompleted),
                priority,
                due < nowLocal,
                steps,
                due?.Date == nowLocal.Date);
        }

        var topEntries = active.Take(5).Select(ToEntry).ToArray();
        IReadOnlyList<CardTodoEntry>? completedToday = null;
        if (_todos is not null && _mode == CardDeckMode.Expanded && _activeCardId == "todo")
        {
            try
            {
                completedToday = _todos.ListHistoryOn(DateOnly.FromDateTime(nowLocal.Date))
                    .Take(3)
                    .Select(t => new CardTodoEntry(t.Id, Limit(t.Title, 48), "已完成", false))
                    .ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Keep active tasks available if the completed list cannot be read.
            }
        }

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
            TodoDetail: new CardTodoDetail(active.Length, topEntries, completedToday));
    }

    private CardDeckItem BuildTopicCard()
    {
        var isOffline = _conversation?.IsConfigurationRequired ?? true;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        var cached = dispatcher is null || dispatcher.CheckAccess()
            ? RefreshTopicCacheOnCurrentThread()
            : _topicCache;

        var latestReply = cached?.LatestReply;
        var detail = cached?.Detail ?? new CardTopicDetail(
            CanQuickSend: false,
            IsStreaming: false,
            ModelLabel: "未配置模型",
            StatusText: null,
            RecentTurns: []);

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
            IsTemporary: false,
            TopicDetail: detail);
    }

    private TopicSnapshotCache RefreshTopicCacheOnCurrentThread()
    {
        if (_conversation is null)
        {
            var empty = new TopicSnapshotCache(
                null,
                new CardTopicDetail(false, false, "未配置模型", null, []));
            _topicCache = empty;
            return empty;
        }

        var isOffline = _conversation.IsConfigurationRequired;
        var isStreaming = _conversation.IsStreaming || _conversation.HasPendingRun;
        var canStartNew = !isStreaming && !string.IsNullOrWhiteSpace(_conversation.ActiveServantId);
        var canQuickSend = !isOffline
            && canStartNew;
        var modelLabel = string.IsNullOrWhiteSpace(_conversation.ModelStatusText)
            ? (isOffline ? "未配置模型" : "已连接")
            : Limit(_conversation.ModelStatusText.Trim(), 32);
        var statusText = _conversation.IsThinking
            ? "思考中…"
            : isStreaming
                ? "回复生成中…"
                : !string.IsNullOrWhiteSpace(_conversation.ErrorText)
                    ? Limit(_conversation.ErrorText.Trim(), 64)
                    : null;

        var visibleTurns = _conversation.Turns
            .Where(t => t.Role is ChatMessageRole.User or ChatMessageRole.Assistant && t.HasVisibleText)
            .ToArray();
        var latestReply = visibleTurns.LastOrDefault(t => t.IsAssistant)?.Text;
        var recent = visibleTurns
            .TakeLast(3)
            .Select(t => new CardTopicTurn(
                t.MessageId,
                t.Role == ChatMessageRole.User ? "user" : "assistant",
                Limit(t.Text.ReplaceLineEndings(" ").Trim(), 120)))
            .ToArray();

        var cache = new TopicSnapshotCache(
            latestReply,
            new CardTopicDetail(canQuickSend, isStreaming, modelLabel, statusText, recent, canStartNew));
        _topicCache = cache;
        return cache;
    }

    private CardDeckItem BuildScreenCard()
    {
        var status = _awareness?.GetStatus();
        var available = status?.Available ?? false;
        var approved = status?.ModelApprovalCurrent ?? false;
        var enabled = available && approved && (status?.Options.ApplicationsEnabled ?? false);
        var activityEnabled = status?.Options.ActivityContextEnabled ?? true;
        var backgroundEnabled = available && approved && (status?.Options.BackgroundEnabled ?? false);
        var requestsUsed = Math.Max(0, status?.RequestsUsed ?? 0);
        var dailyLimit = Math.Max(1, status?.Options.DailyRequestLimit ?? 6);
        var modelRecipient = status?.ModelRecipient ?? string.Empty;
        var allowedWindows = (status?.Windows ?? [])
            .Select(w => new CardScreenWindowEntry(w.Token, Limit(w.Title, 44), Limit(w.Application, 24)))
            .ToArray();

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
            ScreenDetail: new CardScreenDetail(
                available,
                enabled,
                approved,
                summary,
                activityEnabled,
                backgroundEnabled,
                requestsUsed,
                dailyLimit,
                Limit(modelRecipient, 64),
                allowedWindows));
    }

    private void TriggerHappyReaction() => TriggerReaction(ExpressionSemantic.Happy);

    private void TriggerReaction(ExpressionSemantic semantic)
    {
        if (_runtime?.ActiveRole is { } role)
        {
            _presentation?.Apply(role, semantic);
        }
    }

    private bool TryListActiveTodos(out IReadOnlyList<TodoItem> items)
    {
        if (_todos is null)
        {
            items = [];
            return false;
        }

        try
        {
            items = _todos.ListActive();
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            items = [];
            return false;
        }
    }

    private void EvaluateDdlKnocks()
    {
        if (_disposed || _todos is null) return;

        var now = _time.GetUtcNow();
        if (!TryListActiveTodos(out var active)) return;
        var activeIds = active.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var cutoff = now.AddMinutes(30);
        var dueTodos = new List<TodoItem>();
        var staleRemoved = false;

        lock (_gate)
        {
            if (_disposed) return;
            _lastDdlCheckUtc = now;

            for (var i = _temporaryCards.Count - 1; i >= 0; i--)
            {
                var item = _temporaryCards[i];
                if (_fedBindings.TryGetValue(item.Id, out var binding)
                    && binding.Kind == FedBindingKind.Knock
                    && binding.KnockRequest?.TodoId is { } tid
                    && !activeIds.Contains(tid))
                {
                    _temporaryCards.RemoveAt(i);
                    _fedBindings.Remove(item.Id);
                    _notifiedDdlTodoIds.Remove(tid);
                    staleRemoved = true;
                }
            }

            foreach (var todo in active)
            {
                if (todo.DueAt is { } due && due <= cutoff && _notifiedDdlTodoIds.Add(todo.Id))
                {
                    dueTodos.Add(todo);
                }
            }
        }

        if (staleRemoved)
        {
            PublishCurrentSnapshot();
        }

        foreach (var todo in dueTodos)
        {
            var isOverdue = todo.DueAt!.Value < now;
            var canCompleteInline = !todo.Steps.Any(s => !s.IsCompleted);
            PresentKnockInternal(
                new CardDeckKnockRequest(
                    DedupeKey: $"knock-ddl:{todo.Id}",
                    Pill: isOverdue ? "已逾期" : "DDL 临近",
                    Title: Limit(todo.Title, 44),
                    Subtitle: isOverdue ? "该待办已逾期，点击直接处理" : "距离截止不足 30 分钟，点击直接处理",
                    PrimaryActionLabel: canCompleteInline ? "标为完成" : "处理步骤",
                    TargetNavigation: CardDeckHostNavigationTargets.TodoWorkspace,
                    TodoId: todo.Id,
                    RespectDoNotDisturb: true),
                ExpressionSemantic.Concerned);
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
        bool hasTimedState;
        lock (_gate)
        {
            hasTimedState = _knockAutoOpenActive
                || _fedBindings.Values.Any(binding => binding.KnockRequest?.ExpiresAtUtc is not null)
                || (_clipboardPromptExpiresAtUtc != DateTimeOffset.MinValue && _time.GetUtcNow() < _clipboardPromptExpiresAtUtc);
        }
        if ((running || hasTimedState) && !_disposed) _focusTicker.Start();
        else _focusTicker.Stop();
    }

    private void OnFocusTickerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (_disposed || _stoppingToken.IsCancellationRequested)
        {
            _focusTicker.Stop();
            return;
        }
        EvaluateKnockAutoFade();
        EvaluateClipboardPromptExpiry();
        bool pruned;
        lock (_gate) pruned = PruneStaleKnocksLocked();
        if (pruned)
        {
            PublishCurrentSnapshot();
        }
        UpdateFocusTicker();
        if ((_time.GetUtcNow() - _lastDdlCheckUtc) >= TimeSpan.FromSeconds(30))
        {
            EvaluateDdlKnocks();
        }
        var status = _focus?.Current.Status ?? FocusStatus.Idle;
        if (status is FocusStatus.Focusing or FocusStatus.Breaking)
        {
            PublishCurrentSnapshot();
        }
    }

    private void OnFocusSnapshotChanged(object? sender, EventArgs e)
    {
        UpdateFocusTicker();
        PublishCurrentSnapshot();
    }

    private void OnTodosChanged()
    {
        EvaluateDdlKnocks();
        PublishCurrentSnapshot();
    }

    private void OnConversationPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ConversationViewModel.HasPendingRun) or nameof(ConversationViewModel.CurrentConversationId))
        {
            UpdatePendingDialogueKnock();
            if (e.PropertyName == nameof(ConversationViewModel.CurrentConversationId)) PublishCurrentSnapshot();
            return;
        }

        if (e.PropertyName == nameof(ConversationViewModel.HasStagedMemoryCandidate)
            && _conversation is { HasStagedMemoryCandidate: true })
        {
            PresentKnock(new CardDeckKnockRequest(
                DedupeKey: "knock-memory-candidate",
                Pill: "新记忆",
                Title: "玛修记下了新的陪伴片段",
                Subtitle: "点击前往对话审阅待确认记忆",
                PrimaryActionLabel: "前往审阅",
                TargetNavigation: CardDeckHostNavigationTargets.Dialogue,
                RespectDoNotDisturb: true));
            return;
        }

        if (e.PropertyName is nameof(ConversationViewModel.IsConfigurationRequired)
            or nameof(ConversationViewModel.IsConversationEmpty)
            or nameof(ConversationViewModel.IsStreaming)
            or nameof(ConversationViewModel.HasPendingRun)
            or nameof(ConversationViewModel.IsThinking)
            or nameof(ConversationViewModel.ModelStatusText)
            or nameof(ConversationViewModel.ActiveServantId)
            or nameof(ConversationViewModel.ErrorText))
        {
            RefreshTopicCacheOnCurrentThread();
            PublishCurrentSnapshot();
        }
    }

    private bool IsCurrentKnock(CardDeckKnockRequest request) =>
        (request.ExpiresAtUtc is null || request.ExpiresAtUtc > _time.GetUtcNow())
        && (request.TargetConversationId is null || request.TargetConversationId == _conversation?.CurrentConversationId)
        && (request.DedupeKey != CompanionTopicKnockKey || _awareness?.GetStatus() is
            { ModelApprovalCurrent: true, Options.BackgroundEnabled: true });

    private bool PruneStaleKnocksLocked()
    {
        var stale = _fedBindings.Values.Where(binding => binding.KnockRequest is { } request && !IsCurrentKnock(request))
            .Select(binding => binding.CardId).ToArray();
        foreach (var id in stale)
        {
            _fedBindings.Remove(id);
            _temporaryCards.RemoveAll(card => card.Id == id);
            if (_mode == CardDeckMode.Expanded && _activeCardId == id) _mode = CardDeckMode.Stack;
        }
        return stale.Length > 0;
    }

    private void UpdatePendingDialogueKnock()
    {
        var pending = _conversation?.ReadPendingAttention();
        lock (_gate)
        {
            if (_disposed || pending?.RequestId == _pendingDialogueRequestId) return;
            _pendingDialogueRequestId = pending?.RequestId;
            var previous = _fedBindings.Values.FirstOrDefault(binding =>
                binding.KnockRequest?.DedupeKey.StartsWith(PendingDialogueKnockKey + ":", StringComparison.Ordinal) == true);
            if (previous is not null)
            {
                _fedBindings.Remove(previous.CardId);
                _temporaryCards.RemoveAll(card => card.Id == previous.CardId);
                if (_mode == CardDeckMode.Expanded && _activeCardId == previous.CardId) _mode = CardDeckMode.Stack;
            }
        }
        if (pending is not { } request)
        {
            UpdateFocusTicker();
            PublishCurrentSnapshot();
            return;
        }
        var (pill, title, subtitle) = request.ToolName switch
        {
            "todo.create" => ("待确认", "要创建这项待办吗？", "请到对话查看草稿并决定是否创建。"),
            "reminder.create" => ("待确认", "要创建这条提醒吗？", "请到对话查看草稿并决定是否创建。"),
            _ => ("待回答", "有个细节想问你", "请到对话回答后继续。")
        };
        PresentKnock(new(PendingDialogueKnockKey + ":" + request.RequestId, pill, title, subtitle, "打开对话")
        {
            ExpiresAtUtc = request.ExpiresAtUtc,
            TargetConversationId = _conversation?.CurrentConversationId
        });
    }

    private void OnConversationTurnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshTopicCacheOnCurrentThread();
        PublishCurrentSnapshot();
    }

    private void OnAssistantReplyCompleted(ConversationTurnViewModel _)
    {
        RefreshTopicCacheOnCurrentThread();
        PublishCurrentSnapshot();
    }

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

    private static bool? ReadOptionalBool(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object
        && payload.TryGetProperty(name, out var prop)
        && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? prop.GetBoolean()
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
            _conversation.Turns.CollectionChanged -= OnConversationTurnsChanged;
        }
        if (_runtime is not null) _runtime.ActiveRoleChanged -= OnActiveRoleChanged;
    }
}
