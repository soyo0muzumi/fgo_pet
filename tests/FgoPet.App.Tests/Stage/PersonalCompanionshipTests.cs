using FgoPet.App.Stage;
using FgoPet.App.Runtime;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class PersonalCompanionshipTests
{
    private readonly PersonalCompanionship session = new();

    [Fact]
    public void OnlyVerifiedContinuousIdleProgressesToOneNapThenSittingAndSleep()
    {
        var rest = new StageRestCycle();
        for (int i = 0; i <= 900; i++)
        {
            rest.Update(TimeSpan.FromSeconds(i), true, false);
            Assert.Equal(i switch
            {
                < 300 => RestGoal.Stand, < 321 => RestGoal.Nap, < 600 => RestGoal.Stand,
                < 900 => RestGoal.Seat, _ => RestGoal.Sleep
            }, rest.Goal);
        }
        rest.Update(TimeSpan.FromSeconds(901), false, false);
        Assert.Equal(RestGoal.Stand, rest.Goal);
        for (int i = 902; i < 1800; i++) rest.Update(TimeSpan.FromSeconds(i), true, false);
        rest.Update(TimeSpan.FromSeconds(1809), true, false);
        Assert.Equal(RestGoal.Stand, rest.Goal);
        for (int i = 1810; i < 2790; i++) rest.Update(TimeSpan.FromSeconds(i), true, i % 30 == 0);
        Assert.Equal(RestGoal.Stand, rest.Goal);
    }

    [Fact]
    public void BriefActivitySettlesAgainAndRepeatedContactOrContinuousInputWakes()
    {
        var rest = new StageRestCycle();
        void Step(int second, bool active = false) => rest.Update(TimeSpan.FromSeconds(second), true, active);
        for (int i = 0; i <= 900; i++) Step(i);
        Step(901,true);
        Step(902,true);
        Assert.Equal(RestGoal.Peek, rest.Goal);
        for (int i = 903; i < 909; i++) Step(i);
        Assert.Equal(RestGoal.Sleep, rest.Goal);
        rest.Touch();
        Assert.Equal(RestGoal.Peek, rest.Goal);
        rest.Touch();
        Assert.Equal(RestGoal.Stand, rest.Goal);
        Assert.True(rest.GreetOnWake);
        for (int i = 909; i <= 1810; i++) Step(i);
        Assert.Equal(RestGoal.Sleep, rest.Goal);
        for (int i = 1811; i <= 1815; i++) Step(i,true);
        Assert.Equal(RestGoal.Stand, rest.Goal);
        Assert.False(rest.GreetOnWake);
    }

    private string Daily(int ms, bool busy=false, string action="idle", PersonalLetterState letter=default) =>
        session.Project(TimeSpan.FromMilliseconds(ms), action, false, busy, false, false, false, letter, daily:true);

    [Fact]
    public void QuickTurnSkipsTheLiftAndCompletionNodsOnce()
    {
        session.BeginTurn(TimeSpan.Zero);
        Assert.Equal("sit", Daily(0, true));
        Assert.False(session.AllowFidgets);
        Assert.Equal("sit", Daily(599, true));
        session.Completed(TimeSpan.FromMilliseconds(599), daily:true);
        Assert.Equal("nod", Daily(600));
        Assert.Equal("nod", Daily(2600));
        Assert.Equal("nod", Daily(4598));
        Assert.Equal("sit", Daily(4599));
        session.BeginTurn(TimeSpan.FromSeconds(5));
        Assert.Equal("thinking", Daily(5600, true));
        Assert.Equal("nod", Daily(5700, true, "nod"));
        session.Completed(TimeSpan.FromSeconds(6), daily:true);
        Assert.Equal("sit", Daily(6100));
    }

    [Fact]
    public void AcknowledgementYieldsToAnEnvelopeAndNeverReplaysAfterContact()
    {
        session.BeginTurn(TimeSpan.Zero);
        Assert.Equal("thinking", Daily(650, true));
        session.Completed(TimeSpan.FromSeconds(1), daily:true);
        Assert.Equal("holding_letter", Daily(1000, letter:PersonalLetterState.Report));
        Assert.Equal("sit", Daily(1200));
        session.BeginTurn(TimeSpan.FromSeconds(2));
        session.Completed(TimeSpan.FromMilliseconds(2250), daily:true);
        Assert.Equal("nod", Daily(2251));
        Assert.Equal("head_pat", Daily(2350, action:"head_pat"));
        Assert.Equal("sit", Daily(2900));
    }

    [Fact]
    public void MatchingConnectionDetailsCannotResumeTheOldSession()
    {
        var adapter = new StageAdapterConnection("hermes-mash", "Mash", "1", "hermes", StageAdapterTier.L3,
            new(true, true, true, true, null, true, true, true, true, null), null, null);
        var role = new ActiveRoleState("official.mash", "standing", "1", "mash");
        var owner = new PersonalActivityOwner(role, adapter);
        Assert.True(owner.Matches(role, adapter));
        Assert.False(owner.Matches(role, adapter with { }));
        Assert.False(owner.Matches(role with { AppearanceId = "other" }, adapter));
        Assert.False(owner.Matches(role with { PackageVersion = "2" }, adapter));
        Assert.False(owner.Matches(role, null));
        Assert.False(default(PersonalActivityOwner).Matches(null, null));

        var end = new PersonalExpressionEnd("nod", null, "completed", "settled", true, null);
        var recent = new PersonalExpressionNote(owner, "letter", end, TimeSpan.FromSeconds(10));
        Assert.Same(end, recent.For(role, adapter, "letter", TimeSpan.FromSeconds(45)));
        Assert.Null(recent.For(role, adapter with { }, "letter", TimeSpan.FromSeconds(11)));
        Assert.Null(recent.For(role with { PackageVersion = "2" }, adapter, "letter", TimeSpan.FromSeconds(11)));
        Assert.Null(recent.For(role, adapter, "other", TimeSpan.FromSeconds(11)));
        Assert.Null(recent.For(role, adapter, "letter", TimeSpan.FromSeconds(9)));
        Assert.Null(recent.For(role, adapter, "letter", TimeSpan.FromSeconds(101)));
    }

    [Fact]
    public void DeliberateExpressionsAndRapidRepliesDoNotQueueExtraNods()
    {
        session.BeginTurn(TimeSpan.Zero);
        Assert.Equal("thinking", Daily(800, true));
        session.Completed(TimeSpan.FromSeconds(1), daily:true, expressed:true);
        Assert.Equal("sit", Daily(1001));
        session.BeginTurn(TimeSpan.FromSeconds(2));
        session.Completed(TimeSpan.FromSeconds(3), daily:true);
        Assert.Equal("nod", Daily(3000));
        Assert.Equal("nod", Daily(4900));
        Assert.Equal("nod", Daily(6800));
        Assert.Equal("sit", Daily(7000));
        session.BeginTurn(TimeSpan.FromSeconds(8));
        session.Completed(TimeSpan.FromSeconds(9), daily:true);
        Assert.Equal("sit", Daily(9000));
        for (var t = 10000; t <= 39000; t += 1000) Assert.Equal("sit", Daily(t));
        session.BeginTurn(TimeSpan.FromSeconds(39));
        session.Completed(TimeSpan.FromSeconds(40), daily:true);
        Assert.Equal("nod", Daily(40000));
    }

    [Fact]
    public void ALongReplyDoesNotRaiseTheHandAgainAfterADeliberateGreeting()
    {
        session.BeginTurn(TimeSpan.Zero);
        var now = TimeSpan.FromSeconds(1);
        Assert.Equal("sit", session.Project(now, "idle", false, true, false, false, false,
            daily:true, acknowledged:true));
        Assert.False(session.AllowFidgets);
        Assert.Equal("head_pat", session.Project(now, "head_pat", false, true, false, false, false,
            daily:true, acknowledged:true));
    }
    private string At(int seconds, string action = "idle", bool focus = false, bool busy = false,
        bool quiet = false, bool hidden = false, bool reduced = false, PersonalLetterState letter = default,
        bool input = false) =>
        session.Project(TimeSpan.FromSeconds(seconds), action, focus, busy, quiet, hidden, reduced, letter, input);

    [Fact]
    public void ReportWaitsBeyondSemanticTtlAndTracksCurrentSourceAcrossInterruptions()
    {
        for (var i = 0; i < 10; i++)
            Assert.Equal("holding_letter", At(i, busy: true, letter: PersonalLetterState.Report));
        Assert.Equal("dragged", At(10, "dragged", busy: true, letter: PersonalLetterState.Report));
        Assert.Equal("land", At(11, "land", busy: true, letter: PersonalLetterState.Report));
        Assert.Equal("holding_letter", At(12, busy: true, letter: PersonalLetterState.Report));
        Assert.Equal("sit", At(13, busy: true, letter: PersonalLetterState.Waiting));
        Assert.False(session.AllowFidgets);
        Assert.Equal("thinking", At(14, busy: true));
        Assert.Equal("poke_cheek", At(15, "poke_cheek", letter: PersonalLetterState.Invitation));
        Assert.Equal("sit", At(16));
    }

    [Fact]
    public void ThinkingOnlyResumesWhileTheTurnIsStillActive()
    {
        for (var i = 0; i < 60; i++)
            Assert.Equal("thinking", At(i, busy: true));
        Assert.Equal("head_pat", At(60, "head_pat", busy: true));
        Assert.Equal("thinking", At(61, busy: true));
        Assert.Equal("dragged", At(62, "dragged", busy: true));
        session.Completed(TimeSpan.FromSeconds(62));
        Assert.Equal("land", At(63, "land"));
        Assert.Equal("sit", At(64));
        Assert.Equal("sit", At(65, quiet: true, busy: true));
        Assert.Equal("sit", At(66, reduced: true, busy: true));
        Assert.Equal("thinking", At(67, busy: true));
    }

    [Fact]
    public void TopicOpeningRunsOnceAndOnlyForAnEligibleInvitation()
    {
        var offer = new StageLetterOffer();
        var topic = new StageProactiveProposal("p", "r", "preview", 30, "topic", "thinking", "serious");
        string? At(int ms, StageProactiveProposal? item, bool ready = true) =>
            offer.Opening(item, TimeSpan.FromMilliseconds(ms), ready);
        Assert.Null(At(0, topic with { TopicRefId = null }));
        Assert.Null(At(0, topic with { ActionId = "present_prop" }));
        Assert.Null(At(0, topic with { Emotion = null }));
        Assert.Null(At(0, topic with { Emotion = "invalid" }));
        Assert.Equal("thinking", At(0, topic));
        Assert.Equal("sit", At(2700, topic));
        Assert.Null(At(5500, topic));
        Assert.True(offer.Update(topic, true));
        Assert.Null(At(5900, topic));
        Assert.False(offer.Update(topic, true));
        var next = topic with { ActionId = "nod" };
        Assert.Equal("nod", At(6500, next));
        Assert.Null(At(6700, next, false));
        Assert.Null(At(6900, next));
        var early = topic with { ActionId = "greet_proactive" };
        Assert.Equal("greet_proactive", At(7500, early));
        Assert.Null(At(7600, null));
        var muted = topic with { ProactiveId = "muted" };
        Assert.Null(At(8000, muted, false));
        Assert.Null(At(8100, muted));
    }

    [Fact]
    public void LetterReceiptFollowsTheVisibleItemAndSurvivesOnlyPhysicalPauses()
    {
        var offer = new StageLetterOffer();
        var first = new object();
        var second = new object();
        Assert.True(offer.Update(first, true));
        Assert.False(offer.Update(first, true));
        Assert.False(offer.Update(first, false));
        Assert.False(offer.Update(first, true));
        Assert.True(offer.Resume);
        Assert.False(offer.Update(second, true));
        offer.Opened(first);
        Assert.False(offer.Update(second, true));
        Assert.False(offer.Release);
        offer.Opened(second);
        Assert.False(offer.Update(null, false));
        Assert.True(offer.Release);
        Assert.False(offer.Update(null, false));
        Assert.False(offer.Release);
        Assert.True(offer.Update(first, true));
        offer.Update(first, false);
        offer.Opened(first);
        offer.Update(null, false);
        Assert.False(offer.Release);
    }

    [Fact]
    public void OnlyOpeningAnUninterruptedInvitationCanRequestOneRelease()
    {
        At(0, letter: PersonalLetterState.Invitation);
        session.InvitationOpened();
        Assert.Equal("sit", At(1));
        Assert.True(session.ReleaseLetter);
        At(2);
        Assert.False(session.ReleaseLetter);
        At(3, letter: PersonalLetterState.Report);
        session.InvitationOpened();
        At(4);
        Assert.False(session.ReleaseLetter);
        At(5, letter: PersonalLetterState.Invitation);
        At(6);
        Assert.False(session.ReleaseLetter);
        At(7, letter: PersonalLetterState.Invitation);
        session.InvitationOpened();
        At(8, "dragged");
        At(9);
        Assert.False(session.ReleaseLetter);
    }

    [Fact]
    public void FiveIdleMinutesSettleStandingRestAndFreshInputWakesWithoutGreeting()
    {
        for (var i = 0; i < 300; i++) At(i);
        Assert.True(session.AllowFidgets);
        Assert.Equal("sit", At(300));
        Assert.True(session.Resting);
        Assert.False(session.AllowFidgets);
        Assert.Equal("sit", At(301, input: true));
        Assert.False(session.Resting);
        Assert.True(session.AllowFidgets);
        for (var i = 302; i <= 601; i++) At(i);
        Assert.True(session.Resting);
        Assert.Equal("thinking", At(602, busy: true));
        Assert.False(session.Resting);
        Assert.False(session.AllowFidgets);
        Assert.Equal("sit", At(603, focus: true));
        Assert.False(session.AllowFidgets);
        At(604, reduced: true);
        Assert.False(session.AllowFidgets);
        At(605, quiet: true);
        Assert.False(session.AllowFidgets);
        At(7200);
        Assert.False(session.Resting);
    }

    [Fact]
    public void HiddenOrReplacedContextCannotReplayAReleaseOrAcknowledgement()
    {
        At(0, letter: PersonalLetterState.Invitation);
        session.InvitationOpened();
        At(1, hidden: true);
        Assert.False(session.ReleaseLetter);
        session.Completed(TimeSpan.FromSeconds(1));
        session.Reset();
        Assert.Equal("sit", At(2));
        Assert.False(session.ReleaseLetter);
    }

    [Fact]
    public void IdleAndFocusStayStandingAcrossOldReadingIntervals()
    {
        for (var i = 0; i <= 2400; i++)
            Assert.Equal("sit", At(i, focus: i is >= 600 and < 1800));
        Assert.Equal("sit", At(2401, focus: true, busy: true));
        Assert.Equal("thinking", At(2402, busy: true));
        Assert.Equal("sit", At(2403));
    }

    [Theory]
    [InlineData("reading")]
    [InlineData("sleep")]
    [InlineData("write_journal")]
    public void SeatedActivitiesFallbackToStanding(string action)
    {
        Assert.Equal("sit", At(0, action));
        Assert.Equal("sit", At(1, action, focus: true));
    }

    [Theory]
    [InlineData("dragged")]
    [InlineData("land")]
    [InlineData("head_pat")]
    [InlineData("poke_cheek")]
    [InlineData("react_touch")]
    public void PhysicalInteractionDuringFocusReturnsToStanding(string action)
    {
        Assert.Equal(action, At(0, action, focus: true));
        Assert.Equal("sit", At(1, focus: true));
        Assert.Equal("sit", At(2));
    }

    [Fact]
    public void ResumeNeverReplaysLongGapsOrDeferredCompletion()
    {
        At(0);
        Assert.Equal("sit", At(7200));
        session.Completed(TimeSpan.FromSeconds(7200));
        Assert.Equal("greet_ack", At(7201));
        Assert.Equal("dragged", At(7201, "dragged"));
        Assert.Equal("sit", At(7201));
        session.Completed(TimeSpan.FromSeconds(7201));
        At(7201, hidden: true);
        Assert.Equal("sit", At(7202));
        Assert.Equal("sit", At(7203, "greet_proactive", quiet: true));
        Assert.Equal("sit", At(7204, focus: true, reduced: true));
        Assert.Equal("react_touch", At(7205, "react_touch", quiet: true));
        Assert.Equal("greet_ack", At(7206, "nod"));
        Assert.Equal("sit", At(7207, "nod", quiet: true));
    }

    [Theory]
    [InlineData(-2000, -300, 326, 545, -1920, 0)]
    [InlineData(-50, 900, 489, 818, -489, 262)]
    [InlineData(-1000, 40, 326, 545, -1000, 40)]
    [InlineData(-1, 0, 2000, 1200, -1920, 0)]
    public void ClampUsesPhysicalPixelsOnNegativeMonitor(int x, int y, int w, int h, int left, int top) =>
        Assert.Equal(new System.Drawing.Point(left, top),
            PersonalCompanionship.Clamp(x, y, w, h, new(-1920, 0, 1920, 1080)));
}
