using System.IO;
using FgoPet.App.Stage;
using Xunit;

namespace FgoPet.App.Tests.Stage;

public sealed class StageR4TipsTests
{
    [Fact]
    public void Whitelist_validates_known_ids_and_rejects_unknown_or_duplicate_lists()
    {
        foreach (var id in StageR4Tips.AllIds)
            Assert.True(StageR4Tips.IsValidId(id));

        Assert.False(StageR4Tips.IsValidId(null));
        Assert.False(StageR4Tips.IsValidId(""));
        Assert.False(StageR4Tips.IsValidId("unknown.tip"));

        Assert.True(StageR4Tips.IsValidSeenList(null));
        Assert.True(StageR4Tips.IsValidSeenList(["drawer.first", "focus.shutter"]));
        Assert.False(StageR4Tips.IsValidSeenList(["drawer.first", "drawer.first"]));
        Assert.False(StageR4Tips.IsValidSeenList(["drawer.first", "bad.tip"]));
        Assert.False(StageR4Tips.IsValidSeenList(Enumerable.Repeat("drawer.first", 33).ToArray()));

        Assert.Equal(new[] { "drawer.first", "todo.quick" },
            StageR4Tips.AddSeen(StageR4Tips.AddSeen(["drawer.first"], "drawer.first"), "todo.quick"));
    }

    [Fact]
    public void Preference_store_persists_seen_tips_and_reads_legacy_preferences_without_field()
    {
        var root = Directory.CreateTempSubdirectory("fgopet-r4-tips-prefs-").FullName;
        try
        {
            var path = Path.Combine(root, "stage-r4-preferences.json");
            File.WriteAllText(path, """{"proactiveRemind":"silent","dockSide":"right","theme":"dark","petTop":true,"propTop":false,"fold":false,"scale":75,"voiceEnabled":true}""");

            var legacyStore = new StageR4PreferenceStore(root);
            Assert.Null(legacyStore.Current.SeenTips);
            Assert.Equal("right", legacyStore.Current.DockSide);

            Assert.True(legacyStore.TryUpdate(current => current with { SeenTips = StageR4Tips.AddSeen(current.SeenTips, "todo.quick") }));
            Assert.False(legacyStore.TryUpdate(current => current with { SeenTips = ["invalid.id"] }));

            var reloaded = new StageR4PreferenceStore(root);
            Assert.Equal(new[] { "todo.quick" }, reloaded.Current.SeenTips);
            Assert.Equal(40d, reloaded.Current.DrawerTopDip);

            Assert.True(reloaded.TryUpdate(current => current with { DrawerTopDip = 180 }));
            Assert.False(reloaded.TryUpdate(current => current with { DrawerTopDip = -5 }));
            Assert.False(reloaded.TryUpdate(current => current with { DrawerTopDip = double.NaN }));
            Assert.Equal(180d, new StageR4PreferenceStore(root).Current.DrawerTopDip);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void Coordinator_enforces_single_active_tip_suppression_manual_bypass_and_reset()
    {
        var coordinator = new StageR4TipCoordinator();

        // Seen blocks auto trigger.
        Assert.False(coordinator.TryAcquire("todo", "todo.quick", manual: false, alreadySeen: true, suppressed: false,
            out _, out _, out var seenReason));
        Assert.Equal("seen", seenReason);

        // Suppressed blocks auto trigger.
        Assert.False(coordinator.TryAcquire("todo", "todo.quick", manual: false, alreadySeen: false, suppressed: true,
            out _, out _, out var suppressedReason));
        Assert.Equal("suppressed", suppressedReason);

        // First surface acquires cleanly.
        Assert.True(coordinator.TryAcquire("todo", "todo.quick", manual: false, alreadySeen: false, suppressed: false,
            out var displacedSurface, out var displacedTip, out var shownReason));
        Assert.Equal("shown", shownReason);
        Assert.Null(displacedSurface);
        Assert.Null(displacedTip);
        Assert.Equal(("todo", "todo.quick"), coordinator.Active);

        // Same surface cannot auto-overwrite active tip.
        Assert.False(coordinator.TryAcquire("todo", "todo.undo", manual: false, alreadySeen: false, suppressed: false,
            out _, out _, out var sameSurfaceReason));
        Assert.Equal("active", sameSurfaceReason);

        // Another surface displaces the previous active tip.
        Assert.True(coordinator.TryAcquire("journal", "journal.memo", manual: false, alreadySeen: false, suppressed: false,
            out displacedSurface, out displacedTip, out _));
        Assert.Equal("todo", displacedSurface);
        Assert.Equal("todo.quick", displacedTip);
        Assert.Equal(("journal", "journal.memo"), coordinator.Active);

        // Manual trigger bypasses seen, suppressed, and same-surface active checks.
        Assert.True(coordinator.TryAcquire("journal", "journal.memo", manual: true, alreadySeen: true, suppressed: true,
            out displacedSurface, out displacedTip, out _));
        Assert.Null(displacedSurface);

        // Release ignores mismatched surface/id and clears on match.
        Assert.False(coordinator.Release("todo", "todo.quick"));
        Assert.False(coordinator.Release("journal", "todo.quick"));
        Assert.True(coordinator.Release("journal", "journal.memo"));
        Assert.Null(coordinator.Active);

        Assert.True(coordinator.TryAcquire("focus", "focus.shutter", manual: false, alreadySeen: false, suppressed: false,
            out _, out _, out _));
        Assert.Equal(("focus", "focus.shutter"), coordinator.Reset());
        Assert.Null(coordinator.Active);
    }
}
