using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class PersonalCompanionshipTests
{
    private readonly PersonalCompanionship session = new();
    private string At(int seconds, string action = "idle", bool focus = false, bool busy = false,
        bool quiet = false, bool hidden = false, bool reduced = false) =>
        session.Project(TimeSpan.FromSeconds(seconds), action, focus, busy, quiet, hidden, reduced);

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
