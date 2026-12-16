using System.Drawing;

namespace FgoPet.App.Stage;

/// <summary>Maps personal desktop activity to standing interactions in the Paladin renderer.</summary>
internal sealed class PersonalCompanionship
{
    private TimeSpan? previous;
    private TimeSpan confirmedUntil;

    internal void Completed(TimeSpan now) => confirmedUntil = now + TimeSpan.FromMilliseconds(1400);

    internal string Project(TimeSpan now, string action, bool focus, bool busy, bool quiet, bool hidden, bool reduced)
    {
        var delta = now - (previous ?? now);
        previous = now;
        if (delta > TimeSpan.FromSeconds(2) || delta < TimeSpan.Zero)
            confirmedUntil = TimeSpan.Zero;
        var idle = action is "idle" or "sit";
        if (!idle || focus || busy || hidden || quiet || reduced) confirmedUntil = TimeSpan.Zero;
        if (action is "dragged" or "land" or "react_touch" or "poke_cheek" or "head_pat") return action;
        if (hidden) return "sit";
        if (action is "run" or "walk-drawer" or "catch" or "holding_letter") return action;
        // The existing "sit" clip is the standing rest pose for this renderer.
        if (reduced || focus || action is "reading" or "sleep" or "write_journal") return "sit";
        if (!quiet && !idle) return action == "nod" ? "greet_ack" : action;
        if (busy) return "thinking";
        if (quiet) return "sit";
        if (now < confirmedUntil) return "greet_ack";
        return "sit";
    }

    internal static Point Clamp(int x, int y, int width, int height, Rectangle area) =>
        new(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));
}
