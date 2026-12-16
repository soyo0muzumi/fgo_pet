using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public class PersonalRoutineTests
{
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
