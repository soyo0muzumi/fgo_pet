using System.IO;
using System.Text.Json;
using FgoPet.App.Privacy;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed class StagePortableData(Func<string> getStageRoot) : IStageDataExportSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public JsonElement Read(CancellationToken cancellationToken)
    {
        return JsonSerializer.SerializeToElement(ReadRoles(getStageRoot(), cancellationToken), Json);
    }

    private static IEnumerable<object> ReadRoles(string stageRoot, CancellationToken cancellationToken)
    {
        var directory = new DirectoryInfo(Path.Combine(stageRoot, "profile"));
        if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            yield break;

        var profiles = new JsonCompanionProfileStore(stageRoot);
        var mirrors = new StageOfflineMirrors(stageRoot);
        foreach (var role in directory.EnumerateDirectories().OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (role.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            string roleId = role.Name;
            if (!File.Exists(Path.Combine(role.FullName, "relationship-profile.v1.json")) &&
                !File.Exists(Path.Combine(role.FullName, "letters-mirror.json")) &&
                !File.Exists(Path.Combine(role.FullName, "journal-mirror.json")) &&
                mirrors.ForBackend("hermes").LastSnapshotChange(roleId) == DateTimeOffset.MinValue &&
                mirrors.ForBackend("dsh").LastSnapshotChange(roleId) == DateTimeOffset.MinValue) continue;

            var profile = profiles.Read(roleId);
            var overlays = profile.MemoryCorrections.Select(item => new StageMemoOverlay(item.EntryId,
                item.WrongClaim, item.CorrectedFact, item.UpdatedAtUtc, item.SyncState == "pending_sync")).ToArray();
            var letters = mirrors.ReadLetters(roleId);
            yield return new
            {
                roleId, relationshipProfile = profile,
                journal = mirrors.ReadJournal(roleId, overlays: overlays).Select(ProjectJournal).ToArray(),
                letters = ProjectLetters(letters),
                backends = new[] { "hermes", "dsh" }.Select(backend => (backend, mirror: mirrors.ForBackend(backend)))
                    .Where(item => item.mirror.LastSnapshotChange(roleId) != DateTimeOffset.MinValue)
                    .Select(item => new
                    {
                        backend = item.backend,
                        letters = ProjectLetters(item.mirror.ReadLetters(roleId)),
                        journal = item.mirror.ReadJournal(roleId).Select(ProjectJournal).ToArray(),
                    }).ToArray(),
            };
        }
    }

    private static object ProjectLetters(StageLettersMirror letters) => new
    {
        letters.MainChannelId, letters.IndexRevision,
        items = letters.Items.Select(item => new
        {
            item.LetterId, item.Title, item.Preview, item.Status, item.UpdatedAtUtc, item.TurnCount,
            item.ResumedFromLetterId, item.ResumedFromTitle,
            turns = item.Turns?.Select(turn => TextFields(turn, "turnId", "role", "modality", "text",
                "transcript", "emotion", "actionId", "stickerId", "createdAtUtc")).ToArray(),
        }).ToArray(),
    };

    private static object ProjectJournal(JsonElement entry)
    {
        var data = TextFields(entry, "id", "roleId", "chapter", "title", "bodyMarkdown", "mood", "stickerId",
            "verificationStatus", "originalClaim", "createdAtUtc", "updatedAtUtc");
        if (entry.TryGetProperty("source", out var source) && source.ValueKind == JsonValueKind.Object)
        {
            var fields = TextFields(source, "platform", "title", "capturedAtUtc");
            if (source.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String &&
                Uri.TryCreate(url.GetString(), UriKind.Absolute, out var link) &&
                link.Scheme is "https" or "http" && link.UserInfo.Length == 0)
                fields["url"] = url;
            data["source"] = JsonSerializer.SerializeToElement(fields);
        }
        return data;
    }

    private static Dictionary<string, JsonElement> TextFields(JsonElement record, params string[] keys)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (record.ValueKind != JsonValueKind.Object) return fields;
        foreach (string key in keys)
            if (record.TryGetProperty(key, out var element) && element.ValueKind is JsonValueKind.String or JsonValueKind.Null)
                fields[key] = element;
        return fields;
    }
}
