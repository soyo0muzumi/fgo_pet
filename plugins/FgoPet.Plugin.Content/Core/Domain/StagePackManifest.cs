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

    [JsonPropertyName("handoff")]
    public StageHandoffPack? Handoff { get; init; }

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

        Handoff?.Validate(files);

        bool ValidFile(StagePackFile? asset, string extension) =>
            asset?.Path is { Length: > 0 and <= 240 } path && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) &&
            files.Contains(path, StringComparer.Ordinal) &&
            asset.Sha256 is { Length: 64 } sha && sha.All(Uri.IsHexDigit);
    }

    private static bool Id(string? value) => value is { Length: > 0 and <= 96 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private static bool Label(string? value) => value is { Length: > 0 and <= 240 } && !value.Any(char.IsControl);
}

public sealed record StageClipSlice(long Offset, int Length, byte[] Sha256, string? RelativePath = null)
{
    internal StageClipSlice? Tail { get; init; }
}

public sealed record StageChibiIndex(byte[] IndexUtf8, double RunSpeedDip, IReadOnlyDictionary<string, StageClipSlice> Clips);

public static class StagePackAssets
{
    private const string PngPrefix = "data:image/png;base64,";
    private const string WebpPrefix = "data:image/webp;base64,";
    private const int MaxShardBytes = 16 * 1024 * 1024;
    private static readonly Dictionary<string, (int Frames, string Segment)> RestCycle = new(StringComparer.Ordinal)
    {
        ["tired_enter"] = (84,"once"), ["tired_hold"] = (96,"loop"), ["tired_exit"] = (60,"once"),
        ["rest_lower"] = (96,"once"), ["rest_seat"] = (48,"loop"), ["rest_recline"] = (82,"once"),
        ["rest_sleep"] = (50,"loop"), ["rest_wake"] = (36,"once"),
        ["rest_rise"] = (84,"once"), ["rest_stand"] = (84,"once")
    };
    private static readonly string[] CoreClips = ["sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land"];
    private static readonly string[] ExtraClips = [
        "holding_letter", "letter_enter", "letter_exit", "pending_cue", "catch", "react_touch", "thinking",
        "nod", "peek_side", "stretch_yawn",
        "ankle-drag", "drag_collar", "drag_head", "drag_torso", "drag_hand", "drag_leg",
        "head_pat", "poke_cheek", "react_touch_alt", "react_hand", "react_leg",
        "idle_tidy", "idle_shift", "land_dizzy", "focus_enter", "focus_work", "focus_exit",
        .. RestCycle.Keys
    ];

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
        JsonDocument? clipsDoc = null, faceAtlasDoc = null, fgMaskDoc = null, facePatchesDoc = null, propsDoc = null,
            interactionDoc = null, clipFilesDoc = null;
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
                    case "clipFiles":
                        if (clipFilesDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        clipFilesDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    case "interaction":
                        if (interactionDoc is not null) throw new InvalidDataException("Invalid stage bundle.");
                        interactionDoc = JsonDocument.ParseValue(ref reader);
                        break;
                    default:
                        reader.Skip();
                        break;
                }
            }
            if (clipsDoc is null || faceAtlasDoc is null || fgMaskDoc is null || facePatchesDoc is null || propsDoc is null)
                throw new InvalidDataException("Invalid stage bundle.");
            if (clipFilesDoc is not null)
                ReadExternalClipSlices(root, clipFilesDoc.RootElement, decodedScratch, ref escapedScratch, clipSlices);
            if (interactionDoc is not null)
                ValidateInteraction(interactionDoc.RootElement);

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
                if (interactionDoc is not null)
                {
                    writer.WritePropertyName("interaction");
                    interactionDoc.RootElement.WriteTo(writer);
                }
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
            interactionDoc?.Dispose();
            clipFilesDoc?.Dispose();
        }
    }

    public static byte[] ReadVerifiedClipSlice(string root, StagePackFile asset, StageClipSlice slice)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(slice);
        var relative = slice.RelativePath ?? asset.Path;
        var maxBytes = slice.RelativePath is not null ? MaxShardBytes : 64 * 1024 * 1024;
        var path = ResolveSafePath(root, relative);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length < 1 || input.Length > maxBytes ||
            slice.Offset < 0 || slice.Length <= 0 || slice.Offset > input.Length - slice.Length)
            throw new InvalidDataException("Invalid stage clip slice.");
        input.Seek(slice.Offset, SeekOrigin.Begin);
        var bytes = new byte[slice.Length];
        input.ReadExactly(bytes);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), slice.Sha256))
            throw new InvalidDataException("Stage clip slice hash mismatch.");
        if (slice.Tail is not { } tail) return bytes;
        // Both maps were independently parsed with disjoint, contiguous indices.
        // Recheck both identities on every load before joining the object interiors.
        var remaining = ReadVerifiedClipSlice(root, asset, tail);
        var combined = new byte[bytes.Length + remaining.Length - 1];
        bytes.AsSpan(0, bytes.Length - 1).CopyTo(combined);
        combined[bytes.Length - 1] = (byte)',';
        remaining.AsSpan(1).CopyTo(combined.AsSpan(bytes.Length));
        return combined;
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
            var frameIndices = new HashSet<int>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new InvalidDataException("Invalid stage frame map.");
                var frameName = reader.GetString();
                if (!TryAddFrame(frameName, frameIndices, out var index))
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
            var frameIndices = new HashSet<int>();
            foreach (var frame in entry.Value.EnumerateObject())
            {
                if (!TryAddFrame(frame.Name, frameIndices, out var index))
                    throw new InvalidDataException("Invalid stage frame index.");
                if (index > max) max = index;
                count++;
                FrameImage(frame.Value);
            }
            if (count == 0) throw new InvalidDataException("Missing stage frame image.");
            renderedSummary[entry.Name] = (new StageClipSlice(0, 0, []), count, max);
        }
        ValidateChibiParts(clips, atlas, mask, facePatches, props, renderedSummary);
        if (data.TryGetProperty("interaction", out var interaction) && interaction.ValueKind != JsonValueKind.Null)
            ValidateInteraction(interaction);
    }

    private static void ReadExternalClipSlices(
        string root,
        JsonElement clipFiles,
        byte[] decodedScratch,
        ref byte[]? escapedScratch,
        Dictionary<string, (StageClipSlice Slice, int Count, int MaxFrameIndex)> clipSlices)
    {
        if (clipFiles.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid stage clipFiles map.");
        var entries = clipFiles.EnumerateObject().ToArray();
        if (entries.Length is < 1 or > 64)
            throw new InvalidDataException("Invalid stage clipFiles count.");
        var split = entries.Any(e => e.NameEquals("thinking_tail"));
        if (split && !entries.Any(e => e.NameEquals("thinking")))
            throw new InvalidDataException("Missing first thought shard.");

        foreach (var entry in entries)
        {
            var clip = entry.Name;
            if (clipSlices.ContainsKey(clip))
                throw new InvalidDataException("Duplicate stage clip.");
            if (entry.Value.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid stage clipFile descriptor.");
            var path = String(entry.Value, "path");
            var sha256 = String(entry.Value, "sha256");
            if (path is not { Length: > 0 and <= 240 } ||
                !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                sha256 is not { Length: 64 } || !sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid stage clipFile descriptor.");

            var shardBytes = ReadVerified(root, new StagePackFile(path, sha256), MaxShardBytes);
            var reader = new Utf8JsonReader(shardBytes, new JsonReaderOptions { MaxDepth = 8 });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new InvalidDataException("Invalid stage clip shard.");

            int renderedCount = 0;
            int maxFrameIndex = 0;
            var frameIndices = new HashSet<int>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject) break;
                if (reader.TokenType != JsonTokenType.PropertyName)
                    throw new InvalidDataException("Invalid stage frame map.");
                var frameName = reader.GetString();
                if (!TryAddFrame(frameName, frameIndices, out var index))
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
            if (renderedCount == 0 || reader.Read())
                throw new InvalidDataException("Invalid stage clip shard.");
            if (split && clip is "thinking" or "thinking_tail")
            {
                var first = clip == "thinking" ? 1 : 97;
                if (shardBytes[0] != '{' || shardBytes[^1] != '}' || renderedCount != 96 ||
                    !frameIndices.SetEquals(Enumerable.Range(first, 96)))
                    throw new InvalidDataException("Invalid thought shard range.");
            }

            clipSlices.Add(clip, (new StageClipSlice(0, shardBytes.Length, Convert.FromHexString(sha256), path), renderedCount, maxFrameIndex));
        }
        if (split)
        {
            var first = clipSlices["thinking"].Slice;
            var second = clipSlices["thinking_tail"].Slice;
            clipSlices.Remove("thinking_tail");
            clipSlices["thinking"] = (first with { Tail = second }, 192, 192);
        }
    }

    private static void ValidateInteraction(JsonElement interaction)
    {
        if (interaction.ValueKind != JsonValueKind.Object ||
            String(interaction, "schema") != "chibi-interaction/1")
            throw new InvalidDataException("Invalid stage interaction schema.");

        if (interaction.TryGetProperty("default_drag_zone", out var defZone) && defZone.ValueKind != JsonValueKind.Null)
        {
            if (defZone.ValueKind != JsonValueKind.String || !IsDragZoneId(defZone.GetString()))
                throw new InvalidDataException("Invalid stage default_drag_zone.");
        }

        if (!interaction.TryGetProperty("zones", out var zones) || zones.ValueKind != JsonValueKind.Array ||
            zones.GetArrayLength() is < 1 or > 12)
            throw new InvalidDataException("Invalid stage interaction zones.");

        var seenZones = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in zones.EnumerateArray())
        {
            if (zone.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Invalid stage interaction zone.");
            var id = String(zone, "id");
            if (id is null || !IsAnyZoneId(id) || !seenZones.Add(id))
                throw new InvalidDataException("Invalid stage interaction zone id.");
            int priority = Int(zone, "priority");
            if (priority is < 0 or > 100)
                throw new InvalidDataException("Invalid stage interaction priority.");

            if (zone.TryGetProperty("drag_alias", out var alias) && alias.ValueKind != JsonValueKind.Null)
            {
                if (alias.ValueKind != JsonValueKind.String || !IsDragZoneId(alias.GetString()))
                    throw new InvalidDataException("Invalid stage interaction drag_alias.");
            }
            if (zone.TryGetProperty("sided", out var sided) &&
                sided.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new InvalidDataException("Invalid stage interaction sided flag.");

            ValidateHitSpec(Object(zone, "hit"));

            if (zone.TryGetProperty("pivot_px", out var pivotPx) && pivotPx.ValueKind != JsonValueKind.Null && !PairValue(pivotPx))
                throw new InvalidDataException("Invalid stage interaction pivot_px.");
            if (zone.TryGetProperty("pivot_socket", out var pivotSocket) && pivotSocket.ValueKind != JsonValueKind.Null)
            {
                if (pivotSocket.ValueKind == JsonValueKind.String)
                {
                    if (pivotSocket.GetString() is not { Length: > 0 and <= 64 })
                        throw new InvalidDataException("Invalid stage interaction pivot_socket.");
                }
                else if (pivotSocket.ValueKind == JsonValueKind.Object)
                {
                    foreach (var sideProp in pivotSocket.EnumerateObject())
                    {
                        if (sideProp.Name is not ("left" or "right") ||
                            sideProp.Value.ValueKind != JsonValueKind.String ||
                            sideProp.Value.GetString() is not { Length: > 0 and <= 64 })
                            throw new InvalidDataException("Invalid stage interaction pivot_socket.");
                    }
                }
                else throw new InvalidDataException("Invalid stage interaction pivot_socket.");
            }

            if (zone.TryGetProperty("drag", out var drag) && drag.ValueKind != JsonValueKind.Null)
            {
                if (drag.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid stage interaction drag config.");
                if (!IsAllowedClipId(String(drag, "clip")))
                    throw new InvalidDataException("Invalid stage interaction drag clip.");
                if (drag.TryGetProperty("fallback_clip", out var fb) && fb.ValueKind != JsonValueKind.Null &&
                    (fb.ValueKind != JsonValueKind.String || !IsAllowedClipId(fb.GetString())))
                    throw new InvalidDataException("Invalid stage interaction fallback_clip.");
                if (drag.TryGetProperty("authored_side", out var authored) && authored.ValueKind != JsonValueKind.Null &&
                    (authored.ValueKind != JsonValueKind.String || authored.GetString() is not ("left" or "right")))
                    throw new InvalidDataException("Invalid stage interaction authored_side.");
                if (drag.TryGetProperty("mirror_opposite_side", out var mirror) &&
                    mirror.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException("Invalid stage interaction mirror_opposite_side.");
                if (drag.TryGetProperty("anchor_lock_ms", out var lockMs) && lockMs.ValueKind != JsonValueKind.Null &&
                    (!FiniteDouble(lockMs, out var lockVal) || lockVal is < 0 or > 400))
                    throw new InvalidDataException("Invalid stage interaction anchor_lock_ms.");
                if (drag.TryGetProperty("long_hold_ms", out var holdMs) && holdMs.ValueKind != JsonValueKind.Null &&
                    (!FiniteDouble(holdMs, out var holdVal) || holdVal is < 500 or > 15000))
                    throw new InvalidDataException("Invalid stage interaction long_hold_ms.");
                if (drag.TryGetProperty("physics", out var physics) && physics.ValueKind != JsonValueKind.Null)
                {
                    if (physics.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Invalid stage interaction physics.");
                    if (physics.TryGetProperty("max_tilt_deg", out var tilt) && (!FiniteDouble(tilt, out var tiltVal) || tiltVal is < 0 or > 35))
                        throw new InvalidDataException("Invalid stage interaction max_tilt_deg.");
                    if (physics.TryGetProperty("stiffness", out var stiff) && (!FiniteDouble(stiff, out var stiffVal) || stiffVal is < 1 or > 60))
                        throw new InvalidDataException("Invalid stage interaction stiffness.");
                    if (physics.TryGetProperty("damping", out var damp) && (!FiniteDouble(damp, out var dampVal) || dampVal is < 0.1 or > 0.99))
                        throw new InvalidDataException("Invalid stage interaction damping.");
                }
            }

            if (zone.TryGetProperty("tap", out var tap) && tap.ValueKind != JsonValueKind.Null)
            {
                if (tap.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Invalid stage interaction tap config.");
                bool hasClip = false;
                if (tap.TryGetProperty("clip", out var tClip) && tClip.ValueKind != JsonValueKind.Null)
                {
                    if (tClip.ValueKind != JsonValueKind.String || !IsAllowedClipId(tClip.GetString()))
                        throw new InvalidDataException("Invalid stage interaction tap clip.");
                    hasClip = true;
                }
                if (tap.TryGetProperty("clips", out var tClips) && tClips.ValueKind != JsonValueKind.Null)
                {
                    if (tClips.ValueKind != JsonValueKind.Array || tClips.GetArrayLength() is < 1 or > 4 ||
                        tClips.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String || !IsAllowedClipId(v.GetString())))
                        throw new InvalidDataException("Invalid stage interaction tap clips.");
                    hasClip = true;
                }
                if (!hasClip)
                    throw new InvalidDataException("Missing stage interaction tap clip.");
                if (tap.TryGetProperty("emotion", out var emotion) && emotion.ValueKind != JsonValueKind.Null &&
                    (emotion.ValueKind != JsonValueKind.String || emotion.GetString() is not { Length: > 0 and <= 32 }))
                    throw new InvalidDataException("Invalid stage interaction tap emotion.");
                if (tap.TryGetProperty("rub_loop", out var rubLoop) &&
                    rubLoop.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    throw new InvalidDataException("Invalid stage interaction rub_loop.");
                if (tap.TryGetProperty("cooldown_ms", out var cooldown) && cooldown.ValueKind != JsonValueKind.Null &&
                    (!FiniteDouble(cooldown, out var cdVal) || cdVal is < 0 or > 10000))
                    throw new InvalidDataException("Invalid stage interaction cooldown_ms.");
            }
        }

        if (interaction.TryGetProperty("idle_fidgets", out var fidgets) && fidgets.ValueKind != JsonValueKind.Null)
        {
            if (fidgets.ValueKind != JsonValueKind.Array || fidgets.GetArrayLength() > 8)
                throw new InvalidDataException("Invalid stage interaction idle_fidgets.");
            foreach (var fidget in fidgets.EnumerateArray())
            {
                if (fidget.ValueKind != JsonValueKind.Object ||
                    !IsAllowedClipId(String(fidget, "clip")) ||
                    !fidget.TryGetProperty("weight", out var weight) || !FiniteDouble(weight, out var weightVal) || weightVal is < 1 or > 100 ||
                    !fidget.TryGetProperty("min_gap_sec", out var gap) || !FiniteDouble(gap, out var gapVal) || gapVal is < 5 or > 600)
                    throw new InvalidDataException("Invalid stage interaction idle_fidget.");
            }
        }
    }

    private static void ValidateHitSpec(JsonElement hit)
    {
        bool hasShape = false;
        if (hit.TryGetProperty("left", out var left))
        {
            ValidateSingleHitShape(left);
            hasShape = true;
        }
        if (hit.TryGetProperty("right", out var right))
        {
            ValidateSingleHitShape(right);
            hasShape = true;
        }
        if (!hasShape) ValidateSingleHitShape(hit);
    }

    private static void ValidateSingleHitShape(JsonElement shape)
    {
        if (shape.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid stage hit shape.");
        bool hasAnchor = shape.TryGetProperty("anchor", out var anchor) && anchor.ValueKind == JsonValueKind.String &&
                         anchor.GetString() is { Length: > 0 and <= 64 };
        bool hasSocket = shape.TryGetProperty("socket", out var socket) && socket.ValueKind == JsonValueKind.String &&
                         socket.GetString() is { Length: > 0 and <= 64 };
        bool hasBbox = false;
        if (shape.TryGetProperty("bbox_norm", out var bbox))
        {
            if (bbox.ValueKind != JsonValueKind.Array || bbox.GetArrayLength() != 4)
                throw new InvalidDataException("Invalid stage hit bbox_norm.");
            var coords = new double[4];
            int idx = 0;
            foreach (var item in bbox.EnumerateArray())
            {
                if (!FiniteDouble(item, out var v) || v is < 0 or > 1)
                    throw new InvalidDataException("Invalid stage hit bbox_norm.");
                coords[idx++] = v;
            }
            if (coords[0] >= coords[2] || coords[1] >= coords[3])
                throw new InvalidDataException("Invalid stage hit bbox_norm.");
            hasBbox = true;
        }
        if (!hasAnchor && !hasSocket && !hasBbox)
            throw new InvalidDataException("Missing stage hit geometry.");
        if (shape.TryGetProperty("offset_px", out var offset) && !PairValue(offset))
            throw new InvalidDataException("Invalid stage hit offset_px.");
        if (shape.TryGetProperty("radius_px", out var radius) && (!FiniteDouble(radius, out var rVal) || rVal is <= 0 or > 1024))
            throw new InvalidDataException("Invalid stage hit radius_px.");
        if (shape.TryGetProperty("size_px", out var size) && (!PairValue(size) || size[0].GetDouble() <= 0 || size[1].GetDouble() <= 0))
            throw new InvalidDataException("Invalid stage hit size_px.");
    }

    private static bool IsDragZoneId(string? id) => id is "head" or "collar" or "torso" or "hand" or "leg";
    private static bool IsAnyZoneId(string? id) => IsDragZoneId(id) || id is "cheek";
    private static bool TryAddFrame(string? key, HashSet<int> seen, out int index) =>
        int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out index) && index is >= 1 and <= 240 &&
        key == index.ToString(CultureInfo.InvariantCulture) && seen.Add(index);

    private static void CheckUvData(JsonElement parent, string key, int length)
    {
        if (!parent.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString()!.Length > 2 * length + 128 || !value.TryGetBytesFromBase64(out var raw))
            throw new InvalidDataException("Invalid stage face data.");
        using var input = new MemoryStream(raw, false);
        using var stream = new System.IO.Compression.ZLibStream(input, System.IO.Compression.CompressionMode.Decompress);
        Span<byte> scratch = stackalloc byte[4096];
        while (length > 0)
        {
            var n = stream.Read(scratch[..Math.Min(length, scratch.Length)]);
            if (n == 0) throw new InvalidDataException("Truncated stage face data.");
            length -= n;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException("Oversized stage face data.");
    }

    private static void CheckFace(JsonElement face)
    {
        int w = Int(face, "width"), h = Int(face, "height");
        if (w is < 1 or > 256 || h is < 1 or > 256 ||
            !face.TryGetProperty("box", out var box) || box.ValueKind != JsonValueKind.Array ||
            box.GetArrayLength() != 4 || box.EnumerateArray().Any(x => !FiniteDouble(x, out var v) || v is < 0 or > 512) ||
            box[2].GetDouble() <= box[0].GetDouble() || box[3].GetDouble() <= box[1].GetDouble())
            throw new InvalidDataException("Invalid stage UV bounds.");
        foreach (var item in Object(face, "pose").EnumerateObject())
        {
            var v = item.Value;
            var valid = item.Name switch
            {
                "lips" or "cheeks" => v.ValueKind == JsonValueKind.Array && v.GetArrayLength() == 3 &&
                    v.EnumerateArray().All(x => FiniteDouble(x, out var amount) && amount is >= 0 and <= 1),
                "x" or "y" or "breathe" or "slant" or "spin" or "light" => FiniteDouble(v, out var f) && Math.Abs(f) <= 256,
                "joy" or "shy" or "surprise" or "blink" or "press" or "calm" or "squeeze" or "dizzy" or "stern"
                    => FiniteDouble(v, out var level) && level is >= 0 and <= 1,
                _ => false
            };
            if (!valid) throw new InvalidDataException("Invalid stage face pose.");
        }
        CheckUvData(face, "uv", w*h*5);
    }

    private static bool IsAllowedClipId(string? id) => id is not null &&
        (CoreClips.Contains(id, StringComparer.Ordinal) || ExtraClips.Contains(id, StringComparer.Ordinal));
    private static bool FiniteDouble(JsonElement value, out double number)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) && double.IsFinite(number))
            return true;
        number = 0;
        return false;
    }
    private static bool PairValue(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2 &&
        value.EnumerateArray().All(v => FiniteDouble(v, out var n) && Math.Abs(n) <= 4096);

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
        var focus = clipIds.Count(id => id.StartsWith("focus_", StringComparison.Ordinal));
        if (focus is not (0 or 3)) throw new InvalidDataException("Incomplete focus cycle.");
        string[] letterCycle = ["letter_enter", "holding_letter", "letter_exit"];
        var letter = clips.TryGetProperty("letter_enter", out _) || clips.TryGetProperty("letter_exit", out _) ||
            clips.TryGetProperty("holding_letter", out var hold) && String(hold, "schema") == "chibi-clip/3";
        if (letter && letterCycle.Any(id => !clips.TryGetProperty(id, out var part) || String(part, "schema") != "chibi-clip/3"))
            throw new InvalidDataException("Incomplete letter cycle.");
        if (clipIds.Any(RestCycle.ContainsKey) && RestCycle.Keys.Any(id =>
            !clips.TryGetProperty(id, out var part) || String(part, "schema") != "chibi-clip/3"))
            throw new InvalidDataException("Incomplete rest cycle.");
        if (atlas.TryGetProperty("uv_palette", out _)) CheckUvData(atlas, "uv_palette", 3 * 256 * 320 * 4);
        foreach (var clip in clipIds)
        {
            var document = Object(clips, clip);
            var projected = String(document, "schema") == "chibi-clip/3";
            if ((!projected && String(document, "schema") != "chibi-clip/2") || String(document, "clip") != clip ||
                !document.TryGetProperty("frames", out var frames) || frames.ValueKind != JsonValueKind.Array ||
                frames.GetArrayLength() is < 1 or > 240)
                throw new InvalidDataException("Invalid stage clip.");
            var output = Object(document, "output");
            var daily = projected && clip is "thinking" or "nod" or "peek_side" or "idle_shift" or "stretch_yawn" or "idle_tidy";
            var letterPart = letter && letterCycle.Contains(clip, StringComparer.Ordinal);
            var restPart = RestCycle.TryGetValue(clip, out var rest);
            var wave = projected && clip == "greeting";
            var timed = daily || letterPart || restPart || clip is "sit" or "sleep" or "write" or "focus_enter" or "focus_work" or "focus_exit";
            if (Int(output, "fps") != (projected && timed ? 24 : 12) || Int(output, "frame_count") != frames.GetArrayLength())
                throw new InvalidDataException("Invalid stage frame timing.");
            var overlay = Object(document, "face_overlay");
            if (clip.StartsWith("focus_", StringComparison.Ordinal) && (!projected ||
                frames.GetArrayLength() != (clip == "focus_work" ? 96 : 72)))
                throw new InvalidDataException("Invalid focus segment.");
            var interactionFrames = clip switch
            {
                "run" or "walk-drawer" => 17, "react_touch" => 31, "land_dizzy" => 23,
                "drag_head" => 55, "drag_hand" => 110, "drag_collar" or "drag-land" => 151,
                "drag_leg" => 133, _ => 0
            };
            if (projected && ((!timed && !wave && interactionFrames == 0 && clip is not ("head_pat" or "poke_cheek")) ||
                !atlas.TryGetProperty("uv_palette", out _) || String(overlay, "mode") != "uv/1" ||
                !overlay.TryGetProperty("enabled", out var on) || on.ValueKind != JsonValueKind.True))
                throw new InvalidDataException("Invalid projected face.");
            if (!overlay.TryGetProperty("eligible_segments", out var eligible) || eligible.ValueKind != JsonValueKind.Array ||
                eligible.GetArrayLength() > 16 || eligible.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String))
                throw new InvalidDataException("Invalid stage face overlay.");
            var indexInClip = 0;
            foreach (var frame in frames.EnumerateArray())
            {
                if (Int(frame, "index") != ++indexInClip ||
                    frame.TryGetProperty("head_anchor", out var head) && head.ValueKind != JsonValueKind.Null && !Pair(head, "center_px"))
                    throw new InvalidDataException("Invalid stage frame.");
                if (projected) CheckFace(Object(frame, "face"));
                if (frame.TryGetProperty("approved_fx", out var fx))
                {
                    if (clip != "drag_leg" || String(fx, "id") != "anger_fx" || !Pair(fx, "origin_px") ||
                        !fx.TryGetProperty("size_px", out var size) || !FiniteDouble(size, out var dimension) ||
                        dimension is <=0 or >64 || !props.TryGetProperty("anger_fx", out _))
                        throw new InvalidDataException("Invalid approved stage effect.");
                    var point = fx.GetProperty("origin_px");
                    if (point.EnumerateArray().Any(v => v.GetDouble() < 0 || v.GetDouble()+dimension > 512))
                        throw new InvalidDataException("Stage effect outside canvas.");
                }
            }
            if (document.TryGetProperty("authored_drag", out var authoredDrag))
                ValidateAuthoredGrab(authoredDrag, frames);
            var segments = Object(document, "segments");
            if (projected && interactionFrames != 0)
            {
                var names = segments.EnumerateObject().Select(p => p.Name).ToArray();
                var grab = clip.StartsWith("drag", StringComparison.Ordinal);
                if (frames.GetArrayLength() != interactionFrames || names.Length == 0 ||
                    names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
                    eligible.GetArrayLength() != names.Length ||
                    names.Any(n => !eligible.EnumerateArray().Any(v => v.ValueEquals(n))) ||
                    grab != document.TryGetProperty("authored_drag", out _) ||
                    grab && !new[] { "lift", "hold", "land" }.All(names.Contains))
                    throw new InvalidDataException("Incomplete projected interaction.");
            }
            if (daily || letterPart || wave || restPart)
            {
                bool Range(string name, int first, int last)
                {
                    var range = Object(segments, name);
                    return Int(range, "start_frame") == first && Int(range, "end_frame") == last &&
                        String(range, "playback") == (name == "loop" ? "loop" : "once");
                }
                var count = frames.GetArrayLength();
                var parts = segments.EnumerateObject().Count();
                var valid = clip switch
                {
                    _ when restPart => parts == 1 && count == rest.Frames && Range(rest.Segment, 1, count),
                    "thinking" => count == 192 && parts == 3 && Range("entry", 1, 54) &&
                        Range("loop", 55, 150) && Range("exit", 151, 192),
                    "greeting" => count == 64 && parts == 4 && Range("entry", 1, 10) &&
                        Range("loop", 11, 24) && Range("ack", 25, 44) && Range("exit", 45, 64),
                    "letter_enter" => count == 86 && parts == 1 && Range("once", 1, 86),
                    "holding_letter" => count == 72 && parts == 1 && Range("loop", 1, 72),
                    "letter_exit" => count == 82 && parts == 1 && Range("once", 1, 82),
                    _ => count == (clip is "stretch_yawn" or "idle_tidy" ? 120 : 96) &&
                        parts == 1 && Range("once", 1, count)
                };
                if ((letterPart || wave || restPart) && (eligible.GetArrayLength() != parts ||
                    segments.EnumerateObject().Any(s => !eligible.EnumerateArray().Any(e => e.ValueEquals(s.Name)))))
                    throw new InvalidDataException("Incomplete expression coverage.");
                if (!valid || !document.TryGetProperty("runtime_timing", out var timing) || timing.ValueKind != JsonValueKind.True)
                    throw new InvalidDataException("Invalid daily motion timing.");
            }
            foreach (var segment in segments.EnumerateObject())
            {
                int start = Int(segment.Value, "start_frame"), end = Int(segment.Value, "end_frame");
                if (start < 1 || end < start || end > frames.GetArrayLength())
                    throw new InvalidDataException("Invalid stage clip segment.");
            }
            if (!renderedClips.TryGetValue(clip, out var rendered) || rendered.Count is 0 ||
                projected && rendered.Count != frames.GetArrayLength() ||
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

    private static void ValidateAuthoredGrab(JsonElement data, JsonElement frames)
    {
        if (data.ValueKind != JsonValueKind.Object || String(data, "schema") != "stage-grab/1" ||
            String(data, "kind") is not ("head" or "collar" or "wrist" or "ankle"))
            throw new InvalidDataException("Invalid authored grab schema.");
        var tracks = Object(data, "tracks");
        var pairs = tracks.EnumerateObject().ToArray();
        var n = frames.GetArrayLength();
        if (pairs.Length is < 1 or > 4 || String(data, "default_track") is not { } defaultTrack ||
            !tracks.TryGetProperty(defaultTrack, out _))
            throw new InvalidDataException("Invalid authored grab tracks.");
        var ranges = new Dictionary<string, (int HoldStart, int HoldEnd, int LandStart)>(StringComparer.Ordinal);
        foreach (var item in pairs)
        {
            if (item.Name is not ("main" or "left" or "right" or "up" or "down"))
                throw new InvalidDataException("Invalid authored grab track.");
            var t = item.Value;
            var first = Int(t, "first"); var lift = Int(t, "lift_end");
            var hs = Int(t, "hold_start"); var he = Int(t, "hold_end");
            var land = Int(t, "land_start"); var last = Int(t, "last");
            if (!(1 <= first && first <= lift && lift <= hs && hs <= he && he < land && land <= last && last <= n) ||
                !ranges.TryAdd(item.Name, (hs, he, land)))
                throw new InvalidDataException("Invalid authored grab range.");
        }
        var alternate = data.TryGetProperty("alternate_ankle", out var alt) && alt.ValueKind == JsonValueKind.True;
        static bool Coordinates(JsonElement f, string name, int count) =>
            f.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() == count &&
            a.EnumerateArray().All(x => x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var v) &&
                double.IsFinite(v) && v is >= 0 and <= 512);
        foreach (var f in frames.EnumerateArray())
        {
            if (!Coordinates(f, "grab_anchor_px", 2) || !Coordinates(f, "alpha_bounds_px", 4) ||
                alternate && !Coordinates(f, "grab_alt_px", 2))
                throw new InvalidDataException("Invalid authored grab geometry.");
        }
        var matches = Object(data, "matches");
        var rows = matches.EnumerateObject().ToArray();
        if (rows.Length != n) throw new InvalidDataException("Missing authored grab match.");
        var seen = new HashSet<int>();
        foreach (var row in rows)
        {
            if (!int.TryParse(row.Name, out var index) || index < 1 || index > n || !seen.Add(index) ||
                row.Value.ValueKind != JsonValueKind.Object || row.Value.EnumerateObject().Count() != ranges.Count)
                throw new InvalidDataException("Invalid authored grab match.");
            foreach (var m in row.Value.EnumerateObject())
            {
                if (!ranges.TryGetValue(m.Name, out var bounds) || m.Value.ValueKind != JsonValueKind.Array ||
                    m.Value.GetArrayLength() != 2 || m.Value[0].ValueKind != JsonValueKind.Number ||
                    m.Value[1].ValueKind != JsonValueKind.Number || !m.Value[0].TryGetInt32(out var hold) ||
                    !m.Value[1].TryGetInt32(out var release) ||
                    hold < bounds.HoldStart || hold > bounds.HoldEnd ||
                    release < bounds.HoldStart || release >= bounds.LandStart)
                    throw new InvalidDataException("Invalid authored grab match index.");
            }
        }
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
