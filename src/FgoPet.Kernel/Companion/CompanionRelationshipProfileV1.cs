namespace FgoPet.Kernel.Companion;

public sealed record CompanionIdentityOverlay(string? UserNickname, string? SpeechStyleNotes);
public sealed record CompanionRelationshipState(DateTimeOffset? BondedSinceUtc, int CompanionDays,
    long SharedFocusMinutes, IReadOnlyList<string> Milestones);
public sealed record CompanionConfirmedPreference(string Id, string Text, DateTimeOffset UpdatedAtUtc);
public sealed record CompanionMemoryCorrection(string CorrectionId, string EntryId, string Action,
    string WrongClaim, string? CorrectedFact, DateTimeOffset UpdatedAtUtc, string SyncState);
public sealed record CompanionProactivePreferences(string Mode, IReadOnlyList<string> QuietHoursLocal);

public sealed record CompanionRelationshipProfileV1(
    string SchemaVersion,
    string RoleId,
    long Revision,
    DateTimeOffset UpdatedAtUtc,
    CompanionIdentityOverlay IdentityOverlay,
    CompanionRelationshipState RelationshipState,
    IReadOnlyList<CompanionConfirmedPreference> ConfirmedPreferences,
    IReadOnlyList<CompanionMemoryCorrection> MemoryCorrections,
    CompanionProactivePreferences ProactivePreferences)
{
    public const string Version = "1.0";

    internal static CompanionRelationshipProfileV1 Create(string roleId, DateTimeOffset now) =>
        new(Version, roleId, 0, now, new(null, null), new(null, 0, 0, []), [], [], new("gentle", []));
}

public interface ICompanionProfileStore
{
    CompanionRelationshipProfileV1 Read(string roleId);
    bool TrySave(CompanionRelationshipProfileV1 profile, long expectedRevision);
    bool AcknowledgeCorrection(string roleId, string correctionId);
}
