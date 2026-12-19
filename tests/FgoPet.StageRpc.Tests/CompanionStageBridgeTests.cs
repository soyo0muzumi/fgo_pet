using System.Text.Json;
using FgoPet.Kernel.Companion;
using Xunit;

namespace FgoPet.StageRpc.Tests;

public sealed class CompanionStageBridgeTests : IDisposable
{
    [Fact]
    public void OrderedAttachmentsRequireExplicitOptIn()
    {
        Assert.False(JsonSerializer.Deserialize<StageAdapterCapabilities>("{}", WireJson)!.OrderedAttachments);
        Assert.True(JsonSerializer.Deserialize<StageAdapterCapabilities>("""{"orderedAttachments":true}""", WireJson)!.OrderedAttachments);
    }

    private const string Role = "official.mash";
    private const string MainChannel = "main:official.mash";
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private readonly string root = Path.Combine(Path.GetTempPath(), "fgo-bridge-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Diary_positions_are_scoped_validated_and_survive_a_cold_restart()
    {
        var profiles = new JsonCompanionProfileStore(root);
        var mirrors = new StageOfflineMirrors(root);
        var bridge = Create(profiles, mirrors);
        var hermes = new FixtureAdapter((_, _) => StageRpcResult.Success(), "hermes");
        var dsh = new FixtureAdapter((_, _) => StageRpcResult.Success(), "dsh");
        var page = JsonSerializer.SerializeToElement(new
        {
            roleId = Role, chapter = "diary", id = "diary_2026-12-10", title = "Fixture",
            bodyMarkdown = "hello", updatedAtUtc = DateTimeOffset.UtcNow
        });
        mirrors.ForBackend("hermes").UpdateJournal(Role, page);
        var mark = new JournalPosition("diary_2026-12-10", 3, null, "2026-12-10", "2026-11");
        var scope = bridge.DiaryScope();
        Assert.Equal("hermes", scope.Backend);
        Assert.False(bridge.SaveDiaryPosition(scope, mark with { Offset = 6 }));
        Assert.False(bridge.SaveDiaryPosition(scope, mark with { AssetId = "not_present" }));
        Assert.False(bridge.SaveDiaryPosition(scope, mark with { CalendarMonth = "2026-13" }));
        Assert.True(bridge.SaveDiaryPosition(scope, mark));
        Assert.Equal(mark, Create(new JsonCompanionProfileStore(root), new StageOfflineMirrors(root)).ReadDiaryPosition());
        mirrors.ForBackend("dsh").UpdateJournal(Role, page);
        await bridge.OnConnectedAsync(dsh, default);
        Assert.Null(bridge.ReadDiaryPosition());
        Assert.False(bridge.SaveDiaryPosition(scope, mark));
        Assert.True(bridge.SaveDiaryPosition(bridge.DiaryScope(), mark with { Offset = 1 }));
        await bridge.OnConnectedAsync(hermes, default);
        Assert.Equal(mark, bridge.ReadDiaryPosition());
    }

    [Fact]
    public void Offline_presentation_reads_the_mirror_and_can_update_the_profile_without_enabling_letter_writes()
    {
        var profiles = new JsonCompanionProfileStore(root);
        var mirror = new StageOfflineMirrors(root);
        ICompanionStageBridge bridge = Create(profiles, mirror);
        var snapshot = bridge.GetViewState();
        Assert.False(snapshot.CanSendLetter);
        Assert.False(snapshot.CanEditHistory);
        Assert.False(snapshot.CanPlaySpeech);
        Assert.True(bridge.TryUpdateProfile(Role, snapshot.Profile.Revision, new("前辈", null), [],
            new("gentle", ["22:00-07:00"])));
        Assert.False(bridge.TryUpdateProfile(Role, snapshot.Profile.Revision, new("Old revision", null), [],
            new("gentle", [])));
        Assert.Equal("前辈", bridge.GetViewState().Profile.IdentityOverlay.UserNickname);
        Assert.Empty(bridge.ReadJournal("memo"));
    }

    [Fact]
    public async Task Offline_memo_stays_pending_through_rejection_and_only_commits_on_reconnect_ack()
    {
        var store = new JsonCompanionProfileStore(root);
        var mirror = new StageOfflineMirrors(root);
        mirror.ReplaceJournal(Role, [JsonSerializer.SerializeToElement(new
        {
            id = "memo", roleId = Role, chapter = "memo", title = "Synthetic memo",
            bodyMarkdown = "Synthetic old claim", updatedAtUtc = DateTimeOffset.UtcNow,
        })]);
        var bridge = Create(store, mirror);
        await bridge.CorrectMemoAsync("memo", "Synthetic correction", default);
        var pending = Assert.Single(store.Read(Role).MemoryCorrections);
        Assert.Equal("pending_sync", pending.SyncState);
        var refused = new FixtureAdapter((_, _) => StageRpcResult.Failure(409, "SYNTHETIC_REFUSAL", "Synthetic refusal."));
        await bridge.OnConnectedAsync(refused, default);
        Assert.Equal("pending_sync", Assert.Single(store.Read(Role).MemoryCorrections).SyncState);
        var reconnected = new FixtureAdapter((action, _) => action == "journal.memo.corrected"
            ? StageRpcResult.Success()
            : StageRpcResult.Failure(404, "SYNTHETIC_NO_LETTERS", "Empty fixture."));
        await bridge.OnConnectedAsync(reconnected, default);
        var sent = Assert.Single(reconnected.Requests, item => item.Action == "journal.memo.corrected");
        Assert.Equal(pending.CorrectionId, sent.Payload.GetProperty("correctionId").GetString());
        Assert.Equal("synced", Assert.Single(store.Read(Role).MemoryCorrections).SyncState);
    }

    [Fact]
    public async Task Continue_defaults_to_branch_new_and_offline_mutations_keep_the_draft_and_mirror()
    {
        var store = new JsonCompanionProfileStore(root);
        var mirror = new StageOfflineMirrors(root);
        var original = new StageLetterIndexItem("old", "Old", "", "sealed", DateTimeOffset.UtcNow, 0);
        var former = new StageLetterIndexItem("active", "Current", "", "active", DateTimeOffset.UtcNow, 0);
        mirror.ReplaceLetters(Role, new("fixture", MainChannel, 4, [original, former]));
        var bridge = Create(store, mirror);
        bridge.SaveDraft(Role, "active", "Synthetic unsent text");
        var request = JsonSerializer.SerializeToElement(new { roleId = Role, mainChannelId = MainChannel, letterId = "old" });
        Assert.Equal("STAGE_OFFLINE", (await bridge.RequestLetterAsync("letter.history.continue", request)).ErrorCode);
        Assert.Equal("Synthetic unsent text", bridge.GetDraft(Role, "active"));
        Assert.Equal(4, mirror.ReadLetters(Role).IndexRevision);

        var adapter = new FixtureAdapter((action, data) =>
        {
            if (action != "letter.history.continue") return StageRpcResult.Failure(404, "SYNTHETIC_FALLBACK", "Fixture.");
            Assert.Equal("branch_new", data.GetProperty("mode").GetString());
            return StageRpcResult.Success(JsonSerializer.SerializeToElement(new
            {
                mainChannelId = MainChannel, indexRevision = 5,
                previouslySealedLetter = former with { Status = "sealed" },
                activeLetter = former with { LetterId = "branch", ResumedFromLetterId = original.LetterId },
            }, WireJson));
        });
        await bridge.OnConnectedAsync(adapter, default);
        Assert.True((await bridge.RequestLetterAsync("letter.history.continue", request)).Ok);
        Assert.Equal("branch", bridge.GetSnapshot().ActiveLetterId);
        Assert.Equal(original, mirror.ReadLetters(Role).Items.Single(item => item.LetterId == "old"));
    }

    private static CompanionStageBridge Create(ICompanionProfileStore profiles, StageOfflineMirrors mirrors) =>
        new(() => new(Role, MainChannel, "active", "envelope", new { roleId = Role }), profiles, mirrors,
            (_, _) => ValueTask.FromResult(StageRpcResult.Failure(403, "CAPABILITY_NOT_SUPPORTED", "Fixture.")));

    [Fact]
    public async Task Switching_backends_keeps_identical_letter_and_memo_ids_in_separate_mirrors()
    {
        var profiles = new JsonCompanionProfileStore(root);
        var mirrors = new StageOfflineMirrors(root);
        var bridge = Create(profiles, mirrors);
        var now = DateTimeOffset.UtcNow;
        var hermes = new FixtureAdapter((_, _) => StageRpcResult.Success(), "hermes");
        var dsh = new FixtureAdapter((_, _) => StageRpcResult.Success(), "dsh");
        foreach (var channel in new[] { hermes, dsh })
        {
            var name = channel.Adapter.HarnessKind;
            var active = new StageLetterIndexItem(name + "_letter", name + " letter", "", "active", now, 0);
            mirrors.ForBackend(name).ReplaceLetters(Role, new("fixture", MainChannel, 1, [active]));
            await bridge.OnConnectedAsync(channel, default);
            var answer = await bridge.ExecuteAsync(new("journal.upsert", JsonSerializer.SerializeToElement(new
            {
                roleId = Role, chapter = "memo", id = "shared_id", title = "Fixture", bodyMarkdown = name, updatedAtUtc = now,
            }), channel.Adapter), default);
            Assert.True(answer.Ok);
            bridge.SaveDraft(Role, "shared_letter", name + " draft");
        }
        Assert.Equal("dsh_letter", bridge.GetViewState().ActiveLetterId);
        Assert.Equal("hermes_letter", bridge.GetSnapshot(hermes.Adapter).ActiveLetterId);
        Assert.Equal("dsh draft", bridge.GetDraft(Role, "shared_letter"));
        Assert.Equal("dsh", Assert.Single(bridge.ReadJournal()).GetProperty("bodyMarkdown").GetString());
        Assert.Equal("hermes", Assert.Single(bridge.ReadJournalMirror("hermes")).GetProperty("bodyMarkdown").GetString());
        await bridge.CorrectMemoAsync("shared_id", "DSH only", default);
        await bridge.OnConnectedAsync(hermes, default);
        Assert.Equal("hermes draft", bridge.GetDraft(Role, "shared_letter"));
        Assert.Equal("hermes", Assert.Single(bridge.ReadJournal()).GetProperty("bodyMarkdown").GetString());
        Assert.DoesNotContain(hermes.Requests, request => request.Action == "journal.memo.corrected");
    }

    [Fact]
    public async Task Reconnect_prefetches_recent_transcripts_for_offline_search()
    {
        var profiles = new JsonCompanionProfileStore(root);
        var mirror = new StageOfflineMirrors(root);
        var bridge = Create(profiles, mirror);
        var current = new StageLetterIndexItem("active", "Current", "", "active", DateTimeOffset.UtcNow, 1);
        var adapter = new FixtureAdapter((action, _) => action switch
        {
            "letter.history.list" => StageRpcResult.Success(JsonSerializer.SerializeToElement(new
            {
                indexRevision = 1, items = new[] { current },
            }, WireJson)),
            "letter.history.get" => StageRpcResult.Success(JsonSerializer.SerializeToElement(new
            {
                turns = new[] { new { text = "Synthetic searchable transcript." } },
            }, WireJson)),
            _ => throw new InvalidOperationException("Unexpected fixture request."),
        });
        await bridge.OnConnectedAsync(adapter, default);
        adapter.IsConnected = false;
        var receipt = await bridge.RequestLetterAsync("letter.history.list",
            JsonSerializer.SerializeToElement(new { roleId = Role, query = "searchable" }));
        Assert.True(receipt.Ok);
        var hit = Assert.Single(receipt.Data!.Value.GetProperty("items").EnumerateArray());
        Assert.Equal("active", hit.GetProperty("letterId").GetString());
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    private sealed class FixtureAdapter(Func<string, JsonElement, StageRpcResult> execute, string harness = "fixture") : IStageRpcAdapterChannel
    {
        public StageAdapterConnection Adapter { get; } = new("fixture", "Fixture", "1.0", harness, StageAdapterTier.L3,
            new(true, true, true, true, new(true, true), true, true, true, true, null), null, null);
        public bool IsConnected { get; set; } = true;
        internal List<(string Action, JsonElement Payload)> Requests { get; } = [];

        public bool TryPublish(string action, object payload) => true;

        public Task<StageRpcResult> RequestAsync(string action, object payload, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var data = JsonSerializer.SerializeToElement(payload, WireJson);
            Requests.Add((action, data));
            return Task.FromResult(execute(action, data));
        }
    }
}
