using System.Text.Json;

namespace FgoPet.Kernel.Companion;

public sealed record CompanionStageLetterResult(bool Ok, JsonElement? Data, string? ErrorCode);
public sealed record CompanionStageViewState(string RoleId, string MainChannelId, string ActiveLetterId,
    bool CanSendLetter, bool CanEditHistory, bool CanPlaySpeech, CompanionRelationshipProfileV1 Profile);

/// <summary>Presentation port for both projections of the same role and active letter.</summary>
public interface ICompanionStageBridge
{
    event Action<string, JsonElement>? TurnEvent;
    bool IsConnected { get; }
    CompanionStageViewState GetViewState();
    IReadOnlyList<JsonElement> ReadJournal(string? chapter = null);
    Task CorrectMemoAsync(string entryId, string? correctedFact, CancellationToken cancellationToken);
    bool TryUpdateProfile(string roleId, long expectedRevision, CompanionIdentityOverlay identity,
        IReadOnlyList<CompanionConfirmedPreference> preferences, CompanionProactivePreferences proactive);
    bool TrySendLetter(object payload);
    bool TryStopLetter(object payload);
    Task<CompanionStageLetterResult> RequestLetterAsync(string action, JsonElement payload,
        CancellationToken cancellationToken = default);
    string GetDraft(string roleId, string letterId);
    void SaveDraft(string roleId, string letterId, string draft);
}
