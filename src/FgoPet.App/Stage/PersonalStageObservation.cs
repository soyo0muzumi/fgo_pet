using FgoPet.App.Runtime;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed record PersonalInvitationSelection(string RoleId, string LetterId,
    StageAdapterConnection Adapter, TimeSpan SelectedAt)
{
    internal bool Matches(string roleId, string letterId, StageAdapterConnection adapter, TimeSpan now) =>
        RoleId == roleId && LetterId == letterId && ReferenceEquals(Adapter, adapter) &&
        now >= SelectedAt && now - SelectedAt <= TimeSpan.FromMinutes(5);
}

// One ephemeral result for the next dispatch on this exact connection and letter.
internal sealed record PersonalExpressionNote(PersonalActivityOwner Owner, string LetterId,
    PersonalExpressionEnd Result, TimeSpan EndedAt)
{
    internal PersonalExpressionEnd? For(ActiveRoleState role, StageAdapterConnection adapter, string letter,
        TimeSpan now) => Owner.Matches(role, adapter) && letter == LetterId &&
        now >= EndedAt && now - EndedAt <= TimeSpan.FromSeconds(90) ? Result : null;
}

/// <summary>The current selection is independent of any earlier, renderer-confirmed result.</summary>
internal sealed record PersonalStageObservation(
    string RoleId, long SampledAtMs, string Activity, string Reason, string Posture,
    string Emotion, string Availability, string[] SupportedActions)
{
    public int Schema => 1;
    public bool InvitationSelected { get; init; }
    public PersonalExpressionEnd? LastExpression { get; init; }

    internal static bool CanSend(StageAdapterConnection target, StageAdapterConnection? sampledAdapter,
        string roleId, string? sampledRole, TimeSpan age) =>
        ReferenceEquals(target, sampledAdapter) &&
        target is { AdapterId: "hermes-mash", HarnessKind: "hermes", Tier: StageAdapterTier.L3,
            Capabilities.StageControl: true } &&
        roleId == sampledRole && (roleId == "official.mash" || roleId.StartsWith("official.mash.", StringComparison.Ordinal)) &&
        age >= TimeSpan.Zero && age <= TimeSpan.FromSeconds(1);

    internal static PersonalStageObservation Describe(string roleId, long sampledAtMs, string action,
        string emotion, bool invitation, bool pending, bool focus, bool quiet, bool reduced, bool handoff,
        string[] declared, string[] clips)
    {
        var (activity, reason, posture) = action switch
        {
            "dragged" => ("dragged", "interaction", "held"),
            "land" => ("landing", "interaction", "moving"),
            _ when handoff => ("receiving", "attachment", "unknown"),
            "holding_letter" => ("holding_letter",
                invitation ? "invitation" : pending ? "awaiting_input" : "unknown", "standing"),
            "pending_cue" => ("waiting", "invitation", "standing"),
            "thinking" => ("thinking", "thinking", "standing"),
            "greet_ack" or "nod" => ("acknowledging", "response", "standing"),
            "greet_proactive" or "greet_exit" => ("greeting", "greeting", "standing"),
            "head_pat" or "poke_cheek" or "react_touch" or "react_touch_alt" or "react_hand" or "react_leg"
                => ("reacting", "interaction", "standing"),
            "run" or "walk-drawer" => ("walking", "desk", "moving"),
            "catch" => ("receiving", "desk", "unknown"),
            "present_prop" => ("presenting", "gesture", "unknown"),
            "sit" or "idle" when pending => ("waiting", "awaiting_input", "standing"),
            "resting" => ("waiting", "rest", "unknown"),
            "sit" or "idle" => ("idle", "rest", "standing"),
            _ => ("unknown", "unknown", "unknown"),
        };
        var availability = focus ? "focus" : quiet ? "quiet" : reduced ? "reduced"
            : activity == "idle" && !pending && !invitation ? "idle" : "busy";
        var selectedEmotion = emotion is "neutral" or "happy" or "shy" or "serious" or "surprised" or "sleepy"
            ? emotion : "unknown";
        return new(roleId, sampledAtMs, activity, reason, posture, selectedEmotion, availability,
            availability == "idle" ? MappedActions(declared, clips) : []);
    }

    // Shared by observation and execution. A declaration without a clip still uses the legacy fallback.
    internal static string[] MappedActions(string[] declared, string[] clips)
    {
        var supported = new List<string>();
        if (declared.Contains("greet_proactive") && clips.Contains("greeting")) supported.Add("greet_proactive");
        if (declared.Contains("thinking") && clips.Contains("thinking")) supported.Add("thinking");
        if (declared.Contains("nod") && clips.Contains("nod")) supported.Add("nod");
        if (declared.Contains("present_prop") && clips.Contains("holding_letter") && !clips.Contains("letter_enter"))
            supported.Add("present_prop");
        return supported.ToArray();
    }
}
