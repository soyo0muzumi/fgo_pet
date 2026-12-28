namespace FgoPet.Kernel.Presentation;

public enum StageAnimationPriority { Physical, Speech, Cue, Semantic, Idle }

public sealed record StagePerformanceIntent(string? ActionId, string? Emotion = null,
    string? LookAt = null, string? Posture = null);

public sealed record StageAnimationSnapshot(StageAnimationPriority Priority, string? ActionId,
    StagePerformanceIntent? Intent, double MouthLevel);

/// <summary>Arbitrates the body action and independently layers a local audio mouth envelope.</summary>
public sealed class StageAnimationCoordinator(TimeProvider? time = null)
{
    private static readonly HashSet<string> SemanticActions =
        ["greet_proactive", "write_journal", "thinking", "nod", "present_prop"];
    private static readonly HashSet<string> Emotions = ["neutral", "happy", "shy", "serious", "surprised", "sleepy"];
    private static readonly HashSet<string> Targets = ["user", "focus", "todo", "journal", "letter", "drawer", "desktop"];
    private static readonly HashSet<string> Postures = ["sit_beside", "stand", "sit"];
    private readonly object gate = new();
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private string? physical;
    private string? cue;
    private bool holdingLetter;
    private string? localAction;
    private StagePerformanceIntent? intent;
    private long? lastPerformance;
    private double? mouth;

    public bool TryPerform(StagePerformanceIntent candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (!IsSupported(candidate)) return false;

        lock (gate)
        {
            var now = clock.GetTimestamp();
            if (physical is not null || cue is not null || lastPerformance is { } last &&
                clock.GetElapsedTime(last, now) < TimeSpan.FromSeconds(3))
                return false;
            lastPerformance = now;
            intent = candidate;
            return true;
        }
    }

    // An expired render wait must never revoke a newer intent, including an equal-valued one.
    public void CancelPerformance(StagePerformanceIntent expected)
    {
        lock (gate)
            if (ReferenceEquals(intent, expected)) intent = null;
    }

    public static bool IsSupported(StagePerformanceIntent candidate) =>
        (candidate.ActionId is not null || candidate.Emotion is not null || candidate.LookAt is not null || candidate.Posture is not null) &&
        (candidate.ActionId is not { } action || SemanticActions.Contains(action)) &&
        (candidate.Emotion is not { } emotion || Emotions.Contains(emotion)) &&
        (candidate.LookAt is not { } target || Targets.Contains(target)) &&
        (candidate.Posture is not { } posture || Postures.Contains(posture));

    public void SetPhysicalInteraction(string? action)
    {
        if (action is not (null or "dragged" or "land" or "poke_cheek" or "head_pat"))
            throw new ArgumentException("Unknown local physical action.", nameof(action));
        lock (gate)
        {
            physical = action;
            if (action is not null)
            {
                intent = null;
                mouth = null;
            }
        }
    }

    public void SetCue(string? action)
    {
        if (action is not (null or "pending_cue" or "holding_letter"))
            throw new ArgumentException("Unknown local cue.", nameof(action));
        lock (gate)
        {
            cue = action;
            if (action is not null) intent = null;
        }
    }

    public void SetHoldingLetter(bool holding)
    {
        lock (gate) holdingLetter = holding;
    }

    public void SetLocalAction(string? action)
    {
        if (action is not (null or "walk-drawer" or "run" or "catch" or "sit" or "sleep" or "react_touch"
            or "greet_proactive" or "greet_ack" or "greet_exit"
            or "head_pat" or "poke_cheek" or "react_touch_alt" or "react_hand" or "react_leg"
            or "peek_side" or "stretch_yawn" or "idle_tidy" or "idle_shift" or "land_dizzy"))
            throw new ArgumentException("Unknown desktop action.", nameof(action));
        lock (gate) localAction = action;
    }

    public void SetMouthLevel(double? level)
    {
        lock (gate)
            mouth = level is { } sample && double.IsFinite(sample) ? Math.Clamp(sample, 0, 1) : null;
    }

    public StageAnimationSnapshot Snapshot
    {
        get
        {
            lock (gate)
            {
                if (physical is not null) return new(StageAnimationPriority.Physical, physical, null, 0);
                if (lastPerformance is { } last && clock.GetElapsedTime(last) >= TimeSpan.FromSeconds(3))
                    intent = null;
                var visibleCue = cue ?? (holdingLetter ? "holding_letter" : null);
                if (mouth is { } sample) return new(StageAnimationPriority.Speech, visibleCue ?? intent?.ActionId, intent, sample);
                if (visibleCue is not null) return new(StageAnimationPriority.Cue, visibleCue, null, 0);
                return intent is not null
                    ? new(StageAnimationPriority.Semantic, intent.ActionId, intent, 0)
                    : new(StageAnimationPriority.Idle, localAction, null, 0);
            }
        }
    }
}
