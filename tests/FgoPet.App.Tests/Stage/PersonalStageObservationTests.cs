using System.Text.Json;
using FgoPet.App.Stage;
using FgoPet.StageRpc;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class PersonalStageObservationTests
{
    private static PersonalStageObservation Observe(string action, bool invitation = false,
        bool pending = false, bool focus = false, bool quiet = false, bool reduced = false,
        bool handoff = false, string emotion = "neutral") =>
        PersonalStageObservation.Describe("official.mash.paladin", 1234, action, emotion,
            invitation, pending, focus, quiet, reduced, handoff,
            ["thinking", "greet_proactive", "nod", "write_journal", "present_prop", "raw"],
            ["sit", "greeting", "thinking"]);

    [Fact]
    public void RestDoesNotAdvertiseAStandingPoseOrOfferGestures()
    {
        var state = Observe("resting");
        Assert.Equal("rest", state.Reason);
        Assert.Equal("busy", state.Availability);
        Assert.Equal("unknown", state.Posture);
        Assert.Empty(state.SupportedActions);
    }

    [Fact]
    public void ARealNodIsAnAcknowledgementAndRequiresBothDeclarations()
    {
        Assert.Equal("acknowledging", Observe("nod").Activity);
        Assert.Equal(new[] {"nod"}, PersonalStageObservation.MappedActions(["nod"], ["nod"]));
        Assert.Empty(PersonalStageObservation.MappedActions(["nod"], ["greeting"]));
    }

    [Fact]
    public void SemanticPresentationCannotSubstituteForAnIncomingLetter()
    {
        Assert.Equal(new[] {"present_prop"}, PersonalStageObservation.MappedActions(["present_prop"], ["holding_letter"]));
        Assert.Empty(PersonalStageObservation.MappedActions(["present_prop"], ["letter_enter","holding_letter","letter_exit"]));
    }

    [Fact]
    public void LegacySitMeansStandingAndOnlyRealSemanticClipsAreOffered()
    {
        var obs = Observe("sit", emotion: "happy");
        Assert.Equal("standing", obs.Posture);
        Assert.Equal("idle", obs.Activity);
        Assert.Equal("happy", obs.Emotion);
        Assert.Equal("idle", obs.Availability);
        Assert.Equal(new[] { "greet_proactive", "thinking" }, obs.SupportedActions);
        var sparse = PersonalStageObservation.Describe("official.mash", 1234, "sit", "neutral",
            false, false, false, false, false, false, ["greet_proactive"], ["thinking"]);
        Assert.Empty(sparse.SupportedActions);
    }

    [Fact]
    public void HoldingLetterIsNotProofOfDeliveryOrApproval()
    {
        var invite = Observe("holding_letter", invitation: true);
        Assert.Equal("invitation", invite.Reason);
        Assert.Equal("holding_letter", invite.Activity);
        Assert.Equal("awaiting_input", Observe("holding_letter", pending: true).Reason);
        Assert.Equal("invitation", Observe("holding_letter", invitation: true, pending: true).Reason);
        Assert.Empty(invite.SupportedActions);
        Assert.Equal("unknown", Observe("holding_letter").Reason);
    }

    [Fact]
    public void WaitingForInputWithoutAnEnvelopeDoesNotLookLikeIdleOrThinking()
    {
        var waiting = Observe("sit", pending: true);
        Assert.Equal("waiting", waiting.Activity);
        Assert.Equal("awaiting_input", waiting.Reason);
        Assert.Equal("busy", waiting.Availability);
        Assert.Empty(waiting.SupportedActions);
        Assert.Equal("interaction", Observe("head_pat", pending: true).Reason);
    }

    [Fact]
    public void PhysicalInteractionOverridesTheInvitationUntilRelease()
    {
        var drag = Observe("dragged", invitation: true);
        Assert.Equal("held", drag.Posture);
        Assert.Equal("interaction", drag.Reason);
        Assert.Empty(drag.SupportedActions);
        Assert.Equal("landing", Observe("land", invitation: true).Activity);
        Assert.Equal("invitation", Observe("holding_letter", invitation: true).Reason);
        Assert.Equal("receiving", Observe("sit", handoff: true).Activity);
    }

    [Fact]
    public void RestrictionsAndUnrecognizedStatesNeverOfferActions()
    {
        Assert.Equal("focus", Observe("sit", focus: true).Availability);
        Assert.Equal("quiet", Observe("sit", quiet: true).Availability);
        Assert.Equal("reduced", Observe("sit", reduced: true).Availability);
        foreach (var observation in new[] { Observe("sit", focus: true), Observe("sit", quiet: true),
            Observe("sit", reduced: true), Observe("thinking"), Observe("sit", pending: true),
            Observe("raw_untrusted", emotion: "raw_untrusted") })
        {
            Assert.Empty(observation.SupportedActions);
            Assert.DoesNotContain("raw_untrusted", JsonSerializer.Serialize(observation));
        }
    }

    [Fact]
    public void InvitationSelectionIsScopedToItsLetterRoleConnectionAndTime()
    {
        var caps = new StageAdapterCapabilities(true, true, true, true, null, true, true, true, true, null);
        var session = new StageAdapterConnection("hermes-mash", "Mash", "1", "hermes", StageAdapterTier.L3, caps, null, null);
        var selection = new PersonalInvitationSelection("official.mash", "letter", session, TimeSpan.FromSeconds(10));
        var send = TimeSpan.FromSeconds(11);
        Assert.True(selection.Matches("official.mash", "letter", session, send));
        Assert.False(selection.Matches("official.mash", "other", session, send));
        Assert.False(selection.Matches("other", "letter", session, send));
        Assert.False(selection.Matches("official.mash", "letter", session with { }, send));
        Assert.False(selection.Matches("official.mash", "letter", session, TimeSpan.FromMinutes(6)));
    }

    [Fact]
    public void StaleRoleChannelAndNonPersonalAdaptersGetNoSnapshot()
    {
        var caps = new StageAdapterCapabilities(true, true, true, true, null, true, true, true, true, null);
        var target = new StageAdapterConnection("hermes-mash", "Mash", "1", "hermes", StageAdapterTier.L3, caps, null, null);
        bool Allowed(StageAdapterConnection current, string role = "official.mash", int age = 10) =>
            PersonalStageObservation.CanSend(current, target, role, "official.mash", TimeSpan.FromMilliseconds(age));
        Assert.True(Allowed(target));
        Assert.False(Allowed(target, "official.other"));
        Assert.False(Allowed(target, age: 4000));
        Assert.False(Allowed(target, age: -1));
        Assert.False(Allowed(target with { }));
        foreach (var other in new[] { target with { HarnessKind = "dsh" }, target with { Tier = StageAdapterTier.L2 },
            target with { AdapterId = "another" } })
            Assert.False(PersonalStageObservation.CanSend(other, other, "official.mash", "official.mash", TimeSpan.Zero));
    }
}
