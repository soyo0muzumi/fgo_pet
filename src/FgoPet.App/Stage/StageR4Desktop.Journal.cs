using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media.Imaging;
using FgoPet.App.Windowing;
using FgoPet.UiSdk;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private async ValueTask<WebSurfaceCommandResult> DiaryCommandAsync(
        TransparentPropWindow window, (string Role, string? Backend) scope,
        WebSurfaceMessage message, CancellationToken token)
    {
        if (window.IsClosed || scope != bridge.DiaryScope()) return Fail();
        if (message.Type == "journal.read")
        {
            var entries = bridge.ReadPrivateDiary();
            var position = bridge.ReadDiaryPosition();
            return scope == bridge.DiaryScope() ? Ok(new { entries, position }) : Fail();
        }
        if (message.Type == "journal.position")
        {
            if (Field(message.Payload, "entryId") is not { } id ||
                Number(message.Payload, "offset") is not (>= 0 and <= 16000) ||
                Field(message.Payload, "date") is not { Length: 10 } date ||
                Field(message.Payload, "calendarMonth") is not { Length: 7 } month) return Fail();
            var position = new JournalPosition(id, (int)Number(message.Payload, "offset")!.Value,
                Field(message.Payload, "assetId"), date, month);
            return bridge.SaveDiaryPosition(scope, position) ? Ok() : Fail();
        }
        if (message.Type == "journal.image.read")
        {
            var result = await ReadDiaryAssetAsync(Field(message.Payload, "entryId"), Field(message.Payload, "assetId"), token);
            return !window.IsClosed && scope == bridge.DiaryScope() ? result : Fail();
        }
        return Fail();
    }

    // The journal can refer only to artwork already deposited in its role's local asset cache.
    // Never interpret paths or URLs supplied by diary records or the browser.
    private async Task<WebSurfaceCommandResult> ReadDiaryAssetAsync(
        string? entryId, string? assetId, CancellationToken token)
    {
        if (!SafeJournalAssetId(entryId) || !SafeJournalAssetId(assetId))
            return Fail("JOURNAL_IMAGE_UNAVAILABLE");
        var entry = bridge.ReadPrivateDiary().FirstOrDefault(row => Field(row, "id") == entryId);
        if (entry.ValueKind != JsonValueKind.Object ||
            !entry.TryGetProperty("attachments", out var attachments) || attachments.ValueKind != JsonValueKind.Array)
            return Fail("JOURNAL_IMAGE_UNAVAILABLE");
        var item = attachments.EnumerateArray().Take(4).FirstOrDefault(row => row.ValueKind == JsonValueKind.Object && Field(row, "id") == assetId);
        if (item.ValueKind != JsonValueKind.Object) return Fail("JOURNAL_IMAGE_UNAVAILABLE");
        var role = Field(entry, "roleId");
        var sha = Field(item, "sha256");
        if (!SafeJournalAssetId(role) || sha is not { Length: 64 } || !sha.All(Uri.IsHexDigit) ||
            Field(item, "kind") != "image")
            return Fail("JOURNAL_IMAGE_UNAVAILABLE");
        var mime = Field(item, "contentType");
        var ext = mime switch { "image/png" => ".png", "image/jpeg" => ".jpg", _ => null };
        if (ext is null) return Fail("JOURNAL_IMAGE_UNAVAILABLE");

        var cache = Path.Combine(paths.StorageRoot, "journal-assets");
        var roleCache = Path.Combine(cache, role!);
        var file = Path.Combine(roleCache, sha.ToLowerInvariant() + ext);
        const int limit = 2 * 1024 * 1024;
        try
        {
            foreach (var path in new[] { cache, roleCache, file })
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return Fail("JOURNAL_IMAGE_UNAVAILABLE");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
            if (stream.Length is <= 0 or > limit) return Fail("JOURNAL_IMAGE_UNAVAILABLE");
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes, token);
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), sha, StringComparison.OrdinalIgnoreCase))
                return Fail("JOURNAL_IMAGE_UNAVAILABLE");
            if (mime == "image/png" && (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10})) ||
                mime == "image/jpeg" && (bytes.Length < 4 || bytes[0] != 255 || bytes[1] != 216))
                return Fail("JOURNAL_IMAGE_UNAVAILABLE");
            using var image = new MemoryStream(bytes, writable: false);
            var decoder = BitmapDecoder.Create(image, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            if (decoder.Frames.Count != 1 || decoder.Frames[0].PixelWidth is <= 0 or > 4096 ||
                decoder.Frames[0].PixelHeight is <= 0 or > 4096)
                return Fail("JOURNAL_IMAGE_UNAVAILABLE");
            return Ok(new { src = "data:" + mime + ";base64," + Convert.ToBase64String(bytes) });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException or ArgumentException)
        {
            return Fail("JOURNAL_IMAGE_UNAVAILABLE");
        }
    }

    private static bool SafeJournalAssetId(string? id) => id is { Length: > 0 and <= 128 } &&
        id is not ("." or "..") && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');
}
