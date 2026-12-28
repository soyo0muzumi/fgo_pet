using FgoPet.Kernel.Companion;

namespace FgoPet.App.Stage;

// The shared gate grants permission to present. Only the personal surface can
// attest to a visible preview. Keep both RPC returns and event replays in sync.
internal sealed class PersonalInvitationPlayback
{
    private readonly List<string> displayed = [];
    private string? proposal;

    internal string? Ticket { get; private set; }
    internal bool Shown { get; private set; }
    internal bool Held { get; private set; }

    internal void Begin(StageProactiveProposal item)
    {
        proposal = item.ProactiveId;
        displayed.Remove(proposal);
        Ticket = Guid.NewGuid().ToString("N");
        Shown = Held = false;
    }

    internal StageProactiveAcknowledgement Project(StageProactiveAcknowledgement ack)
    {
        if (ack.Outcome != "spoken" || displayed.Contains(ack.ProactiveId)) return ack;
        return new(ack.ProactiveId, ack.ProactiveId == proposal ? "queued_cue" : "expired");
    }

    internal bool Observe(string ticket, string phase, bool holding)
    {
        if (Ticket != ticket || proposal is null) return false;
        if (phase == "visible" && !Shown)
        {
            Shown = true;
            // Bound replay history to the shared gate's 128 recent proposals.
            if (displayed.Count == 128) displayed.RemoveAt(0);
            displayed.Add(proposal);
            return true;
        }
        if (phase != "held" || !holding || !Shown || Held) return false;
        Held = true;
        return true;
    }

    internal StageProactiveAcknowledgement? End()
    {
        var unseen = !Shown ? proposal : null;
        Ticket = proposal = null;
        Shown = Held = false;
        return unseen is null ? null : new(unseen, "expired");
    }

    internal void Reset()
    {
        End();
        displayed.Clear();
    }
}
