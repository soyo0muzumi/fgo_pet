using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FgoPet.Core.Packs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StagePackAction([property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("description")] string Description);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StagePackFile([property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("sha256")] string Sha256);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StagePackSticker([property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("label")] string Label, [property: JsonPropertyName("intent")] string Intent,
    [property: JsonPropertyName("image")] StagePackFile Image);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StagePackManifest
{
    [JsonPropertyName("actions")]
    public IReadOnlyList<StagePackAction> Actions { get; init; } = [];
    [JsonPropertyName("emotions")]
    public IReadOnlyList<string> Emotions { get; init; } = [];
    [JsonPropertyName("stickers")]
    public IReadOnlyList<StagePackSticker> Stickers { get; init; } = [];
    [JsonPropertyName("chibi")]
    public StagePackFile? Chibi { get; init; }

    internal void Validate(IReadOnlyList<string> files)
    {
        if (Actions is not { Count: <= 64 } || Emotions is not { Count: <= 64 } || Stickers is not { Count: <= 64 } ||
            Actions.Any(action => action is null || !Id(action.Id) || !Label(action.Description)) ||
            Emotions.Any(id => !Id(id)) ||
            Stickers.Any(sticker => sticker is null || !Id(sticker.Id) || !Label(sticker.Label) || !Id(sticker.Intent) ||
                !ValidFile(sticker.Image, ".png")) ||
            (Chibi is not null && !ValidFile(Chibi, ".json")) ||
            Actions.Select(action => action.Id).Distinct(StringComparer.Ordinal).Count() != Actions.Count ||
            Emotions.Distinct(StringComparer.Ordinal).Count() != Emotions.Count ||
            Stickers.Select(sticker => sticker.Id).Distinct(StringComparer.Ordinal).Count() != Stickers.Count)
            throw new PackFailureException(new PackFailure(PackErrorCode.ManifestMalformed, "Invalid stage asset declaration."));

        bool ValidFile(StagePackFile? asset, string extension) =>
            asset?.Path is { Length: > 0 and <= 240 } path && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
            files.Contains(path, StringComparer.Ordinal) &&
            asset.Sha256 is { Length: 64 } sha && sha.All(Uri.IsHexDigit);
    }

    private static bool Id(string? value) => value is { Length: > 0 and <= 96 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool Label(string? value) => value is { Length: > 0 and <= 240 } && !value.Any(char.IsControl);
}

public static class StagePackAssets
{
    private const string PngPrefix = "data:image/png;base64,";
    public static byte[] ReadVerified(string root, StagePackFile asset, int maxBytes)
    {
        var bytes = ReadFile(root, asset.Path, maxBytes);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(asset.Sha256)))
            throw new InvalidDataException("Stage asset hash mismatch.");
        return bytes;
    }

    public static byte[] ReadFile(string root, string relative, int maxBytes)
    {
        if (relative.Split('/').Any(piece => piece is "" or "." or ".." || piece.Contains(':') || piece.Contains('\\')))
            throw new InvalidDataException("Invalid stage asset path.");
        var path = Path.GetFullPath(root);
        for (var ancestor = new DirectoryInfo(path); ancestor is not null; ancestor = ancestor.Parent)
            RejectLink(ancestor.FullName);
        foreach (var piece in relative.Split('/'))
        {
            path = Path.Combine(path, piece);
            RejectLink(path);
        }
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length < 1 || input.Length > maxBytes) throw new InvalidDataException("Invalid stage asset size.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;

        static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Stage asset reparse point denied.");
        }
    }

    public static void ValidatePng(ReadOnlySpan<byte> data)
    {
        if (data.Length < 33 || !data[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
            !data.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data[16..]) is 0 or > 2048 ||
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data[20..]) is 0 or > 2048)
            throw new InvalidDataException("Invalid stage PNG.");
    }

    public static JsonElement ReadChibi(string root, StagePackFile asset)
    {
        using var json = JsonDocument.Parse(ReadVerified(root, asset, 64 * 1024 * 1024),
            new JsonDocumentOptions { MaxDepth = 24 });
        var data = json.RootElement;
        var clips = Object(data, "clips");
        var atlas = Object(data, "faceAtlas");
        if (String(atlas, "schema") != "chibi-face-atlas/1" ||
            !Pair(atlas, "crop_origin_px") || !Pair(Object(atlas, "ref_head_anchor"), "center_px"))
            throw new InvalidDataException("Invalid stage face atlas.");
        var maps = Object(data, "clipPngUris");
        string[] clipIds = ["sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land"];
        if (clips.EnumerateObject().Count() != clipIds.Length || maps.EnumerateObject().Count() != clipIds.Length)
            throw new InvalidDataException("Unexpected stage clip.");
        foreach (var clip in clipIds)
        {
            var document = Object(clips, clip);
            if (String(document, "schema") != "chibi-clip/2" || String(document, "clip") != clip ||
                !document.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array ||
                frames.GetArrayLength() is < 1 or > 240)
                throw new InvalidDataException("Invalid stage clip.");
            var output = Object(document, "output");
            if (Int(output, "fps") != 12 || Int(output, "frame_count") != frames.GetArrayLength())
                throw new InvalidDataException("Invalid stage frame timing.");
            var overlay = Object(document, "face_overlay");
            if (!overlay.TryGetProperty("eligible_segments", out var eligible) || eligible.ValueKind != JsonValueKind.Array ||
                eligible.GetArrayLength() > 16 || eligible.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
                throw new InvalidDataException("Invalid stage face overlay.");
            var indexInClip = 0;
            foreach (var frame in frames.EnumerateArray())
            {
                if (Int(frame, "index") != ++indexInClip ||
                    frame.TryGetProperty("head_anchor", out var head) && head.ValueKind != JsonValueKind.Null && !Pair(head, "center_px"))
                    throw new InvalidDataException("Invalid stage frame.");
            }
            var segments = Object(document, "segments");
            foreach (var segment in segments.EnumerateObject())
            {
                int start = Int(segment.Value, "start_frame"), end = Int(segment.Value, "end_frame");
                if (start < 1 || end < start || end > frames.GetArrayLength())
                    throw new InvalidDataException("Invalid stage clip segment.");
            }
            var rendered = Object(maps, clip).EnumerateObject().ToArray();
            if (rendered.Length is 0 || rendered.Length > frames.GetArrayLength())
                throw new InvalidDataException("Missing stage frame image.");
            foreach (var frame in rendered)
            {
                if (!int.TryParse(frame.Name, out int index) || index < 1 || index > frames.GetArrayLength())
                    throw new InvalidDataException("Invalid stage frame index.");
                Png(frame.Value);
            }
        }
        foreach (var group in new[] { "facePatchUris", "propUris" })
        {
            var entries = Object(data, group).EnumerateObject().ToArray();
            if (entries.Length is < 1 or > 96 || entries.Any(entry => entry.Name.Length is < 1 or > 96 ||
                !entry.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
                throw new InvalidDataException("Invalid stage image map.");
            foreach (var entry in entries) Png(entry.Value);
        }
        if (!Object(data, "facePatchUris").TryGetProperty("ordinary_closed", out _) ||
            !data.TryGetProperty("fgMaskUri", out var mask))
            throw new InvalidDataException("Missing stage face images.");
        Png(mask);
        return data.Clone();

        static JsonElement Object(JsonElement parent, string key) =>
            parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Object ? value : throw new InvalidDataException("Invalid stage bundle.");
        static string? String(JsonElement parent, string key) =>
            parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        static int Int(JsonElement parent, string key) =>
            parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1;
        static bool Pair(JsonElement parent, string key) => parent.ValueKind == JsonValueKind.Object &&
            parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array &&
            value.GetArrayLength() == 2 && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number &&
                v.TryGetDouble(out var n) && double.IsFinite(n) && Math.Abs(n) <= 4096);
        static void Png(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: <= 4_200_000 } uri ||
                !uri.StartsWith(PngPrefix, StringComparison.Ordinal))
                throw new InvalidDataException("Only embedded PNG images are allowed.");
            ValidatePng(Convert.FromBase64String(uri[PngPrefix.Length..]));
        }
    }
}
