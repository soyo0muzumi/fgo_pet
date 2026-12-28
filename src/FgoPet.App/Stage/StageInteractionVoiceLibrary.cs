using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using FgoPet.Core.Speech;

namespace FgoPet.App.Stage;

/// <summary>The catalog contains metadata only. Paths are always constructed from local constants.</summary>
internal sealed class StageInteractionVoiceLibrary(string storageRoot)
{
    private sealed record Index(int Version, Entry[] Clips);
    private sealed record Entry(string Id, int Frames, int Bytes, string Sha256);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 4,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    internal Task<Dictionary<string, SpeechSynthesisResult>> LoadAsync(CancellationToken token) =>
        Task.Run(() => Load(token, dialogue: false), token);

    internal Task<Dictionary<string, SpeechSynthesisResult>> LoadDialogueAsync(CancellationToken token) =>
        Task.Run(() => Load(token, dialogue: true), token);

    private static bool Allowed(string? id, bool dialogue) => dialogue ? PersonalDialogueVoice.IsClip(id)
        : id is "M01" or "M02" or "M03" or "M04" or "M08" or "M09"
            or "M07" or "M10" or "M13" or "M15" or "M16" or "M19" or "M21" or "M24" or "M29" or "M35"
            or "M18" or "M22" or "M23" or "M32" or "M36" or "M37" or "M40";

    private Dictionary<string, SpeechSynthesisResult> Load(CancellationToken token, bool dialogue)
    {
        var result = new Dictionary<string, SpeechSynthesisResult>(StringComparer.Ordinal);
        try
        {
            var path = storageRoot;
            foreach (var part in new[] { "Voice", "Interactions", dialogue ? "mash-dialogue-v1" : "mash-v1" })
            {
                path = Path.Combine(path, part);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return [];
            }
            var bytes = Read(Path.Combine(path, "index.json"), 16 * 1024);
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            if (Duplicates(doc.RootElement)) return [];
            var index = doc.Deserialize<Index>(Format);
            if (index is not { Version: 1, Clips.Length: >= 1 } || index.Clips.Length > (dialogue ? 20 : 23) ||
                index.Clips.Any(c => c is null || !Allowed(c.Id, dialogue) ||
                    c.Frames < 1 || c.Frames > (dialogue ? 176400 : 132300) || c.Bytes != 44 + 2 * c.Frames ||
                    c.Sha256 is not { Length: 64 } || !c.Sha256.All(Uri.IsHexDigit)) ||
                index.Clips.DistinctBy(c => c.Id).Count() != index.Clips.Length) return [];
            foreach (var entry in index.Clips)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var data = Read(Path.Combine(path, entry.Id + ".wav"), entry.Bytes);
                    if (data.Length != entry.Bytes || !ValidPcm(data) ||
                        !CryptographicOperations.FixedTimeEquals(SHA256.HashData(data), Convert.FromHexString(entry.Sha256)))
                        continue;
                    result.Add(entry.Id, new(data));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { return []; }
        return result;
    }

    private static bool Duplicates(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => value.EnumerateArray().Any(Duplicates),
        JsonValueKind.Object => value.EnumerateObject().GroupBy(p => p.Name, StringComparer.Ordinal)
            .Any(g => g.Count() != 1 || Duplicates(g.First().Value)),
        _ => false
    };

    private static byte[] Read(string path, int max)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException();
        using var file = File.OpenRead(path);
        if (file.Length < 1 || file.Length > max) throw new InvalidDataException();
        var data = new byte[file.Length];
        file.ReadExactly(data);
        if (file.ReadByte() != -1) throw new InvalidDataException();
        return data;
    }

    // The offline exporter writes canonical 44-byte headers, mono PCM16 at 44.1 kHz.
    private static bool ValidPcm(ReadOnlySpan<byte> data) =>
        SpeechSynthesisResult.IsWave(data) && BinaryPrimitives.ReadInt32LittleEndian(data[4..]) == data.Length - 8 &&
        data[12..16].SequenceEqual("fmt "u8) && BinaryPrimitives.ReadInt32LittleEndian(data[16..]) == 16 &&
        BinaryPrimitives.ReadInt32LittleEndian(data[20..]) == 0x00010001 &&
        BinaryPrimitives.ReadInt32LittleEndian(data[24..]) == 44100 &&
        BinaryPrimitives.ReadInt32LittleEndian(data[28..]) == 88200 &&
        BinaryPrimitives.ReadInt32LittleEndian(data[32..]) == 0x00100002 && data[36..40].SequenceEqual("data"u8) &&
        BinaryPrimitives.ReadInt32LittleEndian(data[40..]) == data.Length - 44;
}
