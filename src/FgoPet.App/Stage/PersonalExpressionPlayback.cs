using FgoPet.Kernel.Presentation;

namespace FgoPet.App.Stage;

internal sealed record PersonalExpressionResult(bool Accepted, string Outcome, string? Reason = null,
    bool? Body = null, bool? Face = null, bool? Symbol = null)
{
    internal static PersonalExpressionResult Reject(string reason) => new(false, "rejected", reason);
}

// Private WebView state. The random local correlation never leaves the desktop.
internal sealed record PersonalExpressionFrame(string Id, string? ActionId, string? Emotion, bool Releasing);

internal sealed record PersonalExpressionEnd(string? ActionId, string? Emotion, string Outcome, string Reason,
    bool? Body = null, bool? Face = null);

/// <summary>One dispatcher-owned attempt. The tool waits only for first paint. The desktop
/// keeps observing the same gesture until the renderer settles or the attempt is lost.</summary>
internal sealed class PersonalExpressionPlayback(StageAnimationCoordinator animation, TimeSpan? timeout = null,
    TimeProvider? time = null)
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private static readonly TimeSpan GestureFirstDraw = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan NodDuration = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan WaveDuration = TimeSpan.FromMilliseconds(2400);
    private static readonly TimeSpan SemanticDuration = TimeSpan.FromSeconds(3);
    // Allow a half-loop to the nearest seam, exit, turn back and cheek fade.
    private static readonly TimeSpan ExitBudget = TimeSpan.FromSeconds(6);

    private sealed record Attempt(StagePerformanceIntent Intent, Func<bool, string?> Blocked, CancellationToken Token,
        long Started, Action<PersonalExpressionEnd>? Ended, Func<bool>? StillThinking, Action? Rendered)
    {
        internal long? GestureDrawnAt { get; set; }
        internal long? ReleasedAt { get; set; }
        internal PersonalExpressionFrame Frame { get; set; } =
            new(Guid.NewGuid().ToString("N"), Intent.ActionId, Intent.Emotion, false);
        internal PersonalExpressionResult? First { get; set; }
        internal TaskCompletionSource<PersonalExpressionResult> Receipt { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private Attempt? current;
    private string? expressedRun;
    private bool acknowledged;
    internal string? FrameId => current is { First: null } attempt ? attempt.Frame.Id : null;
    internal PersonalExpressionFrame? Tracking => current?.Frame;
    internal bool WasAdmitted(string? run) => run is not null && run == expressedRun;
    internal bool RestAfterGesture(string? run) => acknowledged && WasAdmitted(run);

    internal async Task<PersonalExpressionResult> StartAsync(string run, StagePerformanceIntent intent,
        Func<bool, string?> blocked, CancellationToken token, Action<PersonalExpressionEnd>? ended = null,
        Func<bool>? stillThinking = null, Action? rendered = null)
    {
        token.ThrowIfCancellationRequested();
        Check();
        if (blocked(false) is { } reason) return PersonalExpressionResult.Reject(reason);
        if (run == expressedRun) return PersonalExpressionResult.Reject("already_used");
        var started = clock.GetTimestamp();
        if (current is not null || !animation.TryPerform(intent)) return PersonalExpressionResult.Reject("busy");
        expressedRun = run;
        acknowledged = false;
        var attempt = current = new Attempt(intent, blocked, token, started, ended, stillThinking, rendered);
        try
        {
            var budget = intent.ActionId is "nod" or "greet_proactive" ? GestureFirstDraw : TimeSpan.FromMilliseconds(1500);
            return await attempt.Receipt.Task.WaitAsync(timeout ?? budget, token);
        }
        catch (TimeoutException)
        {
            if (current == attempt) Stop("timeout");
            return new(true, "unconfirmed", "timeout");
        }
        catch (OperationCanceledException)
        {
            if (current == attempt) Stop("cancelled");
            throw;
        }
    }

    internal StageAnimationSnapshot Check()
    {
        var snapshot = animation.Snapshot;
        if (current is not { } attempt) return snapshot;
        var drawn = attempt.First is not null;
        if (!drawn && attempt.Token.IsCancellationRequested) Stop("cancelled");
        else if (attempt.Blocked(drawn) is { } reason) Stop(reason);
        else if (ReferenceEquals(snapshot.Intent, attempt.Intent)) return snapshot;
        else if (snapshot is not { Intent: null, ActionId: null,
                     Priority: StageAnimationPriority.Idle or StageAnimationPriority.Speech } ||
                 clock.GetElapsedTime(attempt.Started) < SemanticDuration) Stop("preempted");
        else if (attempt.Intent.ActionId is "nod" or "greet_proactive" &&
                 (attempt.GestureDrawnAt is { } at ? clock.GetElapsedTime(at) <
                      (attempt.Intent.ActionId == "nod" ? NodDuration : WaveDuration)
                      : !drawn && clock.GetElapsedTime(attempt.Started) < GestureFirstDraw))
        {
            // The shared semantic slot expires at 3 s. Only fill an empty slot while
            // finishing the authored thinking exit and the requested gesture.
            return snapshot with { ActionId = attempt.Intent.ActionId, Intent = attempt.Intent,
                Priority = snapshot.Priority == StageAnimationPriority.Idle ? StageAnimationPriority.Semantic : snapshot.Priority };
        }
        else if (!drawn) Stop("timeout");
        else
        {
            if (!attempt.Frame.Releasing) attempt.Frame = attempt.Frame with { Releasing = true };
            // The automatic thinking loop may still be needed while the letter is being written.
            if (attempt.Intent.ActionId != "thinking" || attempt.StillThinking?.Invoke() != true)
            {
                attempt.ReleasedAt ??= clock.GetTimestamp();
                if (clock.GetElapsedTime(attempt.ReleasedAt.Value) >= ExitBudget) Stop("timeout");
            }
        }
        return animation.Snapshot;
    }

    internal void Stop(string reason)
    {
        if (current is not { } attempt) return;
        current = null;
        animation.CancelPerformance(attempt.Intent);
        var outcome = reason is "timeout" or "gap" ? "unconfirmed" : "interrupted";
        attempt.Receipt.TrySetResult(new(true, outcome, reason));
        attempt.Ended?.Invoke(new(attempt.Intent.ActionId, attempt.Intent.Emotion, outcome, reason));
    }

    internal bool Confirm(string id, bool body, bool face, bool symbol)
    {
        Check();
        if (current is not { First: null } attempt || attempt.Frame.Id != id) return false;
        bool? bodyResult = attempt.Intent.ActionId is null ? null : body;
        if (body && attempt.Intent.ActionId is "nod" or "greet_proactive") attempt.GestureDrawnAt = clock.GetTimestamp();
        bool? faceResult = attempt.Intent.Emotion is null ? null : face;
        bool? symbolResult = attempt.Intent.Emotion is null ? null : symbol;
        var outcome = bodyResult != false && faceResult != false ? "rendered"
            : bodyResult == true || faceResult == true || symbolResult == true ? "partial" : "substituted";
        acknowledged = body && attempt.Intent.ActionId is "nod" or "greet_proactive";
        attempt.First = new(true, outcome, Body: bodyResult, Face: faceResult, Symbol: symbolResult);
        if (!attempt.Receipt.TrySetResult(attempt.First)) return false;
        if (outcome == "rendered") attempt.Rendered?.Invoke();
        return true;
    }

    internal bool Finish(string id, string reason, bool body, bool face)
    {
        Check();
        if (current is not { First: { } first } attempt || attempt.Frame.Id != id) return false;
        if (reason is "preempted" or "unavailable" or "gap")
        {
            Stop(reason);
            return true;
        }
        if (reason != "settled" || attempt.ReleasedAt is null) return false;
        current = null;
        bool? fullBody = first.Body is { } drawnBody ? drawnBody && body : null;
        bool? fullFace = first.Face is { } drawnFace ? drawnFace && face : null;
        var outcome = fullBody != false && fullFace != false ? "completed"
            : fullBody == true || fullFace == true ? "partial" : "substituted";
        attempt.Ended?.Invoke(new(attempt.Intent.ActionId, attempt.Intent.Emotion, outcome, reason, fullBody, fullFace));
        return true;
    }
}
