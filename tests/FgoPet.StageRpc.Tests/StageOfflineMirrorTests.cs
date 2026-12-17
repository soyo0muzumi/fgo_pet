using System.Text.Json;
using Xunit;

namespace FgoPet.StageRpc.Tests;

public sealed class StageOfflineMirrorTests : IDisposable
{
    private const string Role = "official.mash";
    private const string Channel = "main:official.mash";
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 6, 0, 0, TimeSpan.Zero);
    private readonly string root = Path.Combine(Path.GetTempPath(), "fgo-mirror-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Journal_seen_receipts_are_per_chapter_and_version_and_keep_legacy_progress()
    {
        var store = new StageOfflineMirrors(root);
        JsonElement Row(string id, string chapter, int minutes) => JsonSerializer.SerializeToElement(new
        {
            id, chapter, roleId = Role, title = "Fixture", bodyMarkdown = "Text", updatedAtUtc = Now.AddMinutes(minutes)
        });
        store.ReplaceJournal(Role, [Row("d", "diary", 0), Row("t", "topics", 0)]);
        File.WriteAllText(Path.Combine(root, "profile", Role, "journal-read.json"), JsonSerializer.Serialize(new { through = Now }));
        Assert.False(store.HasUnreadJournal(Role));
        store.ReplaceJournal(Role, [Row("d", "diary", 1), Row("t", "topics", 2), Row("week_2026-12-11", "diary", 3)]);
        Assert.True(store.MarkJournalEntryRead(Role, "diary", "d", Now.AddMinutes(1)));
        Assert.False(store.HasUnreadJournal(Role, "diary"));
        Assert.True(store.HasUnreadJournal(Role, "topics"));
        Assert.False(store.MarkJournalEntryRead(Role, "topics", "t", Now));
        Assert.False(store.MarkJournalEntryRead(Role, "diary", "t", Now.AddMinutes(2)));
        Assert.True(store.MarkJournalEntryRead(Role, "topics", "t", Now.AddMinutes(2)));
        Assert.False(new StageOfflineMirrors(root).HasUnreadJournal(Role));
        store.UpdateJournal(Role, Row("d", "diary", 4));
        Assert.True(store.HasUnreadJournal(Role, "diary"));
        Assert.False(store.HasUnreadJournal(Role, "topics"));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(501)]
    [InlineData(1000)]
    public void Mixed_chapter_capacity_preserves_newest_entries_and_rejects_oversized_snapshots(int count)
    {
        var store = new StageOfflineMirrors(root).ForBackend("hermes");
        var rows = Enumerable.Range(0, 1001).Select(i => JsonSerializer.SerializeToElement(new
        {
            id = "fixture_" + i, roleId = Role, chapter = i % 2 == 0 ? "diary" : "topics",
            title = "Fixture", bodyMarkdown = "Text", updatedAtUtc = Now.AddMinutes(i)
        })).ToArray();
        store.ReplaceJournal(Role, rows[..count]);
        Assert.Equal(500, store.ReadJournal(Role).Count);
        Assert.Equal(250, store.ReadJournal(Role, "diary").Count);
        Assert.Throws<ArgumentException>(() => store.ReplaceJournal(Role, rows));
        var reopened = new StageOfflineMirrors(root).ForBackend("hermes").ReadJournal(Role);
        Assert.Equal("fixture_" + (count - 1), reopened.First().GetProperty("id").GetString());
        Assert.Equal("fixture_" + (count - 500), reopened.Last().GetProperty("id").GetString());
    }

    [Fact]
    public void Letter_mirror_accepts_ordered_authority_updates_and_preserves_branch_lineage()
    {
        var store = new StageOfflineMirrors(root);
        var initial = new StageLetterIndexItem("first", "First", "synthetic", "active", Now, 1,
            Turns: [JsonSerializer.SerializeToElement(new { turnId = "turn_first", text = "synthetic" })]);
        Assert.True(store.ReplaceLetters(Role, new("fixture", Channel, 3, [initial])));
        Assert.False(store.ApplyLetterRevision(Role, "fixture", Channel, 5, []));
        Assert.False(store.ApplyLetterRevision(Role, "other", Channel, 4, []));
        Assert.True(store.ApplyLetterRevision(Role, "fixture", Channel, 4,
            [initial with { Status = "sealed", Turns = null }, new("branch", "New", "", "active", Now, 0, "first")]));
        Assert.False(store.ReplaceLetters(Role, new("fixture", Channel, 3, [initial])));
        var reopened = new StageOfflineMirrors(root).ReadLetters(Role);
        Assert.Equal(Channel, reopened.MainChannelId);
        Assert.Equal(4, reopened.IndexRevision);
        Assert.Single(reopened.Items.Single(item => item.LetterId == "first").Turns!);
        Assert.Equal("first", reopened.Items.Single(item => item.LetterId == "branch").ResumedFromLetterId);
        Assert.True(store.ApplyLetterRevision(Role, "fixture", Channel, 5, [], deletedLetterId: "first"));
        Assert.Equal("branch", Assert.Single(store.ReadLetters(Role).Items).LetterId);
    }

    [Fact]
    public void Branch_without_a_prior_active_entry_in_its_receipt_requires_full_index_refresh()
    {
        var store = new StageOfflineMirrors(root);
        var source = new StageLetterIndexItem("source", "Archived", "synthetic", "sealed", Now, 2);
        var blank = new StageLetterIndexItem("blank", "New", "", "active", Now, 0);
        var branch = new StageLetterIndexItem("branch", "New", "", "active", Now, 0, "source");
        Assert.True(store.ReplaceLetters(Role, new("fixture", Channel, 3, [source, blank])));

        Assert.False(store.ApplyLetterRevision(Role, "fixture", Channel, 4, [branch]));
        Assert.Equal("blank", Assert.Single(store.ReadLetters(Role).Items.Where(item => item.Status == "active")).LetterId);
        Assert.True(store.ReplaceLetters(Role, new("fixture", Channel, 4, [source, branch])));
        Assert.Equal("branch", Assert.Single(store.ReadLetters(Role).Items.Where(item => item.Status == "active")).LetterId);
    }

    [Fact]
    public void Journal_snapshot_keeps_local_corrections_and_tombstones_over_stale_adapter_data()
    {
        var store = new StageOfflineMirrors(root);
        JsonElement Make(string id, string chapter) => JsonSerializer.SerializeToElement(new
        {
            id, roleId = Role, chapter, title = "Synthetic", bodyMarkdown = "old",
            updatedAtUtc = Now,
        });
        var entries = new[] { Make("fix", "memo"), Make("drop", "memo"), Make("topic", "topics") };
        var overlays = new StageMemoOverlay[]
        {
            new("fix", "old", "corrected", Now.AddMinutes(2), true),
            new("drop", "old", null, Now.AddMinutes(1), false),
        };
        store.ReplaceJournal(Role, entries, overlays);
        var reopened = new StageOfflineMirrors(root);
        var memo = Assert.Single(reopened.ReadJournal(Role, "memo", overlays));
        Assert.Equal("corrected", memo.GetProperty("bodyMarkdown").GetString());
        Assert.Equal("pending_sync", memo.GetProperty("verificationStatus").GetString());
        Assert.Single(reopened.ReadJournal(Role, "topics", overlays));
        Assert.Empty(reopened.ReadJournal("other.role"));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
