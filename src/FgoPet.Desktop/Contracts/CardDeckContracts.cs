using System.Text.Json;
namespace FgoPet.App.CardDeck;

public enum CardDeckMode
{
    IdlePeek,
    Stack,
    Expanded,
}

public enum CardKind
{
    Focus,
    Todo,
    Topic,
    Screen,
    Knock,
    FedFile,
    FedWindow,
}

/// <summary>Reserved visual shell metadata for Phase 2 icon-shell frosted cards.</summary>
public sealed record CardVisualShell(
    string? IconAssetId,
    string AccentToken,
    bool PreferBlurTextPane);

public sealed record CardFocusDetail(
    string Status,
    int RemainingSeconds,
    int FocusMinutes,
    bool IsRunning,
    bool CanStart,
    bool IsPaused = false,
    bool CanStop = false,
    int TotalSeconds = 1500,
    string PhaseLabel = "专注阶段",
    int CurrentCycle = 1,
    int TotalCycles = 1);

public sealed record CardTodoStepEntry(
    string Id,
    string Title,
    bool IsCompleted);

public sealed record CardTodoEntry(
    string Id,
    string Title,
    string Meta,
    bool HasIncompleteSteps,
    string Priority = "normal",
    bool IsOverdue = false,
    IReadOnlyList<CardTodoStepEntry>? Steps = null,
    bool IsDueToday = false);

public sealed record CardTodoDetail(
    int ActiveCount,
    IReadOnlyList<CardTodoEntry> TopItems,
    IReadOnlyList<CardTodoEntry>? CompletedToday = null);

public sealed record CardTopicTurn(
    string Id,
    string Role,
    string Text);

public sealed record CardTopicDetail(
    bool CanQuickSend,
    bool IsStreaming,
    string ModelLabel,
    string? StatusText,
    IReadOnlyList<CardTopicTurn> RecentTurns,
    bool CanStartNew = false);

public sealed record CardScreenWindowEntry(
    string Token,
    string Title,
    string Application);

public sealed record CardScreenDetail(
    bool Available,
    bool ApplicationsEnabled,
    bool ModelApprovalCurrent,
    string Summary,
    bool ActivityContextEnabled = true,
    bool BackgroundEnabled = false,
    int RequestsUsed = 0,
    int DailyRequestLimit = 6,
    string ModelRecipient = "",
    IReadOnlyList<CardScreenWindowEntry>? AllowedWindows = null);

public sealed record CardFedDetail(
    string SourceKind,
    string DisplayMeta,
    string? SecondaryLabel = null,
    string? PreviewSnippet = null);

public sealed record CardDeckFedFileRequest(
    string FullPath,
    bool IsDirectory,
    string DisplayName,
    string ExtensionBadge,
    string SizeMeta,
    string? PreviewNote,
    string AccentToken,
    string? IconAssetId,
    bool IsImage = false);

public sealed record CardDeckFedWindowRequest(
    string WindowTitle,
    string ApplicationName,
    string AccentToken,
    string? IconAssetId)
{
    /// <summary>Native observer only. A supplied handle must resolve to this window or the action fails.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public nint TrustedWindowHandle { get; init; }
}

public sealed record CardDeckFedImageBytesRequest(
    string DisplayName,
    byte[] PngBytes,
    int Width,
    int Height,
    string? IconAssetId = null,
    string AccentToken = "emerald",
    string SourceBadge = "SNAP",
    string? DedupeKey = null);

public sealed record CardDeckKnockRequest(
    string DedupeKey,
    string Pill,
    string Title,
    string Subtitle,
    string PrimaryActionLabel = "打开查看",
    string TargetNavigation = CardDeckHostNavigationTargets.Dialogue,
    string? SuggestedPrompt = null,
    string? TodoId = null,
    bool RespectDoNotDisturb = true)
{
    public DateTimeOffset? ExpiresAtUtc { get; init; }
    public string? TargetConversationId { get; init; }
}

public sealed record CardDeckItem(
    string Id,
    string IndexLabel,
    CardKind Kind,
    string Pill,
    string Title,
    string Subtitle,
    string PrimaryActionLabel,
    bool PrimaryActive,
    bool CanExpand,
    bool IsTemporary,
    CardVisualShell? VisualShell = null,
    CardFocusDetail? FocusDetail = null,
    CardTodoDetail? TodoDetail = null,
    CardScreenDetail? ScreenDetail = null,
    CardFedDetail? FedDetail = null,
    CardTopicDetail? TopicDetail = null);

public sealed record CardDeckSnapshot(
    CardDeckMode Mode,
    string ActiveCardId,
    IReadOnlyList<CardDeckItem> Cards,
    int UnreadCount,
    bool ScreenWatchActive,
    string ScreenWatchLabel,
    bool IsOfflineModel,
    string Side,
    double AnchorOffsetX = 0,
    bool HasClipboardImagePrompt = false);

public sealed record CardDeckHitRect(
    double X,
    double Y,
    double Width,
    double Height);

public sealed record CardDeckCommand(
    string Type,
    string? RequestId,
    JsonElement Payload);

public sealed record CardDeckCommandResult(
    bool Success,
    object? Payload = null,
    string? ErrorCode = null);

public static class CardDeckCommands
{
    public const string Get = "deck.get";
    public const string Mode = "deck.mode";
    public const string Shuffle = "deck.shuffle";
    public const string Select = "deck.select";
    public const string Dismiss = "deck.dismiss";
    public const string FocusToggle = "deck.focus.toggle";
    public const string FocusPreset = "deck.focus.preset";
    public const string FocusStop = "deck.focus.stop";
    public const string TodoToggleComplete = "deck.todo.toggleComplete";
    public const string TodoToggleStep = "deck.todo.toggleStep";
    public const string TodoQuickAdd = "deck.todo.quickAdd";
    public const string TopicQuickSend = "deck.topic.quickSend";
    public const string TopicNewConversation = "deck.topic.newConversation";
    public const string ScreenToggle = "deck.screen.toggle";
    public const string ScreenConfigure = "deck.screen.configure";
    public const string ScreenListWindows = "deck.screen.listWindows";
    public const string ScreenAllowWindow = "deck.screen.allowWindow";
    public const string ScreenClearWindows = "deck.screen.clearWindows";
    public const string ScreenStartCapture = "deck.screen.startCapture";
    public const string ClipboardAccept = "deck.clipboard.accept";
    public const string ClipboardDismiss = "deck.clipboard.dismiss";
    public const string KnockAction = "deck.knock.action";
    public const string FedAction = "deck.fed.action";
    public const string ExpandDialogue = "deck.expand.dialogue";
    public const string ExpandTodoWorkspace = "deck.expand.todoWorkspace";
    public const string ExpandSettings = "deck.expand.settings";
    public const string HitRegions = "deck.hitRegions";

    public static IReadOnlyList<string> All { get; } =
    [
        Get,
        Mode,
        Shuffle,
        Select,
        Dismiss,
        FocusToggle,
        FocusPreset,
        FocusStop,
        TodoToggleComplete,
        TodoToggleStep,
        TodoQuickAdd,
        TopicQuickSend,
        TopicNewConversation,
        ScreenToggle,
        ScreenConfigure,
        ScreenListWindows,
        ScreenAllowWindow,
        ScreenClearWindows,
        ScreenStartCapture,
        ClipboardAccept,
        ClipboardDismiss,
        KnockAction,
        FedAction,
        ExpandDialogue,
        ExpandTodoWorkspace,
        ExpandSettings,
        HitRegions,
    ];
}

public static class CardDeckHostNavigationTargets
{
    public const string Dialogue = "dialogue";
    public const string TodoWorkspace = "todo.workspace";
    public const string SettingsAwareness = "settings.awareness";
    public const string SettingsMemory = "settings.memory";
    public const string SettingsTopics = "settings.topics";
    public const string Settings = "settings";
}

/// <summary>Neutral contract bridging the DesktopShell deck host to App-composed capability owners.</summary>
public interface ICardDeckSession : IDisposable
{
    event Action<CardDeckSnapshot>? Changed;
    event Action<IReadOnlyList<CardDeckHitRect>>? HitRegionsChanged;
    event Action<string>? HostNavigationRequested;

    CardDeckSnapshot ReadSnapshot();
    void SetMode(CardDeckMode mode, string? cardId = null);
    void SetAnchorSide(string side);
    void SetAnchorOffset(double offsetDip);
    void PresentFedFile(CardDeckFedFileRequest request);
    void PresentFedWindow(CardDeckFedWindowRequest request);
    void PresentFedText(string text) { }
    void PresentFedImageBytes(CardDeckFedImageBytesRequest request) { }
    void PresentKnock(CardDeckKnockRequest request) { }
    void NotifyClipboardImageDetected() { }
    void RegisterClipboardImageReader(Func<CardDeckFedImageBytesRequest?>? reader) { }
    void RegisterScreenCaptureStarter(Action? starter) { }
    void SetExternalDoNotDisturb(bool active) { }
    void RegisterExternalDndProbe(Func<bool>? probe) { }
    void NotifyFeedHover(bool active) { }
    ValueTask<CardDeckCommandResult> HandleCommandAsync(CardDeckCommand command, CancellationToken cancellationToken);
}
