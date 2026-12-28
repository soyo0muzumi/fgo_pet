using FgoPet.App.Stage;
using FgoPet.Kernel.Presentation;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class PersonalExpressionTests
{
    private readonly StageAnimationCoordinator animation = new();

    [Theory]
    [InlineData(true, true, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    [InlineData(false, false, 0)]
    public async Task OptionalDialogueNeedsTheFirstMatchingPaintAndDoesNotReplay(bool body, bool face, int plays)
    {
        var playback = new PersonalExpressionPlayback(animation);
        var count = 0;
        var task = playback.StartAsync("turn", new("nod", "happy"), _ => null, default, rendered: () => count++);
        var ticket = playback.FrameId!;
        Assert.False(playback.Confirm("other", true, true, false));
        Assert.Equal(0, count);
        Assert.True(playback.Confirm(ticket, body, face, true));
        Assert.True((await task).Accepted);
        Assert.False(playback.Confirm(ticket, true, true, true));
        playback.Stop("preempted");
        Assert.False((await playback.StartAsync("turn", new("nod"), _ => null, default, rendered: () => count++)).Accepted);
        Assert.Equal(plays, count);
    }

    [Fact]
    public async Task InterruptedFaceAndNarrationBeforePaintCannotStartLateDialogue()
    {
        var clock = new Clock();
        var playback = new PersonalExpressionPlayback(new(clock), time: clock);
        using var gate = new StageVoiceGate(clock);
        var generation = gate.Generation;
        var plays = 0;
        void Painted()
        {
            if (gate.TryStart(out _, generation, automatic: true)) plays++;
        }
        var first = playback.StartAsync("one", new(null, "happy"), _ => null, default, rendered: Painted);
        var id = playback.FrameId!;
        playback.Stop("cancelled");
        Assert.False(playback.Confirm(id, false, true, false));
        Assert.Equal("interrupted", (await first).Outcome);
        clock.Milliseconds = 3100; // The preceding semantic intent has a three-second cooldown.
        var second = playback.StartAsync("two", new(null, "happy"), _ => null, default, rendered: Painted);
        using (gate.BeginSpeech()) { }
        clock.Milliseconds = 3800;
        Assert.True(gate.AutomaticAllowed);
        Assert.True(playback.Confirm(playback.FrameId!, false, true, false));
        Assert.Equal("rendered", (await second).Outcome);
        Assert.Equal(0, plays);
    }

    [Fact]
    public async Task FirstDrawUnblocksTheToolButTheNodStillNeedsItsPaintedTail()
    {
        var clock = new Clock();
        var playback = new PersonalExpressionPlayback(new(clock), time: clock);
        var ends = new List<PersonalExpressionEnd>();
        var wait = playback.StartAsync("turn", new("nod", "happy"), _ => null, default, ends.Add);
        var id = playback.FrameId!;
        Assert.True(playback.WasAdmitted("turn"));
        Assert.False(playback.WasAdmitted(null));
        Assert.False(playback.Finish(id, "settled", true, true));
        clock.Milliseconds = 3500;
        Assert.True(playback.Confirm(id, true, true, false));
        Assert.Equal("rendered", (await wait).Outcome);
        Assert.Null(playback.FrameId);
        Assert.Equal(new PersonalExpressionFrame(id, "nod", "happy", false), playback.Tracking);
        clock.Milliseconds = 7499;
        Assert.False(playback.Finish(id, "settled", true, true));
        clock.Milliseconds = 7500;
        Assert.Null(playback.Check().Intent);
        Assert.True(playback.Tracking!.Releasing);
        Assert.Empty(ends);
        Assert.False(playback.Finish("wrong", "settled", true, true));
        Assert.False(playback.Finish(id, "untrusted", true, true));
        Assert.True(playback.Finish(id, "settled", true, true));
        Assert.False(playback.Finish(id, "settled", true, true));
        Assert.Equal(new PersonalExpressionEnd("nod", "happy", "completed", "settled", true, true), Assert.Single(ends));
        Assert.Null(playback.Tracking);
        Assert.True(playback.RestAfterGesture("turn"));
        Assert.False(playback.RestAfterGesture("other"));
    }

    [Theory]
    [InlineData("thinking", "serious", true, false, true, true, "partial", true, false)]
    [InlineData("nod", "shy", false, true, true, true, "partial", false, true)]
    [InlineData(null, "happy", true, true, true, false, "substituted", null, false)]
    [InlineData(null, "happy", false, true, false, true, "completed", null, true)]
    [InlineData("greet_proactive", null, true, false, true, false, "completed", true, null)]
    public async Task TailRequiresBothTheFirstDrawAndTheFinalEvidenceForEachRequestedPart(
        string? action, string? emotion, bool body, bool face, bool lastBody, bool lastFace,
        string expected, bool? finalBody, bool? finalFace)
    {
        var clock = new Clock();
        var playback = new PersonalExpressionPlayback(new(clock), time: clock);
        var ends = new List<PersonalExpressionEnd>();
        var wait = playback.StartAsync("turn", new(action, emotion), _ => null, default, ends.Add);
        var id = playback.FrameId!;
        Assert.True(playback.Confirm(id, body, face, false));
        await wait;
        clock.Milliseconds = 4000;
        Assert.True(playback.Finish(id, "settled", lastBody, lastFace));
        Assert.Equal(new PersonalExpressionEnd(action, emotion, expected, "settled", finalBody, finalFace),
            Assert.Single(ends));
    }

    [Fact]
    public async Task ThinkingCanContinueUntilTheTurnEndsButAnAbsentTailCannotLookSuccessful()
    {
        var clock = new Clock();
        var playback = new PersonalExpressionPlayback(new(clock), time: clock);
        var ends = new List<PersonalExpressionEnd>();
        var thinking = true;
        var first = playback.StartAsync("turn", new("thinking"), _ => null, default, ends.Add, () => thinking);
        var id = playback.FrameId!;
        Assert.True(playback.Confirm(id, true, false, false));
        await first;
        clock.Milliseconds = 3100;
        playback.Check();
        clock.Milliseconds = 62000;
        playback.Check();
        Assert.Empty(ends);
        Assert.False(playback.RestAfterGesture("turn"));
        thinking = false;
        playback.Check();
        clock.Milliseconds += 6200;
        playback.Check();
        Assert.False(playback.Finish(id, "settled", true, false));
        Assert.Equal("unconfirmed", Assert.Single(ends).Outcome);
        Assert.Equal("timeout", ends[0].Reason);
        Assert.Null(ends[0].Body);
    }

    [Theory]
    [InlineData("busy", "interrupted")]
    [InlineData("unavailable", "interrupted")]
    [InlineData("stale_turn", "interrupted")]
    [InlineData("gap", "unconfirmed")]
    [InlineData("preempted", "interrupted")]
    public async Task LateDrawsAndRepeatedInterruptsCannotReplaceTheTerminalResult(string reason, string outcome)
    {
        var clock = new Clock();
        var coordinator = new StageAnimationCoordinator(clock);
        var playback = new PersonalExpressionPlayback(coordinator, time: clock);
        var ends = new List<PersonalExpressionEnd>();
        string? blocked = null;
        var first = playback.StartAsync("a", new("nod"), _ => blocked, default, ends.Add);
        var id = playback.FrameId!;
        Assert.True(playback.Confirm(id, true, false, false));
        await first;
        clock.Milliseconds = 4100;
        playback.Check();
        if (reason == "preempted") coordinator.SetPhysicalInteraction("head_pat");
        else if (reason == "gap") Assert.True(playback.Finish(id, reason, false, false));
        else blocked = reason;
        Assert.False(playback.Finish(id, "settled", true, false));
        playback.Stop("closed");
        Assert.Equal(new PersonalExpressionEnd("nod", null, outcome, reason, null, null), Assert.Single(ends));
        if (reason == "preempted") Assert.Equal("head_pat", coordinator.Snapshot.ActionId);
        coordinator.SetPhysicalInteraction(null);
        var next = playback.StartAsync("b", new("nod"), _ => null, default);
        Assert.False(playback.Finish(id, "settled", true, false));
        Assert.True(playback.Confirm(playback.FrameId!, true, false, false));
        Assert.Equal("rendered", (await next).Outcome);
    }

    [Theory]
    [InlineData(true, true, false, "rendered")]
    [InlineData(true, false, true, "partial")]
    [InlineData(false, true, false, "partial")]
    [InlineData(false, false, false, "substituted")]
    public async Task ReportsOnlyCorrelatedDrawing(bool body, bool face, bool symbol, string outcome)
    {
        var playback = new PersonalExpressionPlayback(animation);
        var task = playback.StartAsync("turn", new("thinking", "happy"), _ => null, CancellationToken.None);
        Assert.False(task.IsCompleted);
        Assert.False(playback.Confirm("wrong", true, true, true));
        var id = Assert.IsType<string>(playback.FrameId);
        Assert.True(playback.Confirm(id, body, face, symbol));
        Assert.False(playback.Confirm(id, true, true, true));
        var result = await task;
        Assert.True(result.Accepted);
        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(body, result.Body);
        Assert.Equal(face, result.Face);
        Assert.Equal(symbol, result.Symbol);
        Assert.Null(playback.FrameId);
    }

    [Fact]
    public async Task EmotionOnlyNeverClaimsAnUnrequestedBodyAndReportsSymbolOnly()
    {
        var playback = new PersonalExpressionPlayback(animation);
        var task = playback.StartAsync("turn", new(null, "happy"), _ => null, CancellationToken.None);
        Assert.True(playback.Confirm(playback.FrameId!, true, false, true));
        var result = await task;
        Assert.Equal("partial", result.Outcome);
        Assert.Null(result.Body);
        Assert.False(result.Face);
        Assert.True(result.Symbol);
    }

    [Fact]
    public async Task RejectionsDoNotClaimAdmissionAndBusyDoesNotReplaceAnActiveRequest()
    {
        var playback = new PersonalExpressionPlayback(animation);
        var denied = await playback.StartAsync("turn", new("thinking"), _ => "quiet", CancellationToken.None);
        Assert.False(denied.Accepted);
        Assert.Equal("quiet", denied.Reason);
        Assert.Null(animation.Snapshot.Intent);
        var first = playback.StartAsync("turn", new("thinking"), _ => null, CancellationToken.None);
        var second = await playback.StartAsync("other", new("greet_proactive"), _ => null, CancellationToken.None);
        Assert.False(second.Accepted);
        animation.SetPhysicalInteraction("dragged");
        playback.Check();
        Assert.Equal("interrupted", (await first).Outcome);
        Assert.Equal("dragged", animation.Snapshot.ActionId);
    }

    [Fact]
    public async Task LostTurnInvalidatesTheReceiptAndStopsTheMatchingIntent()
    {
        var playback = new PersonalExpressionPlayback(animation);
        string? blocked = null;
        var task = playback.StartAsync("turn", new("thinking"), _ => blocked, CancellationToken.None);
        var id = playback.FrameId!;
        blocked = "stale_turn";
        Assert.False(playback.Confirm(id, true, false, false));
        Assert.Equal("stale_turn", (await task).Reason);
        Assert.Null(animation.Snapshot.Intent);
    }

    [Fact]
    public async Task MissingPaintAndCancelledWaitNeverBecomeSuccess()
    {
        var playback = new PersonalExpressionPlayback(animation, TimeSpan.FromMilliseconds(25));
        var result = await playback.StartAsync("turn", new("thinking"), _ => null, CancellationToken.None);
        Assert.Equal("unconfirmed", result.Outcome);
        Assert.Null(result.Body);
        Assert.Null(playback.FrameId);
        Assert.Null(animation.Snapshot.Intent);
        using var cancellation = new CancellationTokenSource();
        var other = new StageAnimationCoordinator();
        var next = new PersonalExpressionPlayback(other);
        var wait = next.StartAsync("other", new("thinking"), _ => null, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.Null(other.Snapshot.Intent);
    }

    [Fact]
    public async Task NodMayWaitForTheThinkingExitBeforeFirstDraw()
    {
        var playback = new PersonalExpressionPlayback(animation);
        var wait = playback.StartAsync("turn", new("nod", "shy"), _ => null, CancellationToken.None);
        var frame = Assert.IsType<string>(playback.FrameId);
        // The long arc to the nearest thinking seam plus the exit can exceed three seconds.
        await Task.Delay(3200);
        Assert.False(wait.IsCompleted);
        Assert.True(playback.Confirm(frame, true, true, false));
        Assert.Equal("rendered", (await wait).Outcome);
    }

    [Fact]
    public async Task NodDurationStartsAtPaintAndDoesNotExtendTheGlobalSlot()
    {
        var clock = new Clock();
        var coordinator = new StageAnimationCoordinator(clock);
        var playback = new PersonalExpressionPlayback(coordinator, time: clock);
        var pending = playback.StartAsync("turn", new("nod", "shy"), _ => null, CancellationToken.None);
        clock.Milliseconds = 3600;
        Assert.Null(coordinator.Snapshot.Intent);
        Assert.Equal("nod", playback.Check().ActionId);
        Assert.True(playback.Confirm(playback.FrameId!, true, true, false));
        Assert.Equal("rendered", (await pending).Outcome);
        clock.Milliseconds = 7599;
        Assert.Equal("shy", playback.Check().Intent?.Emotion);
        clock.Milliseconds = 7600;
        Assert.Null(playback.Check().Intent);
    }

    [Fact]
    public async Task PhysicalInteractionCancelsTheExtendedNodWithoutResumingIt()
    {
        var clock = new Clock();
        var coordinator = new StageAnimationCoordinator(clock);
        var playback = new PersonalExpressionPlayback(coordinator, time: clock);
        var pending = playback.StartAsync("turn", new("nod"), _ => null, CancellationToken.None);
        clock.Milliseconds = 3300;
        coordinator.SetPhysicalInteraction("dragged");
        Assert.Equal("dragged", playback.Check().ActionId);
        Assert.Equal("interrupted", (await pending).Outcome);
        coordinator.SetPhysicalInteraction(null);
        Assert.Null(playback.Check().Intent);
    }

    [Fact]
    public async Task GreetingKeepsEnoughTimeForTheThinkingExitTurnAndOneWave()
    {
        var clock = new Clock();
        var coordinator = new StageAnimationCoordinator(clock);
        var playback = new PersonalExpressionPlayback(coordinator, time: clock);
        var ends = new List<PersonalExpressionEnd>();
        var pending = playback.StartAsync("a", new("greet_proactive", "happy"), _ => null, default, ends.Add);
        var id = playback.FrameId!;
        clock.Milliseconds = 4400;
        Assert.Null(coordinator.Snapshot.Intent);
        Assert.Equal("greet_proactive", playback.Check().ActionId);
        Assert.True(playback.Confirm(id, true, true, false));
        Assert.Equal("rendered", (await pending).Outcome);
        clock.Milliseconds = 6400;
        Assert.Equal("greet_proactive", playback.Check().ActionId);
        Assert.False(playback.Finish(id, "settled", true, true));
        clock.Milliseconds = 6900;
        Assert.Null(playback.Check().Intent);
        Assert.True(playback.Tracking!.Releasing);
        Assert.True(playback.Finish(id, "settled", true, true));
        Assert.Equal("completed", Assert.Single(ends).Outcome);
    }

    private sealed class Clock : TimeProvider
    {
        public long Milliseconds { get; set; }
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Fact]
    public async Task AcknowledgedOrInterruptedRequestConsumesOneTurn()
    {
        var playback = new PersonalExpressionPlayback(animation);
        var first = playback.StartAsync("turn", new("greet_proactive"), _ => null, CancellationToken.None);
        playback.Stop("preempted");
        Assert.Equal("interrupted", (await first).Outcome);
        var duplicate = await playback.StartAsync("turn", new("thinking"), _ => null, CancellationToken.None);
        Assert.Equal("already_used", duplicate.Reason);
        Assert.Null(animation.Snapshot.Intent);
    }
}
