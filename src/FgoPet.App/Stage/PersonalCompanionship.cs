using System.Drawing;
using FgoPet.App.Runtime;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal enum PersonalLetterState { None, Waiting, Report, Invitation }

internal enum RestGoal { Stand, Nap, Seat, Sleep, Peek }

// The sensor reports recent activity for up to two seconds after a single input.
// Only count uninterrupted, observable idle time. The player owns the actual pose.
internal sealed class StageRestCycle
{
    private TimeSpan? previous, idleSince, activeSince;
    private TimeSpan changed;
    private bool napped;
    internal RestGoal Goal { get; private set; }
    internal bool GreetOnWake { get; private set; }

    internal void Reset()
    {
        previous = idleSince = activeSince = null;
        Goal = RestGoal.Stand;
        napped = GreetOnWake = false;
    }

    internal void Request(RestGoal goal)
    {
        if (Goal == goal) return;
        GreetOnWake = goal == RestGoal.Stand && Goal is RestGoal.Peek or RestGoal.Sleep;
        Goal = goal;
        changed = previous ?? TimeSpan.Zero;
        activeSince = null;
        if (goal == RestGoal.Nap) napped = true;
        if (goal == RestGoal.Stand)
        {
            idleSince = changed;
            napped = false;
        }
    }

    internal void Touch() => Request(Goal == RestGoal.Sleep ? RestGoal.Peek : RestGoal.Stand);

    internal void Update(TimeSpan now, bool available, bool recent)
    {
        if (!available || previous is { } last && (now < last || now-last > TimeSpan.FromSeconds(2)))
        {
            Reset();
            return;
        }
        previous = now;
        idleSince ??= now;
        if (GreetOnWake && now-changed >= TimeSpan.FromSeconds(11)) GreetOnWake = false;
        if (Goal is RestGoal.Sleep or RestGoal.Peek)
        {
            if (recent)
            {
                if (Goal == RestGoal.Sleep) Request(RestGoal.Peek);
                activeSince ??= now;
                if (now-activeSince.Value >= TimeSpan.FromMilliseconds(2500)) Reset();
            }
            else
            {
                activeSince = null;
                if (Goal == RestGoal.Peek && now-changed >= TimeSpan.FromSeconds(5)) Request(RestGoal.Sleep);
            }
            return;
        }
        if (recent)
        {
            // Keep an explicit wake receipt alive while the user moves the pointer.
            if (!GreetOnWake) Reset();
            else idleSince = now;
            return;
        }
        if (Goal == RestGoal.Nap && now-changed >= TimeSpan.FromSeconds(21))
            Goal = RestGoal.Stand;
        var idle = now-idleSince.Value;
        if (idle >= TimeSpan.FromMinutes(15)) Request(RestGoal.Sleep);
        else if (idle >= TimeSpan.FromMinutes(10) && Goal == RestGoal.Stand) Request(RestGoal.Seat);
        else if (idle >= TimeSpan.FromMinutes(5) && !napped && Goal == RestGoal.Stand) Request(RestGoal.Nap);
    }
}

// Presentation only. The original proposal or pending interaction still owns
// read state, expiry, responses and approvals. Never send its identity to JS.
internal sealed class StageLetterOffer
{
    private object? current;
    private bool visible, opened;
    private StageProactiveProposal? seen;
    private TimeSpan? began;
    internal bool Resume { get; private set; }
    internal bool Release { get; private set; }

    internal void Opened(object item) => opened |= visible && ReferenceEquals(item, current);

    internal static string? Gesture(StageProactiveProposal? item) => item is
        { TopicRefId: not null, ActionId: "nod" or "thinking" or "greet_proactive",
          Emotion: "happy" or "shy" or "serious" or "surprised" or "sleepy" } ? item.ActionId : null;

    // Consume the opening even if interrupted. Only the letter can resume after contact.
    internal string? Opening(StageProactiveProposal? item, TimeSpan now, bool ready)
    {
        if (!ReferenceEquals(seen, item))
        {
            seen = item;
            began = ready && Gesture(item) is not null ? now : null;
        }
        if (!ready) began = null;
        if (began is not { } start) return null;
        var ms = (now - start).TotalMilliseconds;
        // Allow the V5 player to return to standing through its authored exit
        // before starting the pickup and its independent voice receipt deadline.
        var phase = item?.ActionId switch
        {
            "nod" when ms < 4200 => "nod", // 96 frames at 24 fps
            "thinking" when ms < 2500 => "thinking",
            "thinking" when ms < 5000 => "sit",
            "greet_proactive" when ms < 2700 => "greet_proactive",
            "greet_proactive" when ms < 5300 => "sit",
            _ => null
        };
        if (phase is null) began = null;
        return phase;
    }

    internal bool Update(object? item, bool holding)
    {
        Release = visible && opened && item is null;
        opened = false;
        Resume = holding && !visible && item is not null && ReferenceEquals(item, current);
        var begin = holding && !visible && !Resume && item is not null;
        if (holding || !ReferenceEquals(current, item)) current = holding ? item : null;
        visible = holding && current is not null;
        return begin;
    }
}

internal readonly record struct PersonalActivityOwner(ActiveRoleState? Role, StageAdapterConnection? Adapter)
{
    internal bool Matches(ActiveRoleState? role, StageAdapterConnection? adapter) =>
        Role is not null && Role == role && Adapter is not null && ReferenceEquals(Adapter, adapter);
}

/// <summary>Maps personal desktop activity to standing interactions in the Paladin renderer.</summary>
internal sealed class PersonalCompanionship
{
    private static readonly TimeSpan RestDelay = TimeSpan.FromMinutes(5);
    private TimeSpan? previous;
    private TimeSpan? idleSince;
    private TimeSpan confirmedUntil;
    private TimeSpan nextAutomaticNod;
    private TimeSpan thinkAfter;
    private bool explicitNod;
    private bool offering;
    private bool opened;

    internal bool ReleaseLetter { get; private set; }
    internal bool AllowFidgets { get; private set; }
    internal bool Resting { get; private set; }

    internal void Reset()
    {
        previous = idleSince = null;
        confirmedUntil = thinkAfter = nextAutomaticNod = TimeSpan.Zero;
        explicitNod = false;
        offering = opened = ReleaseLetter = Resting = AllowFidgets = false;
    }

    internal void BeginTurn(TimeSpan now)
    {
        thinkAfter = now + TimeSpan.FromMilliseconds(600);
        confirmedUntil = TimeSpan.Zero;
        explicitNod = false;
    }

    internal void Completed(TimeSpan now, bool daily = false, bool expressed = false) =>
        confirmedUntil = daily && (expressed || explicitNod || now < nextAutomaticNod)
            ? TimeSpan.Zero : now + TimeSpan.FromMilliseconds(daily ? 4000 : 1400);
    internal void InvitationOpened() => opened = offering;

    internal string Project(TimeSpan now, string action, bool focus, bool busy, bool quiet, bool hidden, bool reduced,
        PersonalLetterState letter = default, bool recentInput = false, bool daily = false, bool acknowledged = false)
    {
        var delta = now - (previous ?? now);
        if (delta > TimeSpan.FromSeconds(2) || delta < TimeSpan.Zero) Reset();
        previous = now;
        // The caller supplies live causes on every tick. Never resume a saved pose or an old deadline.
        var idle = (action is "idle" or "sit") && letter == PersonalLetterState.None && !busy &&
            !focus && !hidden && !quiet && !reduced;
        if (!idle) confirmedUntil = TimeSpan.Zero;
        ReleaseLetter = opened && idle;
        offering = opened = false;
        var free = idle && !ReleaseLetter && now >= confirmedUntil;
        if (!free || recentInput) idleSince = now;
        idleSince ??= now;
        Resting = free && now - idleSince.Value >= RestDelay;
        AllowFidgets = free && !Resting;

        if (action is "dragged" or "land" or "react_touch" or "react_touch_alt" or "poke_cheek"
            or "head_pat" or "react_hand" or "react_leg") return action;
        if (hidden) return "sit";
        if (action is "run" or "walk-drawer" or "catch" or "holding_letter") return action;
        // The existing "sit" clip is the standing rest pose for this renderer.
        if (reduced || focus || quiet) return "sit";
        if (letter is PersonalLetterState.Invitation or PersonalLetterState.Report)
        {
            offering = letter == PersonalLetterState.Invitation;
            return "holding_letter";
        }
        if (letter == PersonalLetterState.Waiting || action is "reading" or "sleep" or "write_journal") return "sit";
        if (action == "nod" && daily && busy)
        {
            explicitNod = true;
            nextAutomaticNod = now + TimeSpan.FromSeconds(30);
        }
        if (action is not ("idle" or "sit")) return action == "nod" && !daily ? "greet_ack" : action;
        if (busy) return daily && (acknowledged || now < thinkAfter) ? "sit" : "thinking";
        if (now < confirmedUntil)
        {
            // Only space automatic acknowledgments that actually won projection.
            if (!daily) return "greet_ack";
            if (now >= nextAutomaticNod) nextAutomaticNod = now + TimeSpan.FromSeconds(30);
            return "nod";
        }
        return "sit";
    }

    internal static Point Clamp(int x, int y, int width, int height, Rectangle area) =>
        new(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
            Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)));
}
