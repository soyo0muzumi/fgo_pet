using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FgoPet.Core.Packs;

// The optional v1 data contract is scoped to one appearance. No executable content.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StageHandoffPack
{
    [JsonPropertyName("schema")] public required string Schema { get; init; }
    [JsonPropertyName("appearance_id")] public required string AppearanceId { get; init; }
    [JsonPropertyName("assets")] public required IReadOnlyDictionary<string, StagePackFile> Assets { get; init; }
    private static readonly IReadOnlyDictionary<string, int> Limits = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["timeline.json"] = 2 * 1024 * 1024, ["textures.json"] = 1024 * 1024,
        ["textures.bin"] = 20 * 1024 * 1024, ["flows.json"] = 64 * 1024, ["flows.gz"] = 8 * 1024 * 1024
    };
    internal void Validate(IReadOnlyList<string> files)
    {
        if (!IsValid(files)) throw new PackFailureException(new PackFailure(PackErrorCode.ManifestMalformed, "Invalid handoff asset declaration."));
    }
    public bool IsValid(IReadOnlyList<string> files) =>
        Schema == "stage-handoff/1" && AppearanceId is { Length: > 0 and <= 64 } &&
        AppearanceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        Assets is { Count: 5 } && files.Count(x => x.StartsWith("stage/handoff/", StringComparison.Ordinal)) == 5 && Limits.Keys.All(k => Assets.TryGetValue(k, out var a) &&
            a?.Path == "stage/handoff/" + k && files.Contains(a.Path, StringComparer.Ordinal) &&
            a.Sha256 is { Length: 64 } && a.Sha256.All(Uri.IsHexDigit));

    public byte[]? Read(string root, string name) =>
        Limits.TryGetValue(name, out var limit) && Assets.TryGetValue(name, out var asset)
            ? StagePackAssets.ReadVerified(root, asset, limit) : null;

    // Verify all bytes and bound the compressed flow expansion during installation.
    public void Verify(string root)
    {
        var timeline = Read(root, "timeline.json")!;
        var textures = Read(root, "textures.json")!;
        var textureBytes = Read(root, "textures.bin")!;
        var flows = Read(root, "flows.json")!;
        var compressed = Read(root, "flows.gz")!;
        using var t = JsonDocument.Parse(timeline, new JsonDocumentOptions { MaxDepth = 16 });
        using var m = JsonDocument.Parse(textures);
        using var f = JsonDocument.Parse(flows);
        var tr = t.RootElement;
        if (tr.ValueKind != JsonValueKind.Object || !tr.TryGetProperty("timeline", out var frames) ||
            frames.ValueKind != JsonValueKind.Array || frames.GetArrayLength() != 516 ||
            !tr.TryGetProperty("routes", out var routes) || routes.ValueKind != JsonValueKind.Array || routes.GetArrayLength() != 16 ||
            m.RootElement.ValueKind != JsonValueKind.Object || f.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid handoff timeline.");
        var poses = new HashSet<int>(Enumerable.Range(120,8).Concat(Enumerable.Range(334,19)).Concat(Enumerable.Range(0,9).Select(i => 30*i+7)));
        if (!tr.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Number || !size.TryGetInt32(out var s) || s != 256 ||
            !tr.TryGetProperty("order", out var order) || order.ValueKind != JsonValueKind.Array ||
            !ReadInts(order).Order().SequenceEqual(Enumerable.Range(0,8)))
            throw new InvalidDataException("Invalid handoff dimensions/order.");
        foreach (var route in routes.EnumerateArray())
        {
            if (route.ValueKind != JsonValueKind.Array || route.GetArrayLength() != 4)
                throw new InvalidDataException("Invalid handoff route.");
            var v = ReadInts(route);
            if (v[0] is <0 or >8 || v[1] is <0 or >8 || v[2] < 377 || v[3] > 516 || v[3] <= v[2])
                throw new InvalidDataException("Invalid handoff route.");
            foreach (var i in Enumerable.Range(v[2],v[3]-v[2])) poses.Add(i);
        }
        var refs = new HashSet<string>(StringComparer.Ordinal);
        AddRef(tr.GetProperty("page"));
        foreach (var i in poses)
        {
            var frame = frames[i];
            if (frame.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Missing reachable handoff frame.");
            if (frame.TryGetProperty("baked", out var baked) && baked.ValueKind == JsonValueKind.Array)
                AddRef(baked[0]);
            else
            {
                AddRef(frame.GetProperty("plate")[0]);
                var pieces = frame.GetProperty("pieces");
                if (pieces.ValueKind != JsonValueKind.Array || pieces.GetArrayLength() != 8)
                    throw new InvalidDataException("Invalid handoff pieces.");
                foreach (var part in pieces.EnumerateArray()) AddRef(part[0]);
            }
        }
        void AddRef(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: >0 and <=96 } name)
                throw new InvalidDataException("Invalid handoff texture name.");
            refs.Add(name);
        }
        long decoded = 0;
        var cursor = 0L;
        var count = 0;
        foreach (var entry in m.RootElement.EnumerateObject())
        {
            if (++count > 4000 || entry.Name.Length > 96 || !entry.Name.EndsWith(".webp", StringComparison.Ordinal) ||
                entry.Value.ValueKind != JsonValueKind.Array || entry.Value.GetArrayLength() != 4)
                throw new InvalidDataException("Invalid handoff texture descriptor.");
            int[] v = ReadInts(entry.Value);
            if (v[0] != cursor || v[1] < 20 || v[2] is < 1 or > 512 || v[3] is < 1 or > 512 ||
                cursor + v[1] > textureBytes.Length)
                throw new InvalidDataException("Invalid handoff texture extent.");
            var bytes = textureBytes.AsSpan(v[0], v[1]);
            if (!bytes[..4].SequenceEqual("RIFF"u8) || !bytes.Slice(8,4).SequenceEqual("WEBP"u8))
                throw new InvalidDataException("Invalid handoff texture encoding.");
            if (refs.Remove(entry.Name)) decoded += (long)v[2]*v[3]*4;
            cursor += v[1];
        }
        if (refs.Count != 0 || decoded > 72L*1024*1024) throw new InvalidDataException("Missing texture or handoff decode budget exceeded.");
        if (cursor != textureBytes.Length || count == 0) throw new InvalidDataException("Invalid handoff texture coverage.");
        cursor = 0; count = 0;
        foreach (var entry in f.RootElement.EnumerateObject())
        {
            if (++count > 64 || entry.Name.Length > 16 || entry.Value.ValueKind != JsonValueKind.Array ||
                entry.Value.GetArrayLength() != 2) throw new InvalidDataException("Invalid handoff flow descriptor.");
            var v = ReadInts(entry.Value);
            if (v[0] != cursor || v[1] != 524288) throw new InvalidDataException("Invalid handoff flow extent.");
            cursor += v[1];
        }
        if (count != 52) throw new InvalidDataException("Invalid handoff flow count.");
        using var gzip = new GZipStream(new MemoryStream(compressed, writable: false), CompressionMode.Decompress);
        var buffer = new byte[65536]; long total=0; int read;
        while ((read = gzip.Read(buffer)) > 0)
        {
            total += read;
            if (total > cursor) throw new InvalidDataException("Oversized handoff flow.");
        }
        if (total != cursor) throw new InvalidDataException("Truncated handoff flow.");
        static int[] ReadInts(JsonElement e) => e.EnumerateArray().Select(x =>
            x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var n) ? n :
            throw new InvalidDataException("Invalid handoff integer.")).ToArray();
    }
}
