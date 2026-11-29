namespace FgoPet.Kernel.Companion;

public sealed record StageInterruptibility(bool FullScreen = false, bool FocusRunning = false,
    bool Muted = false, bool RecentInput = false, bool QuietHours = false, bool SensorUnavailable = false);

public sealed record StageProactiveProposal(string ProactiveId, string RoleId, string Text, int TtlSeconds,
    string? TopicRefId = null, string? ActionId = null, string? Emotion = null, string? StickerId = null);

public sealed record StageProactiveAcknowledgement(string ProactiveId, string Outcome, string? Reason = null);

public sealed record StageProactiveTransition(StageProactiveProposal? Cue, StageProactiveProposal? Deliver,
    IReadOnlyList<StageProactiveAcknowledgement> Acknowledgements);

/// <summary>Owns a single pending cue and the local decision to display or speak a proposal.</summary>
public sealed class ProactiveGateCoordinator(TimeProvider clock, TimeSpan cooldown)
{
    private readonly object gate = new();
    private readonly Dictionary<string, StageProactiveAcknowledgement> recent = new(StringComparer.Ordinal);
    private readonly Queue<string> recentIds = new();
    private (StageProactiveProposal Proposal, long QueuedAt)? pending;
    private long? lastDelivery;

    public StageProactiveTransition Propose(StageProactiveProposal proposal, StageInterruptibility desktop)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(desktop);
        if (proposal.TtlSeconds is < 1 or > 86400 || string.IsNullOrWhiteSpace(proposal.ProactiveId) ||
            proposal.ProactiveId.Length > 128 || string.IsNullOrWhiteSpace(proposal.RoleId) ||
            proposal.RoleId.Length > 128 || string.IsNullOrWhiteSpace(proposal.Text) || proposal.Text.Length > 4000)
            throw new ArgumentException("Invalid proactive proposal.", nameof(proposal));

        lock (gate)
        {
            long now = clock.GetTimestamp();
            var acknowledgements = new List<StageProactiveAcknowledgement>(2);
            Expire(now, acknowledgements);
            if (recent.TryGetValue(proposal.ProactiveId, out var previous))
            {
                acknowledgements.Add(previous);
                return new(pending?.Proposal, null, acknowledgements);
            }

            if (pending is { } old)
                Record(new(old.Proposal.ProactiveId, "expired", "superseded"), acknowledgements);
            if (Reason(desktop, now, clicked: false) is { } reason)
            {
                pending = (proposal, now);
                Record(new(proposal.ProactiveId, "queued_cue", reason), acknowledgements);
                return new(proposal, null, acknowledgements);
            }

            Deliver(proposal, now, acknowledgements);
            return new(null, proposal, acknowledgements);
        }
    }

    public StageProactiveTransition Evaluate(StageInterruptibility desktop, bool clicked = false)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        lock (gate)
        {
            long now = clock.GetTimestamp();
            var acknowledgements = new List<StageProactiveAcknowledgement>(1);
            Expire(now, acknowledgements);
            if (pending is not { } cue || Reason(desktop, now, clicked) is not null)
                return new(pending?.Proposal, null, acknowledgements);
            Deliver(cue.Proposal, now, acknowledgements);
            return new(null, cue.Proposal, acknowledgements);
        }
    }

    public StageProactiveAcknowledgement? Dismiss(string proactiveId)
    {
        lock (gate)
        {
            if (!recent.TryGetValue(proactiveId, out var existing) ||
                existing.Outcome is not ("queued_cue" or "spoken")) return null;
            if (pending is { } cue && cue.Proposal.ProactiveId == proactiveId) pending = null;
            var result = new StageProactiveAcknowledgement(proactiveId, "ignored", "user_dismissed");
            recent[proactiveId] = result;
            return result;
        }
    }

    private string? Reason(StageInterruptibility desktop, long now, bool clicked)
    {
        if (desktop.SensorUnavailable) return "sensor_unavailable";
        if (desktop.FullScreen) return "fullscreen_app_active";
        if (desktop.FocusRunning) return "focus_running";
        if (desktop.Muted) return "muted";
        if (desktop.QuietHours) return "quiet_hours";
        if (clicked) return null;
        if (desktop.RecentInput) return "recent_input";
        return lastDelivery is { } last && clock.GetElapsedTime(last, now) < cooldown
            ? "local_cooldown" : null;
    }

    private void Expire(long now, List<StageProactiveAcknowledgement> acknowledgements)
    {
        if (pending is not { } cue ||
            clock.GetElapsedTime(cue.QueuedAt, now) < TimeSpan.FromSeconds(cue.Proposal.TtlSeconds)) return;
        pending = null;
        Record(new(cue.Proposal.ProactiveId, "expired", "ttl_elapsed"), acknowledgements);
    }

    private void Deliver(StageProactiveProposal proposal, long now, List<StageProactiveAcknowledgement> acknowledgements)
    {
        pending = null;
        lastDelivery = now;
        Record(new(proposal.ProactiveId, "spoken"), acknowledgements);
    }

    private void Record(StageProactiveAcknowledgement acknowledgement, List<StageProactiveAcknowledgement> changes)
    {
        if (recent.TryAdd(acknowledgement.ProactiveId, acknowledgement))
        {
            recentIds.Enqueue(acknowledgement.ProactiveId);
            if (recentIds.Count > 128) recent.Remove(recentIds.Dequeue());
        }
        else recent[acknowledgement.ProactiveId] = acknowledgement;
        changes.Add(acknowledgement);
    }
}
