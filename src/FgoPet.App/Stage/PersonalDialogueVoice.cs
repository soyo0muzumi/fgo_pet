using System.Text.Json;
using FgoPet.App.Runtime;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

// A desktop letter can have only one outstanding dispatch. Bind the offer to
// its first turn.started on the original connection, never to a later retry.
internal sealed class PersonalDialogueOffer(PersonalActivityOwner owner, string letter, string[] clips, long generation)
{
    private string? run;
    internal long Generation => generation;
    internal void Bind(string? id) => run ??= id;
    internal bool Allows(ActiveRoleState role, StageAdapterConnection adapter, string letterId, string runId, string id) =>
        run == runId && letter == letterId && owner.Matches(role, adapter) &&
        PersonalDialogueVoice.IsReply(id) && clips.Contains(id, StringComparer.Ordinal);
}

// The desktop owns the list and timing. The model can omit its choice, but
// cannot provide a filename, speech payload, volume, timing or retry request.
internal sealed class PersonalDialogueVoice
{
    internal const string Arrival = "D05";
    private readonly Dictionary<string, TimeSpan> last = new(StringComparer.Ordinal);
    private TimeSpan? latest;

    internal static bool IsClip(string? id) => id is ['D', '0', >= '1' and <= '9']
        or ['D', '1', >= '0' and <= '9'] or "D20";
    internal static bool IsReply(string? id) => IsClip(id) && id != Arrival;
    internal static string? InvitationClip(string? beat, bool topic, bool requested) =>
        beat == "M37" && topic ? (requested ? Arrival : null) : beat;

    internal static bool ValidRequest(JsonElement data, bool invitation)
    {
        if (!data.TryGetProperty("dialogueVoice", out var choice)) return true;
        if (choice.ValueKind != JsonValueKind.String || data.TryGetProperty("speech", out _) ||
            data.EnumerateObject().Count(p => p.NameEquals("dialogueVoice")) != 1) return false;
        return invitation ? choice.GetString() == Arrival : IsReply(choice.GetString());
    }

    internal bool Available(string id, TimeSpan now) => IsClip(id) &&
        (latest is not { } at || now - at >= TimeSpan.FromSeconds(45)) &&
        (!last.TryGetValue(id, out var used) || now - used >= TimeSpan.FromMinutes(5));

    internal string[] Offer(IEnumerable<string> loaded, TimeSpan now) =>
        loaded.Where(id => IsReply(id) && Available(id, now)).Order(StringComparer.Ordinal).ToArray();

    internal void Started(string id, TimeSpan now)
    {
        latest = now;
        last[id] = now;
    }
}
