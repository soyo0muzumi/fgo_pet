using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Presentation;
using Xunit;

namespace FgoPet.Core.Tests;

public sealed class StageCompanionTests
{
    [Fact]
    public void Profile_preserves_pending_corrections_over_restart_and_only_acknowledges_the_matching_id()
    {
        var root = Path.Combine(Path.GetTempPath(), "fgo-profile-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var clock = new FixtureClock();
            var store = new JsonCompanionProfileStore(root, clock);
            var initial = store.Read("official.mash");
            var correction = new CompanionMemoryCorrection("cor_01", "mem_01", "correct", "old",
                "new", clock.GetUtcNow(), "pending_sync");
            Assert.True(store.TrySave(initial with { MemoryCorrections = [correction] }, initial.Revision));
            Assert.False(store.TrySave(initial, initial.Revision));

            var reopened = new JsonCompanionProfileStore(root, clock);
            var pending = reopened.Read(initial.RoleId);
            Assert.Equal(1, pending.Revision);
            Assert.Equal(correction, Assert.Single(pending.MemoryCorrections));
            Assert.False(reopened.AcknowledgeCorrection(initial.RoleId, "other"));
            Assert.True(reopened.AcknowledgeCorrection(initial.RoleId, correction.CorrectionId));
            Assert.True(reopened.AcknowledgeCorrection(initial.RoleId, correction.CorrectionId));
            var saved = reopened.Read(initial.RoleId);
            Assert.Equal(2, saved.Revision);
            Assert.Equal("synced", Assert.Single(saved.MemoryCorrections).SyncState);
            Assert.DoesNotContain("bondLevel", File.ReadAllText(Path.Combine(root, "profile", initial.RoleId,
                "relationship-profile.v1.json")));
            Assert.Throws<ArgumentException>(() => reopened.Read("../other"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Proactive_holds_one_cue_and_respects_fullscreen_even_when_the_cue_is_clicked()
    {
        var clock = new FixtureClock();
        var gate = new ProactiveGateCoordinator(clock, TimeSpan.FromMinutes(30));
        var fullScreen = new StageInterruptibility(FullScreen: true);
        var available = new StageInterruptibility();
        var old = new StageProactiveProposal("old", "official.mash", "old text", 30);
        var recent = new StageProactiveProposal("new", "official.mash", "new text", 30);
        Assert.Equal("queued_cue", Assert.Single(gate.Propose(old, fullScreen).Acknowledgements).Outcome);
        var replaced = gate.Propose(recent, fullScreen);
        Assert.Equal("new", replaced.Cue?.ProactiveId);
        Assert.Contains(replaced.Acknowledgements, ack => ack.ProactiveId == "old" && ack.Outcome == "expired");
        Assert.Null(gate.Evaluate(fullScreen, clicked: true).Deliver);
        Assert.Equal(recent, gate.Evaluate(available, clicked: true).Deliver);
        Assert.Equal("ignored", gate.Dismiss(recent.ProactiveId)?.Outcome);

        var expires = gate.Propose(new("expires", recent.RoleId, "text", 1), available);
        Assert.Equal("local_cooldown", Assert.Single(expires.Acknowledgements).Reason);
        clock.Now += TimeSpan.FromSeconds(2);
        var expired = gate.Evaluate(available);
        Assert.Null(expired.Cue);
        Assert.Equal("expired", Assert.Single(expired.Acknowledgements).Outcome);
    }

    [Fact]
    public void Local_physical_and_cue_priorities_preempt_semantic_actions_and_leave_idle_in_charge()
    {
        var clock = new FixtureClock();
        var coordinator = new StageAnimationCoordinator(clock);
        Assert.False(coordinator.TryPerform(new("blink")));
        Assert.True(coordinator.TryPerform(new("write_journal", "happy")));
        Assert.False(coordinator.TryPerform(new("write_journal")));
        Assert.Equal(StageAnimationPriority.Semantic, coordinator.Snapshot.Priority);

        coordinator.SetPhysicalInteraction("dragged");
        coordinator.SetCue("pending_cue");
        Assert.False(coordinator.TryPerform(new("thinking")));
        Assert.Equal("dragged", coordinator.Snapshot.ActionId);
        coordinator.SetPhysicalInteraction(null);
        Assert.Equal("pending_cue", coordinator.Snapshot.ActionId);

        coordinator.SetCue(null);
        coordinator.SetMouthLevel(.4);
        Assert.Equal(StageAnimationPriority.Speech, coordinator.Snapshot.Priority);
        Assert.Equal(.4, coordinator.Snapshot.MouthLevel);
        coordinator.SetMouthLevel(null);
        Assert.Equal(StageAnimationPriority.Idle, coordinator.Snapshot.Priority);
        coordinator.SetLocalAction("greet_proactive");
        Assert.Equal("greet_proactive", coordinator.Snapshot.ActionId);
        coordinator.SetLocalAction("greet_ack");
        Assert.Equal("greet_ack", coordinator.Snapshot.ActionId);
        coordinator.SetLocalAction("greet_exit");
        Assert.Equal("greet_exit", coordinator.Snapshot.ActionId);
        foreach (var interactionAction in new[] { "head_pat", "poke_cheek", "react_hand", "react_leg", "peek_side", "stretch_yawn", "idle_tidy", "land_dizzy" })
        {
            coordinator.SetLocalAction(interactionAction);
            Assert.Equal(interactionAction, coordinator.Snapshot.ActionId);
        }
        coordinator.SetLocalAction(null);
        clock.Now += TimeSpan.FromSeconds(4);
        Assert.True(coordinator.TryPerform(new("thinking")));
        clock.Now += TimeSpan.FromSeconds(4);
        Assert.Equal(StageAnimationPriority.Idle, coordinator.Snapshot.Priority);
    }

    private sealed class FixtureClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.UtcTicks;
    }
}
