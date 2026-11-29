using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CompositionProbe;

internal sealed record StageFrame(string Id, byte[] Png, byte[] Bgra)
{
    internal const int Size = 512;

    public sealed record Sample(string Clip, string Direction, int Frame, int Tick, int Period, bool Contact, byte[] Png);

    public static IEnumerable<StageFrame> Read(string root)
    {
        foreach (var sample in ReadSamples(root, null))
        {
            using var bytes = new MemoryStream(sample.Png, writable: false);
            var decoded = new PngBitmapDecoder(bytes, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (decoded.PixelWidth != Size || decoded.PixelHeight != Size)
                throw new InvalidDataException("STAGE07_SIZE");
            var pixels = new byte[Size * Size * 4];
            new FormatConvertedBitmap(decoded, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, Size * 4, 0);
            yield return new StageFrame($"{sample.Clip}-{sample.Direction}-f{sample.Frame}", sample.Png, pixels);
        }
    }

    // Digests from the accepted Stage 07 export index. Read only these three archives.
    public static IEnumerable<Sample> ReadSamples(string root, string? selectedDirection)
    {
        var sources = new[]
        {
            ("idle", "loop_start", "80448CB964E948B32859B3A9B1FD6553CEF16CA8058FF280C75F9A333ECE32EF"),
            ("dragged", "suspended_drag", "6013535A633017722FC1E6BFE46E32927B7B458B4008806A46FB1A0FEBFFC3C3"),
            ("land", "landing_contact", "40F1913E9ED959D560F3ED00D3215EFE56592CC99F1597EEFDB2692B579D9AD1")
        };
        foreach (var (clip, marker, digest) in sources)
        {
            using var input = File.OpenRead(Path.Combine(root, clip + "-production.zip"));
            if (Convert.ToHexString(SHA256.HashData(input)) != digest)
                throw new InvalidDataException("STAGE07_ARCHIVE_HASH");
            input.Position = 0;
            using var archive = new ZipArchive(input, ZipArchiveMode.Read);
            using var manifest = archive.GetEntry("manifest.json")!.Open();
            using var doc = JsonDocument.Parse(manifest);
            int period = doc.RootElement.GetProperty(clip == "idle" ? "continuous_loop_period_ticks" : "source_duration_ticks").GetInt32();
            foreach (var direction in new[] { "left", "right" })
            {
                if (selectedDirection != null && direction != selectedDirection) continue;
                var tracks = doc.RootElement.GetProperty("directions").GetProperty(direction).GetProperty("tracks");
                foreach (var row in tracks.EnumerateArray().Where(r => r.GetProperty("sampled").GetBoolean()))
                {
                    if (selectedDirection == null && !row.GetProperty("events").EnumerateArray().Any(e => e.GetProperty("id").GetString() == marker)) continue;
                    int tick = row.GetProperty("t_ticks_24fps").GetInt32();
                    if (tick >= period) continue; // idle terminal duplicate equals the next cycle's F1
                    using var stream = archive.GetEntry(row.GetProperty("files").GetProperty("character").GetString()!)!.Open();
                    using var bytes = new MemoryStream();
                    stream.CopyTo(bytes);
                    var png = bytes.ToArray();
                    var expected = row.GetProperty("png_sha256").GetProperty("character").GetString();
                    if (!string.Equals(Convert.ToHexString(SHA256.HashData(png)), expected, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("STAGE07_FRAME_HASH");
                    bool contact = row.GetProperty("events").EnumerateArray().Any(e => e.GetProperty("id").GetString() == "landing_contact");
                    yield return new Sample(clip, direction, row.GetProperty("native_frame").GetInt32(), tick, period, contact, png);
                }
            }
        }
    }

    public (int AlphaErrors, int OpaqueColorErrors) Compare(byte[] rgba)
    {
        if (rgba.Length != Bgra.Length) throw new InvalidDataException("READBACK_SIZE");
        int alpha = 0, color = 0;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (rgba[i + 3] != Bgra[i + 3]) alpha++;
            if (Bgra[i + 3] == 255 && (rgba[i] != Bgra[i + 2] || rgba[i + 1] != Bgra[i + 1] || rgba[i + 2] != Bgra[i])) color++;
        }
        return (alpha, color);
    }

    // Exclude anti-aliased boundaries from OS routing measurements at scaled raster sizes.
    public IEnumerable<(int X, int Y, bool Actor)> InteriorSamples()
    {
        for (int y = 16; y < Size; y += 32)
        for (int x = 16; x < Size; x += 32)
        {
            byte value = Bgra[(y * Size + x) * 4 + 3];
            if (value != 0 && value != 255) continue;
            bool uniform = true;
            for (int dy = -3; dy <= 3 && uniform; dy++)
            for (int dx = -3; dx <= 3; dx++)
                if (Bgra[((y + dy) * Size + x + dx) * 4 + 3] != value) { uniform = false; break; }
            if (uniform) yield return (x, y, value == 255);
        }
    }
}
