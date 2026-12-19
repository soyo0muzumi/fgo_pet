using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using FgoPet.Kernel.Companion;

namespace FgoPet.StageRpc;

public sealed record JournalPosition(string EntryId, int Offset, string? AssetId, string Date, string CalendarMonth);

public sealed record StageRoleIdentity(string RoleId, string MainChannelId, string InitialLetterId,
    string PresentationMode, object Persona);

/// <summary>Combines adapter-owned letter operations with stage-owned profile, drafts and read-only mirrors.</summary>
public sealed class CompanionStageBridge(
    Func<StageRoleIdentity> identityProvider,
    ICompanionProfileStore profiles,
    StageOfflineMirrors mirrors,
    Func<StageRpcRequest, CancellationToken, ValueTask<StageRpcResult>> capabilityOwner,
    TimeProvider? time = null, Func<string>? proactiveRemind = null) : IStageRpcApplication, ICompanionStageBridge
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<(string? Backend, string Role, string Letter), string> drafts = new();
    private static readonly string[] Backends = ["hermes", "dsh"];
    private readonly ConcurrentDictionary<string, string> offlineBackends = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim synchronize = new(1);
    private readonly SemaphoreSlim refresh = new(1);
    private IStageRpcAdapterChannel? active;
    public event Action<string, JsonElement>? TurnEvent;
    public bool IsConnected => Channel is not null;
    public StageAdapterConnection? ConnectedAdapter => Channel?.Adapter;

    public bool TryPublishProactive(string action, object payload) =>
        (action is "ambient.proactive_ack" or "ambient.pulse") && Channel?.TryPublish(action, payload) == true;

    public bool TryPublishInteraction(string action, object payload) =>
        (action is "interaction.decide_approval" or "interaction.answer_ask") && TryPublishLetter(action, payload);

    public void RecordSilentProactive(string roleId, string id, string text)
    {
        if (identityProvider().RoleId != roleId || !StageProtocol.ValidId(id)) return;
        var now = clock.GetUtcNow();
        CurrentMirror(roleId).UpdateJournal(roleId, JsonSerializer.SerializeToElement(new
        {
            id = "pro_" + id[..Math.Min(120, id.Length)], roleId, chapter = "diary",
            title = "桌边手记", bodyMarkdown = text, createdAtUtc = now, updatedAtUtc = now,
        }, StageProtocol.Json));
    }

    private IStageRpcAdapterChannel? Channel =>
        Volatile.Read(ref active) is { IsConnected: true } connected ? connected : null;

    private string? CurrentBackend(string roleId)
    {
        if (Channel is { } connected)
            return Backend(connected.Adapter.HarnessKind);
        return Backend(offlineBackends.GetOrAdd(roleId, id => Backends.Select(name => (Name: name, Date: NewestMirrorDate(mirrors.ForBackend(name), id)))
            .Where(item => item.Date != DateTimeOffset.MinValue).OrderByDescending(item => item.Date)
            .Select(item => item.Name).FirstOrDefault() ?? ""));
    }

    private static DateTimeOffset NewestMirrorDate(StageOfflineMirrors mirror, string roleId)
        => mirror.LastSnapshotChange(roleId);

    private static string? Backend(string? harness) => harness is "hermes" or "dsh" ? harness : null;

    private StageOfflineMirrors CurrentMirror(string roleId) => mirrors.ForBackend(CurrentBackend(roleId));

    public (string Role, string? Backend) DiaryScope()
    {
        var role = identityProvider().RoleId;
        return (role, CurrentBackend(role));
    }

    public JournalPosition? ReadDiaryPosition()
    {
        var (role, backend) = DiaryScope();
        return mirrors.ForBackend(backend).ReadPosition(role);
    }

    public IReadOnlyList<JsonElement> ReadPrivateDiary() =>
        ReadJournal("diary").Where(StageOfflineMirrors.PrivateDiary).ToArray();

    public bool SaveDiaryPosition((string Role, string? Backend) scope, JournalPosition position)
    {
        if (scope != DiaryScope() || !StageProtocol.ValidId(position.EntryId) ||
            position.Offset is < 0 or > 16000 ||
            !DateOnly.TryParseExact(position.Date, "yyyy-MM-dd", out _) ||
            !DateOnly.TryParseExact(position.CalendarMonth + "-01", "yyyy-MM-dd", out _)) return false;
        var entry = ReadPrivateDiary().FirstOrDefault(row => Field(row, "id") == position.EntryId);
        if (entry.ValueKind != JsonValueKind.Object || position.Offset > Field(entry, "bodyMarkdown")?.Length)
            return false;
        if (position.AssetId is { } asset && (!StageProtocol.ValidId(asset) ||
            !entry.TryGetProperty("attachments", out var items) || items.ValueKind != JsonValueKind.Array ||
            !items.EnumerateArray().Take(4).Any(item => item.ValueKind == JsonValueKind.Object &&
                Field(item, "kind") == "image" && Field(item, "id") == asset))) return false;
        if (scope != DiaryScope()) return false;
        mirrors.ForBackend(scope.Backend).SavePosition(scope.Role, position);
        return true;
    }

    public string[] ReadableMirrorBackends()
    {
        string roleId = identityProvider().RoleId;
        string? current = CurrentBackend(roleId);
        return Backends.Append("legacy").Where(name => name != (current ?? "legacy") &&
            NewestMirrorDate(mirrors.ForBackend(Backend(name)), roleId) != DateTimeOffset.MinValue)
            .ToArray();
    }

    public IReadOnlyList<JsonElement> ReadJournalMirror(string backend) =>
        backend is "hermes" or "dsh" or "legacy" ? mirrors.ForBackend(Backend(backend)).ReadJournal(identityProvider().RoleId) : [];

    public bool HasUnreadJournal()
    {
        var roleId = identityProvider().RoleId;
        return CurrentMirror(roleId).HasUnreadJournal(roleId);
    }

    public bool MarkJournalEntryRead((string Role, string? Backend) scope, string chapter, string id, DateTimeOffset version) =>
        scope == DiaryScope() && mirrors.ForBackend(scope.Backend).MarkJournalEntryRead(scope.Role, chapter, id, version);

    public async Task<bool> RecordTopicFeedbackAsync(string id, string choice, CancellationToken token)
    {
        var roleId = identityProvider().RoleId;
        var channel = Channel;
        if (channel is not { Adapter: { HarnessKind: "hermes", Tier: StageAdapterTier.L3 } } ||
            choice is not ("more" or "less") || !ReadJournal("topics").Any(entry => Field(entry, "id") == id))
            return false;
        var receipt = await channel.RequestAsync("journal.topic.feedback", new { roleId, entryId = id, choice }, token);
        return receipt.Ok;
    }

    public CompanionStageLetterResult ReadLetterMirror(string backend, string action, JsonElement payload)
    {
        if (backend is not ("hermes" or "dsh" or "legacy") || action is not ("letter.history.list" or "letter.history.get"))
            return new(false, null, "INVALID_REQUEST");
        var result = ReadOfflineLetter(mirrors.ForBackend(Backend(backend)), identityProvider().RoleId, action, payload);
        return new(result.Ok, result.Data is null ? null : JsonSerializer.SerializeToElement(result.Data, StageProtocol.Json), result.Error?.Code);
    }

    public CompanionStageViewState GetViewState()
    {
        var role = identityProvider();
        var adapter = Channel?.Adapter;
        return new(role.RoleId, role.MainChannelId, CurrentLetter(role),
            adapter?.Capabilities.StreamingChat == true, adapter?.Capabilities.TearCompaction == true,
            adapter?.Capabilities.Voice?.Tts == true, profiles.Read(role.RoleId));
    }

    public IReadOnlyList<JsonElement> ReadJournal(string? chapter = null)
    {
        var role = identityProvider();
        var backend = CurrentBackend(role.RoleId);
        return mirrors.ForBackend(backend).ReadJournal(role.RoleId, chapter, Overlays(profiles.Read(role.RoleId), backend));
    }

    public bool TryUpdateProfile(string roleId, long expectedRevision, CompanionIdentityOverlay identity,
        IReadOnlyList<CompanionConfirmedPreference> preferences, CompanionProactivePreferences proactive)
    {
        if (identityProvider().RoleId != roleId) return false;
        var existing = profiles.Read(roleId);
        if (existing.Revision != expectedRevision) return false;
        if (!profiles.TrySave(existing with
            {
                IdentityOverlay = identity, ConfirmedPreferences = preferences.ToArray(), ProactivePreferences = proactive,
            }, expectedRevision)) return false;

        var current = identityProvider();
        if (current.RoleId == roleId && Channel is { Adapter.Tier: StageAdapterTier.L3 } channel)
        {
            channel.TryPublish("persona.sync", current.Persona);
            channel.TryPublish("profile.sync", ProfilePayload(profiles.Read(roleId), Backend(channel.Adapter.HarnessKind)));
        }
        return true;
    }

    public StageActiveSnapshot GetSnapshot()
    {
        var role = identityProvider();
        return new(role.Persona, ProfilePayload(profiles.Read(role.RoleId)), role.MainChannelId,
            CurrentLetter(role), role.PresentationMode, proactiveRemind?.Invoke() ?? "bubble");
    }

    public StageActiveSnapshot GetSnapshot(StageAdapterConnection adapter)
    {
        var role = identityProvider();
        var backend = Backend(adapter.HarnessKind);
        var letter = mirrors.ForBackend(backend).ReadLetters(role.RoleId).Items
            .FirstOrDefault(item => item.Status == "active")?.LetterId ?? role.InitialLetterId;
        return new(role.Persona, ProfilePayload(profiles.Read(role.RoleId), backend), role.MainChannelId,
            letter, role.PresentationMode, proactiveRemind?.Invoke() ?? "bubble");
    }

    public async Task OnConnectedAsync(IStageRpcAdapterChannel channel, CancellationToken cancellationToken)
    {
        Volatile.Write(ref active, channel);
        offlineBackends[identityProvider().RoleId] = Backend(channel.Adapter.HarnessKind) ?? "";
        if (channel.Adapter.Tier != StageAdapterTier.L3) return;
        var role = identityProvider();
        await SyncProfileAsync(channel, role, cancellationToken).ConfigureAwait(false);
        await RefreshIndexAsync(channel, role, cancellationToken).ConfigureAwait(false);
    }

    public string GetDraft(string roleId, string letterId) =>
        drafts.TryGetValue((CurrentBackend(roleId), roleId, letterId), out var draft) ? draft : "";

    public void SaveDraft(string roleId, string letterId, string draft)
    {
        if (!StageProtocol.ValidId(roleId) || !StageProtocol.ValidId(letterId) || draft.Length > 16000)
            throw new ArgumentException("Invalid draft.");
        var key = (CurrentBackend(roleId), roleId, letterId);
        if (draft.Length == 0) drafts.TryRemove(key, out _);
        else drafts[key] = draft;
    }

    public bool TrySendLetter(object payload) => TryPublishLetter("letter.send", payload);
    public bool TrySendLetter(object payload, StageAdapterConnection expectedAdapter) =>
        TryPublishLetter("letter.send", payload, expectedAdapter);
    public bool TryStopLetter(object payload) => TryPublishLetter("letter.stop", payload);
    public bool TryPublishLocalSpeechInterruption(object payload) =>
        Channel is { Adapter.Capabilities.Voice.Tts: true } channel && channel.TryPublish("speech.interrupted", payload);

    private bool TryPublishLetter(string action, object payload, StageAdapterConnection? expectedAdapter = null)
    {
        var channel = Channel;
        var role = identityProvider();
        var data = JsonSerializer.SerializeToElement(payload, StageProtocol.Json);
        return channel is not null && (expectedAdapter is null || ReferenceEquals(channel.Adapter, expectedAdapter)) &&
            Field(data, "roleId") == role.RoleId && Field(data, "mainChannelId") == role.MainChannelId &&
            Field(data, "letterId") == CurrentLetter(role) && channel.TryPublish(action, data);
    }

    public async Task<CompanionStageLetterResult> RequestLetterAsync(string action, JsonElement payload,
        CancellationToken cancellationToken = default)
    {
        var result = await LetterAsync(action, payload, Channel, cancellationToken).ConfigureAwait(false);
        return new(result.Ok, result.Data is null ? null : JsonSerializer.SerializeToElement(result.Data, StageProtocol.Json),
            result.Error?.Code);
    }

    public async Task CorrectMemoAsync(string entryId, string? correctedFact, CancellationToken cancellationToken)
    {
        var role = identityProvider();
        var profile = profiles.Read(role.RoleId);
        var backend = CurrentBackend(role.RoleId);
        var mirror = mirrors.ForBackend(backend);
        var entry = mirror.ReadJournal(role.RoleId, "memo", Overlays(profile, backend))
            .FirstOrDefault(item => Field(item, "id") == entryId);
        if (entry.ValueKind == JsonValueKind.Undefined) throw new KeyNotFoundException("MEMO_NOT_FOUND");
        var correction = new CompanionMemoryCorrection($"cor_{(backend is null ? "" : backend + "_")}{Guid.NewGuid():N}", entryId,
            correctedFact is null ? "delete" : "correct", Field(entry, "originalClaim") ?? Field(entry, "bodyMarkdown")!,
            correctedFact, clock.GetUtcNow(), "pending_sync");
        cancellationToken.ThrowIfCancellationRequested();
        if (!profiles.TrySave(profile with { MemoryCorrections = [.. profile.MemoryCorrections, correction] }, profile.Revision))
            throw new InvalidOperationException("PROFILE_CONFLICT");
        var overlays = Overlays(profiles.Read(role.RoleId), backend);
        mirror.ReplaceJournal(role.RoleId, mirror.ReadJournal(role.RoleId), overlays);
        if (Channel is { Adapter.Tier: StageAdapterTier.L3 } channel && Backend(channel.Adapter.HarnessKind) == backend)
            await SyncProfileAsync(channel, role, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask<StageRpcResult> ExecuteAsync(StageRpcRequest request, CancellationToken cancellationToken)
    {
        var role = identityProvider();
        if (request.Action is "letter.tear" or "letter.history.continue" or "letter.history.list" or
            "letter.history.get" or "letter.history.delete")
        {
            var fields = JsonNode.Parse(request.Payload.GetRawText())!.AsObject();
            foreach (string name in new[] { "roleId", "query", "cursor" })
                if (request.Query?.TryGetValue(name, out var value) == true) fields[name] = value;
            if (request.Query?.TryGetValue("limit", out string? limit) == true && int.TryParse(limit, out int count))
                fields["limit"] = count;
            if (request.Query?.TryGetValue("expectedRevision", out string? expected) == true &&
                long.TryParse(expected, out long revision))
                fields["expectedRevision"] = revision;
            if (request.ResourceId is not null) fields["letterId"] = request.ResourceId;
            return await LetterAsync(request.Action, JsonSerializer.SerializeToElement(fields, StageProtocol.Json),
                request.Channel, cancellationToken).ConfigureAwait(false);
        }
        if (request.Action.StartsWith("journal.", StringComparison.Ordinal))
            return Journal(request, role);
        if (StageProtocol.IsInboundEvent(request.Action))
            return Turn(request, role);
        return await capabilityOwner(request, cancellationToken).ConfigureAwait(false);
    }

    private StageRpcResult Journal(StageRpcRequest request, StageRoleIdentity role)
    {
        string? target = Field(request.Payload, "roleId") ?? request.Query?.GetValueOrDefault("roleId");
        if (target != role.RoleId) return StageRpcResult.Invalid();
        var backend = Backend(request.Adapter.HarnessKind);
        var mirror = mirrors.ForBackend(backend);
        var overlays = Overlays(profiles.Read(role.RoleId), backend);
        switch (request.Action)
        {
            case "journal.list":
                return StageRpcResult.Success(mirror.ReadJournal(role.RoleId, request.Query?.GetValueOrDefault("chapter"), overlays));
            case "journal.upsert":
                mirror.UpdateJournal(role.RoleId, request.Payload, overlays);
                return StageRpcResult.Success();
            case "journal.sync-snapshot":
                if (!request.Payload.TryGetProperty("entries", out var entries) || entries.ValueKind != JsonValueKind.Array)
                    return StageRpcResult.Invalid();
                mirror.ReplaceJournal(role.RoleId, entries.EnumerateArray().ToArray(), overlays);
                return StageRpcResult.Success();
            case "journal.remove" when request.ResourceId is not null:
                mirror.RemoveJournalEntry(role.RoleId, request.ResourceId);
                return StageRpcResult.Success();
            default: return StageRpcResult.Invalid();
        }
    }

    private StageRpcResult Turn(StageRpcRequest request, StageRoleIdentity role)
    {
        var data = request.Payload;
        if (Field(data, "roleId") != role.RoleId || Field(data, "letterId") != CurrentLetter(role) ||
            !StageProtocol.ValidId(Field(data, "runId"))) return StageRpcResult.Invalid();
        if (request.Action == "turn.tool" &&
            (Field(data, "visibility") is not ("companion_receipt" or "collapsed_summary") ||
             Field(data, "summary") is not { Length: > 0 and <= 500 } summary || summary.Any(c => c is '\r' or '\n') ||
             Field(data, "detail") is { Length: > 1000 } ||
             data.TryGetProperty("stdout", out _) || data.TryGetProperty("stderr", out _)))
            return StageRpcResult.Invalid();
        if (request.Action == "turn.tool")
            data = JsonSerializer.SerializeToElement(new
            {
                roleId = role.RoleId, letterId = Field(data, "letterId"), runId = Field(data, "runId"),
                toolCallId = Field(data, "toolCallId"), name = Field(data, "name"),
                visibility = Field(data, "visibility"), status = Field(data, "status"),
                summary = Field(data, "summary"), detail = Field(data, "detail"),
            }, StageProtocol.Json);
        TurnEvent?.Invoke(request.Action, data);
        if (request.Action == "turn.completed" && request.Channel is { Adapter.Tier: StageAdapterTier.L3 } channel)
            _ = RefreshAfterTurnAsync(channel, role);
        return StageRpcResult.Success();
    }

    private async Task RefreshAfterTurnAsync(IStageRpcAdapterChannel channel, StageRoleIdentity role)
    {
        if (!await refresh.WaitAsync(0).ConfigureAwait(false)) return;
        try { await RefreshIndexAsync(channel, role, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or InvalidOperationException or JsonException or ArgumentException)
        {
            // Keep the last complete mirror. The next connection or history request can refresh it.
        }
        finally { refresh.Release(); }
    }

    private async Task<StageRpcResult> LetterAsync(string action, JsonElement payload, IStageRpcAdapterChannel? channel,
        CancellationToken cancellationToken)
    {
        if (action is not ("letter.attachment.resolve" or "letter.history.list" or "letter.history.get" or "letter.history.continue" or
            "letter.history.delete" or "letter.tear") || payload.ValueKind != JsonValueKind.Object)
            return StageRpcResult.Invalid();
        var role = identityProvider();
        if (Field(payload, "roleId") != role.RoleId ||
            Field(payload, "mainChannelId") is { } main && main != role.MainChannelId) return StageRpcResult.Invalid();
        if (channel is null || channel.Adapter.Tier != StageAdapterTier.L3)
            return action is "letter.history.list" or "letter.history.get"
                ? ReadOfflineLetter(CurrentMirror(role.RoleId), role.RoleId, action, payload)
                : channel is null ? StageRpcResult.Offline() : StageRpcResult.Unsupported();
        if (action == "letter.attachment.resolve")
        {
            if (channel.Adapter is not { HarnessKind: "hermes", Capabilities.ManagedAttachments: true } ||
                !StageProtocol.ValidId(Field(payload, "letterId")) || !StageProtocol.ValidId(Field(payload, "turnId")) ||
                !StageProtocol.ValidId(Field(payload, "attachmentId"))) return StageRpcResult.Invalid();
            return await channel.RequestAsync(action, payload, cancellationToken).ConfigureAwait(false);
        }
        if (action == "letter.history.continue")
        {
            var fields = JsonNode.Parse(payload.GetRawText())!.AsObject();
            fields["mode"] ??= "branch_new";
            if (fields["mode"]?.ToString() is not ("branch_new" or "reopen")) return StageRpcResult.Invalid();
            payload = JsonSerializer.SerializeToElement(fields, StageProtocol.Json);
        }

        var backend = Backend(channel.Adapter.HarnessKind);
        var mirror = mirrors.ForBackend(backend);
        var result = await channel.RequestAsync(action, payload, cancellationToken).ConfigureAwait(false);
        if (!result.Ok || action == "letter.history.list") return result;
        if (action == "letter.history.get")
        {
            if (Field(payload, "letterId") is { } letterId &&
                result.Data is JsonElement { ValueKind: JsonValueKind.Object } data &&
                data.TryGetProperty("turns", out var turns) && turns.ValueKind == JsonValueKind.Array)
                mirror.CacheLetterTurns(role.RoleId, channel.Adapter.AdapterId, letterId, turns.EnumerateArray().ToArray());
            return result;
        }
        if (result.Data is not JsonElement { ValueKind: JsonValueKind.Object } receipt ||
            !receipt.TryGetProperty("indexRevision", out var revisionField) ||
            revisionField.ValueKind != JsonValueKind.Number || !revisionField.TryGetInt64(out long revision))
            return StageRpcResult.Invalid();

        var affected = new List<StageLetterIndexItem>(2);
        foreach (string name in new[] { "sealedLetter", "previouslySealedLetter", "activeLetter", "newActiveLetter" })
            if (receipt.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Object &&
                item.Deserialize<StageLetterIndexItem>(StageProtocol.Json) is { } letter) affected.Add(letter);
        string? deleted = action == "letter.history.delete" ? Field(receipt, "deletedLetterId") : null;
        if (action != "letter.history.delete" && Field(receipt, "mainChannelId") != role.MainChannelId ||
            action == "letter.history.delete" && (deleted is null || deleted != Field(payload, "letterId")))
            return StageRpcResult.Invalid();
        if (!mirror.ApplyLetterRevision(role.RoleId, channel.Adapter.AdapterId, role.MainChannelId, revision, affected, deleted))
        {
            await RefreshIndexAsync(channel, role, cancellationToken).ConfigureAwait(false);
            if (mirror.ReadLetters(role.RoleId).IndexRevision < revision)
                return StageRpcResult.Failure(409, "LETTER_REVISION_CONFLICT", "The adapter revision is not available in the mirror.", true);
        }
        if (deleted is not null) drafts.TryRemove((backend, role.RoleId, deleted), out _);
        return result;
    }

    private async Task RefreshIndexAsync(IStageRpcAdapterChannel channel, StageRoleIdentity role, CancellationToken token)
    {
        var mirror = mirrors.ForBackend(Backend(channel.Adapter.HarnessKind));
        var result = await channel.RequestAsync("letter.history.list", new { roleId = role.RoleId, limit = 50 }, token)
            .ConfigureAwait(false);
        if (!result.Ok || result.Data is not JsonElement { ValueKind: JsonValueKind.Object } data ||
            !data.TryGetProperty("indexRevision", out var revision) || revision.ValueKind != JsonValueKind.Number ||
            !revision.TryGetInt64(out long value) || !data.TryGetProperty("items", out var list) ||
            list.ValueKind != JsonValueKind.Array) return;
        var previous = mirror.ReadLetters(role.RoleId);
        var items = (list.Deserialize<StageLetterIndexItem[]>(StageProtocol.Json) ?? [])
            .OrderByDescending(item => item.Status == "active").ThenByDescending(item => item.UpdatedAtUtc)
            .Take(50).ToArray();
        if (previous.AdapterId == channel.Adapter.AdapterId && previous.MainChannelId == role.MainChannelId)
        {
            var oldItems = previous.Items.ToDictionary(item => item.LetterId, StringComparer.Ordinal);
            items = items.Select(item => oldItems.TryGetValue(item.LetterId, out var old) &&
                old.TurnCount == item.TurnCount && old.UpdatedAtUtc == item.UpdatedAtUtc
                ? item with { Turns = old.Turns } : item).ToArray();
        }
        if (!channel.IsConnected || identityProvider().RoleId != role.RoleId) return;
        if (!mirror.ReplaceLetters(role.RoleId, new(channel.Adapter.AdapterId, role.MainChannelId, value, items))) return;

        await Parallel.ForEachAsync(items.Take(10).Where(item => item.TurnCount > 0 && item.Turns is null),
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = token },
            async (item, ct) =>
            {
                var detail = await channel.RequestAsync("letter.history.get", new
                {
                    roleId = role.RoleId, letterId = item.LetterId,
                }, ct).ConfigureAwait(false);
                if (detail is not { Ok: true, Data: JsonElement { ValueKind: JsonValueKind.Object } letter } ||
                    !letter.TryGetProperty("turns", out var turns) || turns.ValueKind != JsonValueKind.Array ||
                    !channel.IsConnected || identityProvider().RoleId != role.RoleId) return;
                mirror.CacheLetterTurns(role.RoleId, channel.Adapter.AdapterId, item.LetterId, turns.EnumerateArray().ToArray());
            }).ConfigureAwait(false);
    }

    private static StageRpcResult ReadOfflineLetter(StageOfflineMirrors mirrors, string roleId, string action, JsonElement payload)
    {
        var snapshot = mirrors.ReadLetters(roleId);
        if (action == "letter.history.get")
        {
            var item = snapshot.Items.FirstOrDefault(item => item.LetterId == Field(payload, "letterId"));
            return item is null ? StageRpcResult.Failure(404, "LETTER_STALE", "The letter is unavailable in the mirror.")
                : StageRpcResult.Success(item);
        }
        string? query = Field(payload, "query")?.Trim();
        int limit = payload.TryGetProperty("limit", out var count) && count.ValueKind == JsonValueKind.Number &&
            count.TryGetInt32(out int requested) ? Math.Clamp(requested, 1, 50) : 20;
        var matching = snapshot.Items.Where(item => string.IsNullOrEmpty(query) ||
            item.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            item.Preview.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            item.Turns?.Any(turn => Field(turn, "text")?.Contains(query, StringComparison.OrdinalIgnoreCase) == true) == true);
        if (Field(payload, "cursor") is { } cursor)
            matching = matching.SkipWhile(item => item.LetterId != cursor).Skip(1);
        var page = matching.Take(limit + 1).ToArray();
        return StageRpcResult.Success(new
        {
            snapshot.IndexRevision,
            items = page.Take(limit).Select(item => item with { Turns = null }).ToArray(),
            nextCursor = page.Length > limit ? page[limit - 1].LetterId : null,
        });
    }

    private async Task SyncProfileAsync(IStageRpcAdapterChannel channel, StageRoleIdentity role, CancellationToken token)
    {
        await synchronize.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var profile = profiles.Read(role.RoleId);
            var backend = Backend(channel.Adapter.HarnessKind);
            channel.TryPublish("persona.sync", role.Persona);
            channel.TryPublish("profile.sync", ProfilePayload(profile, backend));
            foreach (var correction in profile.MemoryCorrections.Where(item => item.SyncState == "pending_sync" && OwnsCorrection(item, backend))
                         .OrderBy(item => item.UpdatedAtUtc))
            {
                var result = correction.Action == "delete"
                    ? await channel.RequestAsync("journal.memo.deleted", new
                    {
                        roleId = role.RoleId, correction.EntryId, correction.CorrectionId,
                        targetClaim = correction.WrongClaim, deletedAtUtc = correction.UpdatedAtUtc,
                    }, token).ConfigureAwait(false)
                    : await channel.RequestAsync("journal.memo.corrected", new
                    {
                        roleId = role.RoleId, correction.EntryId, correction.CorrectionId,
                        correction.WrongClaim, correction.CorrectedFact, correction.UpdatedAtUtc,
                    }, token).ConfigureAwait(false);
                if (!result.Ok) break;
                profiles.AcknowledgeCorrection(role.RoleId, correction.CorrectionId);
            }
            var confirmed = profiles.Read(role.RoleId);
            if (profile.Revision != confirmed.Revision)
                channel.TryPublish("profile.sync", ProfilePayload(confirmed, backend));
        }
        finally { synchronize.Release(); }
    }

    private string CurrentLetter(StageRoleIdentity role) => CurrentMirror(role.RoleId).ReadLetters(role.RoleId).Items
        .FirstOrDefault(item => item.Status == "active")?.LetterId ?? role.InitialLetterId;

    private static bool OwnsCorrection(CompanionMemoryCorrection correction, string? backend) =>
        backend is null ? !Backends.Any(name => correction.CorrectionId.StartsWith("cor_" + name + "_", StringComparison.Ordinal)) :
            correction.CorrectionId.StartsWith("cor_" + backend + "_", StringComparison.Ordinal);

    private static StageMemoOverlay[] Overlays(CompanionRelationshipProfileV1 profile, string? backend) => profile.MemoryCorrections
        .Where(item => OwnsCorrection(item, backend))
        .Select(item => new StageMemoOverlay(item.EntryId, item.WrongClaim, item.CorrectedFact, item.UpdatedAtUtc,
            item.SyncState == "pending_sync")).ToArray();

    private static object ProfilePayload(CompanionRelationshipProfileV1 profile, string? backend = null) => new
    {
        profile.SchemaVersion, profile.RoleId, profile.Revision, profile.UpdatedAtUtc, profile.IdentityOverlay,
        profile.RelationshipState, profile.ConfirmedPreferences, profile.ProactivePreferences,
        memoryCorrections = profile.MemoryCorrections.Where(item => OwnsCorrection(item, backend)).Select(item => new
        {
            item.CorrectionId, item.Action, item.WrongClaim, item.CorrectedFact, item.UpdatedAtUtc, item.SyncState,
        }).ToArray(),
    };

    private static string? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
