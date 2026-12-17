using System.Text.Json;
using System.Text.Json.Nodes;

namespace FgoPet.StageRpc;

public sealed record StageLetterIndexItem(string LetterId, string Title, string Preview, string Status,
    DateTimeOffset UpdatedAtUtc, int TurnCount, string? ResumedFromLetterId = null,
    string? ResumedFromTitle = null, JsonElement[]? Turns = null, string? Recap = null);

public sealed record StageLettersMirror(string AdapterId, string MainChannelId, long IndexRevision,
    IReadOnlyList<StageLetterIndexItem> Items)
{
    public static StageLettersMirror Empty { get; } = new("", "", 0, []);
}

public sealed record StageMemoOverlay(string EntryId, string WrongClaim, string? CorrectedFact,
    DateTimeOffset UpdatedAtUtc, bool PendingSync);

/// <summary>Persists bounded, role-scoped projections of adapter-owned journal and letter records.</summary>
public sealed class StageOfflineMirrors
{
    private const int MaxItems = 500;
    private const int MaxDocumentBytes = 16 * 1024 * 1024;
    private readonly string profileRoot;
    private readonly object gate;
    private readonly string? backend;
    private readonly Dictionary<string, StageOfflineMirrors> partitions = new(StringComparer.Ordinal);

    public StageOfflineMirrors(string stageRoot)
    {
        if (!Path.IsPathFullyQualified(stageRoot)) throw new ArgumentException("An absolute stage root is required.", nameof(stageRoot));
        profileRoot = Path.Combine(stageRoot, "profile");
        gate = new object();
    }

    private StageOfflineMirrors(string profileRoot, object gate, string backend) =>
        (this.profileRoot, this.gate, this.backend) = (profileRoot, gate, backend);

    public StageOfflineMirrors ForBackend(string? name)
    {
        if (name is not ("hermes" or "dsh")) return this;
        lock (gate)
        {
            if (!partitions.TryGetValue(name, out var partition))
                partitions.Add(name, partition = new StageOfflineMirrors(profileRoot, gate, name));
            return partition;
        }
    }

    public StageLettersMirror ReadLetters(string roleId)
    {
        lock (gate) return Read<StageLettersMirror>(PathFor(roleId, "letters-mirror.json")) ?? StageLettersMirror.Empty;
    }

    public DateTimeOffset LastSnapshotChange(string roleId)
    {
        lock (gate)
        {
            var letters = File.GetLastWriteTimeUtc(PathFor(roleId, "letters-mirror.json"));
            var journal = File.GetLastWriteTimeUtc(PathFor(roleId, "journal-mirror.json"));
            if (letters.Year < 1900 && journal.Year < 1900) return DateTimeOffset.MinValue;
            return new DateTimeOffset(letters > journal ? letters : journal);
        }
    }

    internal JournalPosition? ReadPosition(string roleId)
    {
        lock (gate) return Read<JournalPosition>(PathFor(roleId, "journal-position.v1.json"));
    }

    internal void SavePosition(string roleId, JournalPosition position)
    {
        lock (gate) Write(PathFor(roleId, "journal-position.v1.json"), position);
    }

    internal static bool PrivateDiary(JsonElement row) =>
        String(row, "chapter") == "diary" && String(row, "id") is { } id &&
        !id.StartsWith("week_", StringComparison.Ordinal) && !id.StartsWith("pro_", StringComparison.Ordinal);

    private static bool InChapter(JsonElement entry, string chapter) =>
        chapter == "diary" ? PrivateDiary(entry) : chapter == "topics" && String(entry, "chapter") == chapter;

    // Legacy Through is an immutable baseline. A receipt only covers the revision actually shown.
    public bool HasUnreadJournal(string roleId, string? chapter = null)
    {
        lock (gate)
        {
            var through = Read<JournalRead>(PathFor(roleId, "journal-read.json"))?.Through ?? DateTimeOffset.MinValue;
            var entries = ReadJournal(roleId);
            foreach (var section in new[] { "diary", "topics" })
            {
                if (chapter != null && chapter != section) continue;
                var seen = Read<Dictionary<string, DateTimeOffset>>(PathFor(roleId, $"journal-read-{section}.v1.json"));
                if (entries.Any(e => InChapter(e, section) && UpdatedAt(e) > through &&
                    (seen == null || UpdatedAt(e) > seen.GetValueOrDefault(String(e, "id")!)))) return true;
            }
            return false;
        }
    }

    public bool MarkJournalEntryRead(string roleId, string chapter, string id, DateTimeOffset version)
    {
        if (chapter is not ("diary" or "topics") || !StageProtocol.ValidId(id)) return false;
        lock (gate)
        {
            var entries = ReadJournal(roleId, chapter);
            if (!entries.Any(e => InChapter(e, chapter) && String(e, "id") == id && UpdatedAt(e) == version)) return false;
            var path = PathFor(roleId, $"journal-read-{chapter}.v1.json");
            var seen = Read<Dictionary<string, DateTimeOffset>>(path) ?? new();
            if (seen.GetValueOrDefault(id) >= version) return true;
            var retained = entries.Select(e => String(e, "id")!).ToHashSet(StringComparer.Ordinal);
            foreach (var expired in seen.Keys.Where(k => !retained.Contains(k)).ToArray()) seen.Remove(expired);
            seen[id] = version;
            Write(path, seen);
            return true;
        }
    }

    private sealed record JournalRead(DateTimeOffset Through);

    public bool ReplaceLetters(string roleId, StageLettersMirror snapshot)
    {
        ValidateLetters(snapshot);
        lock (gate)
        {
            string path = PathFor(roleId, "letters-mirror.json");
            var previous = Read<StageLettersMirror>(path);
            if (previous?.AdapterId == snapshot.AdapterId && previous.IndexRevision > snapshot.IndexRevision) return false;
            var ordered = snapshot.Items.OrderByDescending(item => item.Status == "active")
                .ThenByDescending(item => item.UpdatedAtUtc).Take(50).Select((item, index) =>
                    index < 10 ? item : item with { Turns = null }).ToArray();
            Write(path, snapshot with { Items = ordered });
            return true;
        }
    }

    public bool ApplyLetterRevision(string roleId, string adapterId, string mainChannelId, long indexRevision,
        IReadOnlyList<StageLetterIndexItem> upserts, string? deletedLetterId = null)
    {
        var update = new StageLettersMirror(adapterId, mainChannelId, indexRevision, upserts);
        ValidateLetters(update);
        if (deletedLetterId is not null && !StageProtocol.ValidId(deletedLetterId))
            throw new ArgumentException("Invalid letter identifier.", nameof(deletedLetterId));
        lock (gate)
        {
            var previous = ReadLetters(roleId);
            if (previous.AdapterId != adapterId || previous.MainChannelId != mainChannelId ||
                previous.IndexRevision != indexRevision - 1) return false;
            var entries = previous.Items.ToDictionary(item => item.LetterId, StringComparer.Ordinal);
            if (deletedLetterId is not null) entries.Remove(deletedLetterId);
            foreach (var item in upserts)
            {
                var turns = item.Turns;
                if (turns is null && entries.TryGetValue(item.LetterId, out var existing) && existing.TurnCount == item.TurnCount)
                    turns = existing.Turns;
                entries[item.LetterId] = item with { Turns = turns };
            }
            // A branch receipt can omit the discarded blank letter. Refresh the authority's
            // index before replacing the mirror when the patch leaves two active letters.
            if (entries.Values.Count(item => item.Status == "active") > 1) return false;
            return ReplaceLetters(roleId, update with { Items = entries.Values.ToArray() });
        }
    }

    public void CacheLetterTurns(string roleId, string adapterId, string letterId, JsonElement[] turns)
    {
        lock (gate)
        {
            var snapshot = ReadLetters(roleId);
            if (snapshot.AdapterId != adapterId ||
                !snapshot.Items.Any(item => item.LetterId == letterId && item.TurnCount == turns.Length)) return;
            var items = snapshot.Items.Select(item => item.LetterId == letterId
                ? item with { Turns = turns }
                : item).ToArray();
            ReplaceLetters(roleId, snapshot with { Items = items });
        }
    }

    public IReadOnlyList<JsonElement> ReadJournal(string roleId, string? chapter = null,
        IReadOnlyList<StageMemoOverlay>? overlays = null)
    {
        lock (gate)
        {
            var entries = Read<JsonElement[]>(PathFor(roleId, "journal-mirror.json")) ?? [];
            return ApplyOverlays(roleId, entries, overlays)
                .Where(entry => chapter is null || String(entry, "chapter") == chapter).ToArray();
        }
    }

    public void ReplaceJournal(string roleId, IReadOnlyList<JsonElement> entries,
        IReadOnlyList<StageMemoOverlay>? overlays = null)
    {
        if (entries.Count > MaxItems * 2 || entries.Any(entry => !ValidJournalEntry(entry, roleId)))
            throw new ArgumentException("Invalid journal snapshot.", nameof(entries));
        var ordered = entries.GroupBy(entry => String(entry, "id"), StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(UpdatedAt).First()).OrderByDescending(UpdatedAt);
        var merged = ApplyOverlays(roleId, ordered, overlays).Take(MaxItems).ToArray();
        lock (gate) Write(PathFor(roleId, "journal-mirror.json"), merged);
    }

    public void UpdateJournal(string roleId, JsonElement entry, IReadOnlyList<StageMemoOverlay>? overlays = null)
    {
        if (!ValidJournalEntry(entry, roleId)) throw new ArgumentException("Invalid journal entry.", nameof(entry));
        var id = String(entry, "id");
        lock (gate)
        {
            var entries = ReadJournal(roleId).ToList();
            if (entries.Any(existing => String(existing, "id") == id && UpdatedAt(existing) > UpdatedAt(entry))) return;
            entries.RemoveAll(existing => String(existing, "id") == id);
            entries.Add(entry);
            ReplaceJournal(roleId, entries, overlays);
        }
    }

    public void RemoveJournalEntry(string roleId, string entryId)
    {
        if (!StageProtocol.ValidId(entryId)) throw new ArgumentException("Invalid journal identifier.", nameof(entryId));
        lock (gate) ReplaceJournal(roleId, ReadJournal(roleId).Where(entry => String(entry, "id") != entryId).ToArray());
    }

    private static IEnumerable<JsonElement> ApplyOverlays(string roleId, IEnumerable<JsonElement> entries,
        IReadOnlyList<StageMemoOverlay>? overlays)
    {
        var corrections = (overlays ?? []).OrderBy(overlay => overlay.UpdatedAtUtc)
            .GroupBy(overlay => overlay.EntryId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!ValidJournalEntry(entry, roleId)) continue;
            var id = String(entry, "id")!;
            if (String(entry, "chapter") != "memo" || !corrections.TryGetValue(id, out var correction))
            {
                yield return entry;
                continue;
            }
            if (correction.CorrectedFact is null) continue;
            var json = JsonNode.Parse(entry.GetRawText())!.AsObject();
            json["bodyMarkdown"] = correction.CorrectedFact;
            json["originalClaim"] = correction.WrongClaim;
            json["verificationStatus"] = correction.PendingSync ? "pending_sync" : "user_corrected";
            json["updatedAtUtc"] = correction.UpdatedAtUtc;
            yield return JsonSerializer.SerializeToElement(json, StageProtocol.Json);
        }
    }

    private static bool ValidJournalEntry(JsonElement entry, string roleId) => entry.ValueKind == JsonValueKind.Object &&
        StageProtocol.ValidId(String(entry, "id")) && String(entry, "roleId") == roleId &&
        String(entry, "chapter") is "diary" or "memo" or "topics" &&
        String(entry, "title") is { Length: > 0 and <= 500 } &&
        String(entry, "bodyMarkdown") is { Length: > 0 and <= 16000 } &&
        entry.GetRawText().Length <= 20000 && UpdatedAt(entry) != DateTimeOffset.MinValue;

    private static DateTimeOffset UpdatedAt(JsonElement entry) =>
        entry.TryGetProperty("updatedAtUtc", out var value) && value.ValueKind == JsonValueKind.String &&
        value.TryGetDateTimeOffset(out var date) ? date : DateTimeOffset.MinValue;

    private static string? String(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void ValidateLetters(StageLettersMirror snapshot)
    {
        if (!StageProtocol.ValidId(snapshot.AdapterId) || !StageProtocol.ValidId(snapshot.MainChannelId) ||
            snapshot.IndexRevision < 0 || snapshot.Items.Count > MaxItems ||
            snapshot.Items.Select(item => item.LetterId).Distinct(StringComparer.Ordinal).Count() != snapshot.Items.Count ||
            snapshot.Items.Count(item => item.Status == "active") > 1 ||
            snapshot.Items.Any(item => !StageProtocol.ValidId(item.LetterId) ||
                item.Status is not ("active" or "sealed") || item.TurnCount < 0 || item.Title is not { Length: <= 500 } ||
                item.Preview is not { Length: <= 4000 } || item.Turns is { Length: > 1000 } ||
                item.Turns?.Any(turn => turn.ValueKind != JsonValueKind.Object || turn.GetRawText().Length > 160000) == true))
            throw new ArgumentException("Invalid letter index snapshot.", nameof(snapshot));
    }

    private string PathFor(string roleId, string file)
    {
        if (!StageProtocol.ValidId(roleId) || roleId.Contains(':') || roleId[0] == '.' || roleId[^1] == '.')
            throw new ArgumentException("Invalid role identifier.", nameof(roleId));
        var stem = roleId.Split('.', 2)[0].ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                                stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsAsciiDigit(stem[3]))
            throw new ArgumentException("Invalid role identifier.", nameof(roleId));
        var role = Path.Combine(profileRoot, roleId);
        var backends = Path.Combine(role, "backends");
        var directory = backend is null ? role : Path.Combine(backends, backend);
        var path = Path.Combine(directory, file);
        var paths = backend is null ? new[] { profileRoot, role, path } : [profileRoot, role, backends, directory, path];
        foreach (string current in paths)
        {
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("MIRROR_REPARSE_POINT");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return path;
    }

    private static T? Read<T>(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return stream.Length > MaxDocumentBytes ? default : JsonSerializer.Deserialize<T>(stream, StageProtocol.Json);
        }
        catch (FileNotFoundException) { return default; }
        catch (DirectoryNotFoundException) { return default; }
        catch (JsonException) { return default; }
    }

    private static void Write<T>(string path, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, StageProtocol.Json);
        if (bytes.Length > MaxDocumentBytes) throw new IOException("MIRROR_SIZE_EXCEEDED");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
