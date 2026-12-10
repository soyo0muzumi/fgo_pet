using System.Buffers;
using System.Buffers.Text;
using System.Globalization;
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

public sealed record StageClipSlice(long Offset, int Length, byte[] Sha256);

public sealed record StageChibiIndex(byte[] IndexUtf8, double RunSpeedDip, IReadOnlyDictionary<string, StageClipSlice> Clips);

public static class StagePackAssets
{
    private const string PngPrefix = "data:image/png;base64,";
    private const string WebpPrefix = "data:image/webp;base64,";
    private static readonly string[] CoreClips = ["sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land"];
    private static readonly string[] ExtraClips = ["holding_letter", "pending_cue", "catch", "react_touch", "thinking",
        "nod", "peek_side", "stretch_yawn"];

    public static byte[] ReadVerified(string root, StagePackFile asset, int maxBytes)
    {
        var bytes = ReadFile(root, asset.Path, maxBytes);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(asset.Sha256)))
            throw new InvalidDataException("Stage asset hash mismatch.");
        return bytes;
    }

    public static byte[] ReadFile(string root, string relative, int maxBytes)
    {
        var path = ResolveSafePath(root, relative);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length < 1 || input.Length > maxBytes) throw new InvalidDataException("Invalid stage asset size.");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return bytes;
    }

    private static string ResolveSafePath(string root, string relative)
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
        return path;

        static void RejectLink(string candidate)
        {
            if ((File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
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

    public static StageChibiIndex OpenChibiIndex(string root, StagePackFile asset)
    {
        var utf8 = ReadVerified(root, asset, 64 * 1024 * 1024);
        var decodedScratch = new byte[3_200_000];
        byte[]? escapedScratch = null;
        JsonDocument? clipsDoc = null, faceAtlasDoc = null, fgMaskDoc = null, facePatchesDoc = null, propsDoc = null;
        var clipSlices = new Dictionary<string, (StageClipSlice Slice, int Count, int MaxFrameIndex)>(StringComparer.Ordinal);
        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { MaxDepth = 24 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new InvalidDataException("Invalid stage bundle.");
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new InvalidDataException("Invalid stage bundle.");
                var property = reader.GetString();
                if (!reader.Read()) throw new InvalidDataException("Invalid stage bundle.");
                switch (property)
                {
                    case "clips":
                        if (clipsDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        clipsDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "faceAtlas":
                        if (faceAtlasDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        faceAtlasDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "fgMaskUri":
                        if (fgMaskDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        fgMaskDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "facePatchUris":
                        if (facePatchesDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        facePatchesDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "propUris":
                        if (propsDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        propsDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "clipPngUris":
                        if (clipSlices.Count > 0) throw new InvalidDataException("Invalid stage bundle.");
                        ReadClipSlices(ref reader, utf8, decodedScratch, ref escapedScratch, clipSlices);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }
            if (clipsDoc is null || faceAtlasDoc is null || fgMaskDoc is null || facePatchesDoc is null || propsDoc is null)
                throw new InvalidDataException("Invalid stage bundle.");

            ValidateChibiParts(
                clipsDoc.RootElement,
                faceAtlasDoc.RootElement,
                fgMaskDoc.RootElement,
                facePatchesDoc.RootElement,
                propsDoc.RootElement,
                clipSlices);

            using var indexStream = new MemoryStream(128 * 1024);
            using (var writer = new Utf8JsonWriter(indexStream))
            {
                writer.WriteStartObject();
                writer.WritePropertyName("clips");
                clipsDoc.RootElement.WriteTo(writer);
                writer.WritePropertyName("clipIds");
                writer.WriteStartArray();
                foreach (var clipName in clipSlices.Keys)
                    writer.WriteStringValue(clipName);
                writer.WriteEndArray();
                writer.WritePropertyName("faceAtlas");
                faceAtlasDoc.RootElement.WriteTo(writer);
                writer.WritePropertyName("fgMaskUri");
                fgMaskDoc.RootElement.WriteTo(writer);
                writer.WritePropertyName("facePatchUris");
                facePatchesDoc.RootElement.WriteTo(writer);
                writer.WritePropertyName("propUris");
                propsDoc.RootElement.WriteTo(writer);
                writer.WriteEndObject();
            }

            var slices = clipSlices.ToDictionary(pair => pair.Key, pair => pair.Value.Slice, StringComparer.Ordinal);
            return new StageChibiIndex(indexStream.ToArray(), ComputeRunGroundSpeed(clipsDoc.RootElement), slices);
        }
        finally
        {
            clipsDoc?.Dispose();
            faceAtlasDoc?.Dispose();
            fgMaskDoc?.Dispose();
            facePatchesDoc?.Dispose();
            propsDoc?.Dispose();
        }
    }

    public static byte[] ReadVerifiedClipSlice(string root, StagePackFile asset, StageClipSlice slice)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(slice);
        var path = ResolveSafePath(root, asset.Path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length < 1 || input.Length > 64 * 1024 * 1024 ||
            slice.Offset < 0 || slice.Length <= 0 || slice.Offset > input.Length - slice.Length)
            throw new InvalidDataException("Invalid stage clip slice.");
        input.Seek(slice.Offset, SeekOrigin.Begin);
        var bytes = new byte[slice.Length];
        input.ReadExactly(bytes);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), slice.Sha256))
            throw new InvalidDataException("Stage clip slice hash mismatch.");
        return bytes;
    }

    public static JsonElement ReadChibi(string root, StagePackFile asset)
    {
        using var json = OpenChibi(root, asset);
        return json.RootElement.Clone();
    }

    public static JsonDocument OpenChibi(string root, StagePackFile asset)
    {
        var json = JsonDocument.Parse(ReadVerified(root, asset, 64 * 1024 * 1024),
            new JsonDocumentOptions { MaxDepth = 24 });
        try
        {
            ValidateChibi(json.RootElement);
            return json;
        }
        catch
        {
            json.Dispose();
            throw;
        }
    }

    private static void ReadClipSlices(
        ref Utf8JsonReader reader,
        byte[] utf8,
        byte[] decodedScratch,
        ref byte[]? escapedScratch,
        Dictionary<string, (StageClipSlice Slice, int Count, int MaxFrameIndex)> clipSlices)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new InvalidDataException("Invalid stage bundle.");
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) return;
            if (reader.TokenType != JsonTokenType.PropertyName)
                throw new InvalidDataException("Invalid stage clip map.");
            var clip = reader.GetString() ?? throw new InvalidDataException("Invalid stage clip.");
            if (clipSlices.ContainsKey(clip))
                throw new InvalidDataException("Unexpected stage clip.");
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new InvalidDataException("Invalid stage clip map.");
            long sliceStart = reader.TokenStartIndex;
            int renderedCount = 0;
            int maxFrameIndex = 0;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new InvalidDataException("Invalid stage frame map.");
                var frameName = reader.GetString();
                if (!int.TryParse(frameName, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index < 1)
                    throw new InvalidDataException("Invalid stage frame index.");
                if (index > maxFrameIndex) maxFrameIndex = index;
                renderedCount++;
                if (!reader.Read() || reader.TokenType != JsonTokenType.String)
                    throw new InvalidDataException("Only embedded PNG images are allowed.");
                ReadOnlySpan<byte> utf8Uri;
                if (!reader.ValueIsEscaped)
                    utf8Uri = reader.ValueSpan;
                else
                {
                    escapedScratch ??= new byte[4_200_000];
                    int copied = reader.CopyString(escapedScratch);
                    utf8Uri = escapedScratch.AsSpan(0, copied);
                }
                ValidateFrameImageUtf8(utf8Uri, decodedScratch);
            }
            if (renderedCount == 0)
                throw new InvalidDataException("Missing stage frame image.");
            long sliceEnd = reader.BytesConsumed;
            int sliceLength = checked((int)(sliceEnd - sliceStart));
            var sliceHash = SHA256.HashData(utf8.AsSpan((int)sliceStart, sliceLength));
            clipSlices.Add(clip, (new StageClipSlice(sliceStart, sliceLength, sliceHash), renderedCount, maxFrameIndex));
        }
    }

    private static double ComputeRunGroundSpeed(JsonElement clips)
    {
        if (clips.ValueKind != JsonValueKind.Object || !clips.TryGetProperty("run", out var run) ||
            !run.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array)
            return 175;
        double distance = 0;
        int frameCount = 0;
        foreach (var frame in frames.EnumerateArray())
        {
            if (!frame.TryGetProperty("root_delta_m", out var root) || root.ValueKind != JsonValueKind.Array ||
                root.GetArrayLength() != 3 || root[0].ValueKind != JsonValueKind.Number ||
                root[1].ValueKind != JsonValueKind.Number || !root[0].TryGetDouble(out var x) ||
                !root[1].TryGetDouble(out var y) || !double.IsFinite(x) || !double.IsFinite(y)) continue;
            distance += Math.Sqrt(x * x + y * y);
            frameCount++;
        }
        // The D10 camera covers 1.32 m in the 260 DIP window. Run sprites play at 2.5x.
        return frameCount > 0 && distance > 0 ? Math.Clamp(distance / frameCount * 12 * 260 / 1.32 * 2.5, 35, 450) : 175;
    }

    private static void ValidateChibi(JsonElement data)
    {
        var clips = Object(data, "clips");
        var atlas = Object(data, "faceAtlas");
        var maps = Object(data, "clipPngUris");
        var facePatches = Object(data, "facePatchUris");
        var props = Object(data, "propUris");
        if (!data.TryGetProperty("fgMaskUri", out var mask))
            throw new InvalidDataException("Missing stage face images.");

        var renderedSummary = new Dictionary<string, (StageClipSlice Slice, int Count, int MaxFrameIndex)>(StringComparer.Ordinal);
        foreach (var entry in maps.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid stage clip map.");
            int count = 0, max = 0;
            foreach (var frame in entry.Value.EnumerateObject())
            {
                if (!int.TryParse(frame.Name, out int index) || index < 1)
                    throw new InvalidDataException("Invalid stage frame index.");
                if (index > max) max = index;
                count++;
                FrameImage(frame.Value);
            }
            if (count == 0) throw new InvalidDataException("Missing stage frame image.");
            renderedSummary[entry.Name] = (new StageClipSlice(0, 0, []), count, max);
        }
        ValidateChibiParts(clips, atlas, mask, facePatches, props, renderedSummary);
    }

    private static void ValidateChibiParts(
        JsonElement clips,
        JsonElement atlas,
        JsonElement mask,
        JsonElement facePatches,
        JsonElement props,
        IReadOnlyDictionary<string, (StageClipSlice Slice, int Count, int MaxFrameIndex)> renderedClips)
    {
        if (clips.ValueKind != JsonValueKind.Object || atlas.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid stage bundle.");
        if (String(atlas, "schema") != "chibi-face-atlas/1" ||
            !Pair(atlas, "crop_origin_px") || !Pair(Object(atlas, "ref_head_anchor"), "center_px"))
            throw new InvalidDataException("Invalid stage face atlas.");
        var clipIds = clips.EnumerateObject().Select(clip => clip.Name).ToArray();
        if (CoreClips.Any(id => !clipIds.Contains(id, StringComparer.Ordinal)) ||
            clipIds.Distinct(StringComparer.Ordinal).Count() != clipIds.Length ||
            clipIds.Any(id => !CoreClips.Contains(id, StringComparer.Ordinal) && !ExtraClips.Contains(id, StringComparer.Ordinal)) ||
            renderedClips.Count != clipIds.Length)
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
            if (!renderedClips.TryGetValue(clip, out var rendered) || rendered.Count is 0 ||
                rendered.Count > frames.GetArrayLength() || rendered.MaxFrameIndex > frames.GetArrayLength())
                throw new InvalidDataException("Invalid stage frame index.");
        }
        foreach (var group in new[] { facePatches, props })
        {
            if (group.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid stage bundle.");
            var entries = group.EnumerateObject().ToArray();
            if (entries.Length is < 1 or > 96 || entries.Any(entry => entry.Name.Length is < 1 or > 96 ||
                !entry.Name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
                throw new InvalidDataException("Invalid stage image map.");
            foreach (var entry in entries) Png(entry.Value);
        }
        if (facePatches.ValueKind != JsonValueKind.Object || !facePatches.TryGetProperty("ordinary_closed", out _))
            throw new InvalidDataException("Missing stage face images.");
        Png(mask);
    }

    private static JsonElement Object(JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Object ? value : throw new InvalidDataException("Invalid stage bundle.");

    private static string? String(JsonElement parent, string key) =>
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int Int(JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1;

    private static bool Pair(JsonElement parent, string key) => parent.ValueKind == JsonValueKind.Object &&
        parent.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array &&
        value.GetArrayLength() == 2 && value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number &&
            v.TryGetDouble(out var n) && double.IsFinite(n) && Math.Abs(n) <= 4096);

    private static void Png(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: <= 4_200_000 } uri ||
            !uri.StartsWith(PngPrefix, StringComparison.Ordinal))
            throw new InvalidDataException("Only embedded PNG images are allowed.");
        ValidatePng(Convert.FromBase64String(uri[PngPrefix.Length..]));
    }

    private static void FrameImage(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: <= 4_200_000 } uri ||
            !uri.StartsWith(WebpPrefix, StringComparison.Ordinal))
        {
            Png(value);
            return;
        }
        ValidateLosslessWebP(Convert.FromBase64String(uri[WebpPrefix.Length..]));
    }

    private static void ValidateFrameImageUtf8(ReadOnlySpan<byte> uriUtf8, Span<byte> decodedScratch)
    {
        if (uriUtf8.Length > 4_200_000)
            throw new InvalidDataException("Only embedded PNG images are allowed.");
        if (uriUtf8.StartsWith("data:image/webp;base64,"u8))
        {
            var base64 = uriUtf8["data:image/webp;base64,"u8.Length..];
            if (Base64.DecodeFromUtf8(base64, decodedScratch, out int consumed, out int written) != OperationStatus.Done ||
                consumed != base64.Length)
                throw new FormatException("Invalid base64 stage WebP image.");
            ValidateLosslessWebP(decodedScratch[..written]);
            return;
        }
        if (uriUtf8.StartsWith("data:image/png;base64,"u8))
        {
            var base64 = uriUtf8["data:image/png;base64,"u8.Length..];
            if (Base64.DecodeFromUtf8(base64, decodedScratch, out int consumed, out int written) != OperationStatus.Done ||
                consumed != base64.Length)
                throw new FormatException("Invalid base64 stage PNG image.");
            ValidatePng(decodedScratch[..written]);
            return;
        }
        throw new InvalidDataException("Only embedded PNG images are allowed.");
    }

    private static void ValidateLosslessWebP(ReadOnlySpan<byte> data)
    {
        if (data.Length < 26 || !data[..4].SequenceEqual("RIFF"u8) || Read32(data[4..]) != data.Length - 8 ||
            !data.Slice(8, 8).SequenceEqual("WEBPVP8L"u8) || data[20] != 0x2f)
            throw new InvalidDataException("Invalid lossless stage WebP.");
        uint encodedLength = Read32(data[16..]);
        uint header = Read32(data[21..]);
        if (encodedLength < 5 || encodedLength > data.Length - 20 ||
            encodedLength + (encodedLength & 1) != data.Length - 20 ||
            (header & 0x3fff) >= 2048 || ((header >> 14) & 0x3fff) >= 2048 || (header >> 29) != 0)
            throw new InvalidDataException("Invalid lossless stage WebP dimensions or length.");

        static uint Read32(ReadOnlySpan<byte> bytes) =>
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes);
    }
}
