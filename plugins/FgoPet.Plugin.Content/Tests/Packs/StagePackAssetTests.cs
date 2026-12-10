using System.Security.Cryptography;
using System.Text.Json;
using FgoPet.Core.Packs;
using Xunit;

namespace FgoPet.Infrastructure.Tests.Packs;

public sealed class StagePackAssetTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a3gAAAABJRU5ErkJggg==";

    [Fact]
    public void StageManifestAcceptsDeclaredDataAndRejectsExecutablePaths()
    {
        using var manifest = JsonDocument.Parse(PackArchiveBuilder.PackManifestJson(includeFiles: true));
        var root = System.Text.Json.Nodes.JsonNode.Parse(manifest.RootElement.GetRawText())!.AsObject();
        root["files"]!.AsArray().Add("stage/chibi.json");
        root["stage"] = System.Text.Json.Nodes.JsonNode.Parse("""
            {"actions":[{"id":"greet_proactive","description":"Wave"}],"emotions":["happy"],
             "chibi":{"path":"stage/chibi.json","sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}}
            """);
        var parsed = PackJson.DeserializeStrict<PackManifestV1>(root.ToJsonString());
        Assert.Equal("greet_proactive", Assert.Single(parsed.Stage!.Actions).Id);
        root["stage"]!["chibi"]!["path"] = "stage/chibi.js";
        root["files"]!.AsArray().Add("stage/chibi.js");
        Assert.Throws<PackFailureException>(() => PackJson.DeserializeStrict<PackManifestV1>(root.ToJsonString()));
    }

    [Fact]
    public void StageAssetsRejectChangedBytesAndTraversal()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-asset-");
        try
        {
            var image = Convert.FromBase64String(Png);
            File.WriteAllBytes(Path.Combine(directory.FullName, "sticker.png"), image);
            StagePackAssets.ValidatePng(image);
            var descriptor = new StagePackFile("sticker.png", Convert.ToHexString(SHA256.HashData(image)));
            Assert.Equal(image, StagePackAssets.ReadVerified(directory.FullName, descriptor, 1024));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.ReadVerified(directory.FullName,
                descriptor with { Sha256 = new string('0', 64) }, 1024));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.ReadVerified(directory.FullName,
                descriptor with { Path = "../sticker.png" }, 1024));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.ValidatePng("javascript"u8));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OpenChibiIndex_returns_verified_clip_slices_and_rejects_tampered_clips()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-chibi-slice-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "stage"));
            var pngUri = "data:image/png;base64," + Png;
            var clipDefs = new Dictionary<string, object>();
            var clipPngUris = new Dictionary<string, object>();
            foreach (var clip in new[] { "sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land" })
            {
                clipDefs[clip] = new
                {
                    schema = "chibi-clip/2",
                    clip,
                    output = new { fps = 12, frame_count = 1 },
                    face_overlay = new { enabled = clip == "sit", eligible_segments = new[] { "loop" } },
                    frames = new[] { new { index = 1, root_delta_m = new[] { 0.01, 0.0, 0.0 } } },
                    segments = new { loop = new { start_frame = 1, end_frame = 1, playback = "loop" } },
                };
                clipPngUris[clip] = new Dictionary<string, string> { ["1"] = pngUri };
            }
            var chibiBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
            });
            var chibiPath = Path.Combine(directory.FullName, "stage", "chibi.json");
            File.WriteAllBytes(chibiPath, chibiBytes);
            var descriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(chibiBytes)));

            var index = StagePackAssets.OpenChibiIndex(directory.FullName, descriptor);
            Assert.Equal(7, index.Clips.Count);
            using var indexDoc = JsonDocument.Parse(index.IndexUtf8);
            Assert.False(indexDoc.RootElement.TryGetProperty("clipPngUris", out _));
            Assert.True(indexDoc.RootElement.TryGetProperty("clipIds", out _));

            var sitSlice = StagePackAssets.ReadVerifiedClipSlice(directory.FullName, descriptor, index.Clips["sit"]);
            using var sitDoc = JsonDocument.Parse(sitSlice);
            Assert.Equal(pngUri, sitDoc.RootElement.GetProperty("1").GetString());

            // Tampering with slice bytes must fail verification.
            var tampered = (byte[])chibiBytes.Clone();
            var slice = index.Clips["sit"];
            tampered[slice.Offset + 1] ^= 0x20;
            File.WriteAllBytes(chibiPath, tampered);
            Assert.Throws<InvalidDataException>(() => StagePackAssets.ReadVerifiedClipSlice(directory.FullName, descriptor, slice));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OpenChibiIndex_accepts_multi_segment_drag_greeting_and_baked_face_clips()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-paladin-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "stage"));
            var pngUri = "data:image/png;base64," + Png;
            var clipDefs = new Dictionary<string, object>();
            var clipPngUris = new Dictionary<string, object>();
            void AddClip(string clip, int frameCount, object segments)
            {
                clipDefs[clip] = new
                {
                    schema = "chibi-clip/2",
                    clip,
                    output = new { fps = 12, frame_count = frameCount },
                    face_overlay = new { enabled = false, mode = "baked", eligible_segments = Array.Empty<string>() },
                    frames = Enumerable.Range(1, frameCount).Select(i => new { index = i }).ToArray(),
                    segments,
                };
                clipPngUris[clip] = Enumerable.Range(1, frameCount).ToDictionary(i => i.ToString(), _ => pngUri);
            }

            AddClip("sit", 2, new { loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("write", 2, new { loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("sleep", 2, new { loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("run", 2, new { loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("walk-drawer", 2, new { walk_loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("react_touch", 2, new { once = new { start_frame = 1, end_frame = 2, playback = "once" } });
            AddClip("thinking", 2, new { loop = new { start_frame = 1, end_frame = 2, playback = "loop" } });
            AddClip("greeting", 4, new
            {
                entry = new { start_frame = 1, end_frame = 1, playback = "once" },
                loop = new { start_frame = 2, end_frame = 2, playback = "loop" },
                ack = new { start_frame = 3, end_frame = 3, playback = "once" },
                exit = new { start_frame = 4, end_frame = 4, playback = "once" },
            });
            AddClip("drag-land", 7, new
            {
                lift = new { start_frame = 1, end_frame = 1, playback = "once" },
                hold = new { start_frame = 2, end_frame = 2, playback = "loop" },
                land = new { start_frame = 3, end_frame = 3, playback = "once" },
                drag_left = new { start_frame = 4, end_frame = 4, playback = "once" },
                drag_right = new { start_frame = 5, end_frame = 5, playback = "once" },
                drag_up = new { start_frame = 6, end_frame = 6, playback = "once" },
                drag_down = new { start_frame = 7, end_frame = 7, playback = "once" },
            });

            var chibiBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
            });
            File.WriteAllBytes(Path.Combine(directory.FullName, "stage", "chibi.json"), chibiBytes);
            var descriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(chibiBytes)));
            var index = StagePackAssets.OpenChibiIndex(directory.FullName, descriptor);
            Assert.Equal(9, index.Clips.Count);
        }
        finally { directory.Delete(recursive: true); }
    }
}
