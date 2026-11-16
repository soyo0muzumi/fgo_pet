namespace FgoPet.Dialogue.Contracts;

public sealed record ChatWebIdentity(string SessionId, string ServantId, string ConversationId);

public sealed record ChatWebDraftSnapshot(string Text, long Revision);

public sealed record ChatWebProjectContext(string Id, string Label);

public sealed record ChatWebContextChip(string Id, string Label);

public sealed record ChatWebSource(string Id, string Title, string Detail);

public sealed record ChatWebToolCallSnapshot(
    string Id,
    string Name,
    string Status,
    string? Target = null,
    string? DurationText = null,
    string? ErrorMessage = null);

public sealed record ChatWebTurnSnapshot(
    string Id,
    string Role,
    string Text,
    bool IsStreaming,
    string ReasoningText,
    string ReasoningSummary,
    string ReasoningDurationText,
    bool IsThinkingActive,
    bool IsReasoningExpanded,
    bool CanCopy,
    bool CanReadAloud,
    bool CanOpenWorkspace,
    bool SpeechBusy,
    string SpeechActionText,
    string SpeechStatusText,
    bool SpeechNeedsConfiguration)
{
    public string? StickerId { get; init; }
    public string? StickerPosition { get; init; }
    public string? StickerLabel { get; init; }
    public IReadOnlyList<ChatWebToolCallSnapshot>? ToolCalls { get; init; }
    public bool IsStopped { get; init; }
}

public sealed record ChatWebCapabilityNotice(string Text, string Kind);
public sealed record ChatWebQuestion(string Id, string Text, IReadOnlyList<string> Options, bool AllowMultiple);
public sealed record ChatWebUserInput(string RunId, string RequestId, long Revision,
    DateTimeOffset ExpiresAt, IReadOnlyList<ChatWebQuestion> Questions, bool IsSubmitting, string ErrorText);

/// <summary>Frozen owner data, never instructions or editable arguments from the web page.</summary>
public sealed record ChatWebApproval(string RunId, string RequestId, long Revision, DateTimeOffset ExpiresAt,
    string ToolName, string PlainTextDetails, bool IsSubmitting, string ErrorText)
{
    public string? ActionTitle { get; init; }
    /// <summary>Exact owner confirmation or host formatting of the frozen resource; never a model summary.</summary>
    public string? PlainTextSummary { get; init; }
}
public enum ChatApprovalDecision { Allow, Deny, Cancel }

public sealed record ChatWebConversationSnapshot(
    IReadOnlyList<ChatWebTurnSnapshot> Turns,
    bool IsStreaming,
    bool IsThinking,
    string ThinkingTimerText,
    string RequestStatusText,
    string ErrorText,
    bool ConfigurationRequired,
    string ProviderStatusText,
    string ModelStatusText,
    bool CanOpenModelSettings,
    bool CanSend,
    bool CanStop,
    bool CanRetryCapability,
    bool ShowReasoning,
    ChatWebCapabilityNotice CapabilityNotice,
    ChatWebProjectContext Project,
    IReadOnlyList<ChatWebContextChip> ContextChips,
    IReadOnlyList<ChatWebSource> RecalledSources)
{
    public ChatWebUserInput? PendingInput { get; init; }
    public ChatWebApproval? PendingApproval { get; init; }
    public bool HasPendingRun { get; init; }
    public bool HasStagedMemoryCandidate { get; init; }
    public IReadOnlyList<ChatWebToolCallSnapshot>? ActiveToolCalls { get; init; }
}

public sealed record ChatWebHistoryItem(
    string ConversationId,
    string Title,
    string UpdatedText,
    string Status);

public sealed record ChatWebHistorySnapshot(
    IReadOnlyList<ChatWebHistoryItem> Items,
    string Status,
    bool IsLoading,
    bool HasMore,
    bool OnlyCurrentProject,
    string? PendingDeleteConversationId,
    string? PendingDeleteTitle,
    bool CanDelete);

public sealed record ChatWebSnapshot(
    ChatWebIdentity Identity,
    long Version,
    ChatWebDraftSnapshot Draft,
    ChatWebHostPresentation Presentation,
    ChatWebConversationSnapshot Conversation,
    ChatWebHistorySnapshot History);
