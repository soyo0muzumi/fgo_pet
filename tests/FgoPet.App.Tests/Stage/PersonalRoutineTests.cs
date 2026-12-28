using System.IO;
using FgoPet.App.Stage;
using FgoPet.Kernel.Companion;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public class PersonalRoutineTests
{
    [Fact]
    public void AnInvitationNeedsItsOwnVisiblePreviewBeforeEitherDeliveryPathCanSaySpoken()
    {
        var gate = new ProactiveGateCoordinator(TimeProvider.System, TimeSpan.Zero);
        var item = new StageProactiveProposal("one", "role", "test", 60);
        var approval = gate.Propose(item, new());
        var direct = Assert.Single(approval.Acknowledgements);
        var receipt = new PersonalInvitationPlayback();
        Assert.Equal("spoken", direct.Outcome); // legacy gate semantics
        Assert.Equal("expired", receipt.Project(direct).Outcome); // silent journal only
        receipt.Begin(item);
        var id = Assert.IsType<string>(receipt.Ticket);
        Assert.Equal(32, id.Length);
        Assert.Equal("queued_cue", receipt.Project(direct).Outcome);
        Assert.False(receipt.Observe("other", "visible", false));
        Assert.False(receipt.Observe(id, "held", true));
        Assert.False(receipt.Observe(id, "read", false));
        var repeated = gate.Propose(item, new());
        Assert.Null(repeated.Deliver);
        Assert.Equal("queued_cue", receipt.Project(Assert.Single(repeated.Acknowledgements)).Outcome);
        Assert.True(receipt.Observe(id, "visible", false));
        Assert.True(receipt.Shown);
        Assert.False(receipt.Held);
        Assert.False(receipt.Observe(id, "visible", false));
        Assert.Equal("spoken", receipt.Project(direct).Outcome);
        Assert.False(receipt.Observe(id, "held", false));
        Assert.True(receipt.Observe(id, "held", true));
        Assert.True(receipt.Held);
        Assert.False(receipt.Observe(id, "held", true));
        Assert.Null(receipt.End());
        Assert.Null(receipt.Ticket);
        Assert.Equal("spoken", receipt.Project(direct).Outcome);
        Assert.Equal("ignored", receipt.Project(gate.Dismiss("one")!).Outcome);
    }

    [Fact]
    public void UnseenInvitationExpiresWithoutDismissalAndDelayedPaintCannotReviveIt()
    {
        var gate = new ProactiveGateCoordinator(TimeProvider.System, TimeSpan.Zero);
        var item = new StageProactiveProposal("queued", "role", "test", 60);
        var receipt = new PersonalInvitationPlayback();
        var queue = Assert.Single(gate.Propose(item, new(RecentInput: true)).Acknowledgements);
        Assert.Equal("queued_cue", receipt.Project(queue).Outcome);
        var direct = Assert.Single(gate.Evaluate(new()).Acknowledgements);
        receipt.Begin(item);
        var first = receipt.Ticket!;
        Assert.Equal("queued_cue", receipt.Project(direct).Outcome);
        Assert.Equal("expired", receipt.End()?.Outcome);
        Assert.Null(receipt.End());
        Assert.Equal("expired", receipt.Project(direct).Outcome);
        receipt.Begin(item with { ProactiveId = "next" });
        Assert.False(receipt.Observe(first, "visible", true));
        Assert.False(receipt.Shown);
        Assert.False(receipt.Held);
        var second = receipt.Ticket!;
        Assert.True(receipt.Observe(second, "visible", false));
        Assert.Null(receipt.End()); // opening before pickup is a valid selection
        Assert.False(receipt.Observe(second, "held", true));
        var delivered = new StageProactiveAcknowledgement("next", "spoken");
        Assert.Equal("spoken", receipt.Project(delivered).Outcome);
        receipt.Reset();
        Assert.Equal("expired", receipt.Project(delivered).Outcome);
    }

    [Fact]
    public void ReadingBubblePreviewsTheQuestionAndKeepsTheFullLetter()
    {
        const string question = "如果手腕已经到位，手肘却朝外翻，先看哪一项合适呢？";
        const string full = "前辈，关于「Blender 反向运动学」，链长影响参与的骨骼，极向目标影响关节弯曲的方向。\n\n" + question;
        var proposal = new StageProactiveProposal("id", "role", full, 1800, "followup_2026-12-25");
        Assert.Equal(question, StageProactiveRoutes.BubblePreview(proposal, personal: true));
        Assert.Equal(full, proposal.Text);
        Assert.Equal(full, StageProactiveRoutes.BubblePreview(proposal, personal: false));
        Assert.Equal(full, StageProactiveRoutes.BubblePreview(proposal with { TopicRefId = null }, personal: true));
        Assert.Equal("普通邀请", StageProactiveRoutes.BubblePreview(proposal with { Text = "普通邀请" }, personal: true));
        Assert.Null(StageProactiveRoutes.BubblePreview(null, personal: true));
    }

    [Fact]
    public void ExistingSettingsKeepSearchOffAndPersistExplicitChoices()
    {
        var folder = Directory.CreateTempSubdirectory("mash-routine-");
        var file = Path.Combine(folder.FullName, "stage-r4-preferences.json");
        File.WriteAllText(file, """{"scale":75}""");
        var store = new StageR4PreferenceStore(folder.FullName);
        Assert.False(store.Current.TopicSearch);
        Assert.True(store.Current.DailyNotes && store.Current.WeeklyReview);
        Assert.Equal(4, store.Current.InvitationLimit);
        Assert.False(store.TryUpdate(p => p with { InvitationLimit = 7 }));
        Assert.True(store.TryUpdate(p => p with { InvitationLimit = 2, TopicSearch = true, DailyNotes = false }));
        var restored = new StageR4PreferenceStore(folder.FullName).Current;
        Assert.True(restored.TopicSearch);
        Assert.True(restored.SearchSince > 0);
        Assert.False(restored.DailyNotes);
        Assert.Equal(75, restored.Scale);
        Assert.Equal(2, restored.InvitationLimit);
        Assert.True(store.TryUpdate(p => p with { RoutinePaused = true }));
        Assert.True(new StageR4PreferenceStore(folder.FullName).Current.RoutinePaused);
        Assert.True(store.TryUpdate(p => p with { RoutinePaused = false }));
        Assert.True(store.Current.WeeklySince > 0);
    }

    [Fact]
    public void UsageShowsOnlySevenLocalDaysAndRejectsOtherPaths()
    {
        var folder = Directory.CreateTempSubdirectory("mash-stats-");
        var data = folder.CreateSubdirectory("mash-data").CreateSubdirectory("official.mash");
        File.WriteAllText(Path.Combine(data.FullName, "routine.json"), """
            {"2026-12-06_morning":{"attempts":1,"calls":2,"status":"saved"},
             "2026-12-07_interest":{"attempts":2,"calls":3,"status":"saved"},
             "2026-12-13_week":{"attempts":1,"calls":0,"status":"empty"},
             "2026-12-13_followup":{"status":"skipped"}}
            """);
        var today = new DateOnly(2026, 12, 13);
        Assert.Equal(new PersonalRoutineUsage(2, 3, 1, 0),
            PersonalRoutineUsage.Read(folder.FullName, "official.mash", today));
        Assert.Null(PersonalRoutineUsage.Read(folder.FullName, "..", today));
        Assert.Null(PersonalRoutineUsage.Read(folder.FullName, "x/y", today));
    }

    [Theory]
    [InlineData(23, 29, false)]
    [InlineData(23, 30, true)]
    [InlineData(7, 59, true)]
    [InlineData(8, 0, false)]
    public void QuietHoursCrossMidnight(int hour, int minute, bool quiet) =>
        Assert.Equal(quiet, StageProactiveRoutes.DefaultQuiet(new TimeOnly(hour, minute)));
}
