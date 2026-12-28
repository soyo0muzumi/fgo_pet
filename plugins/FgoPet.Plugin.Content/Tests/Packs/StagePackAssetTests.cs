using System.IO.Compression;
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
    public void ProjectedFacesRequireBoundedCompleteDataAndDeclaredTiming()
    {
        static string Compressed(int size)
        {
            using var output = new MemoryStream();
            using (var z = new ZLibStream(output, CompressionLevel.Fastest, true)) z.Write(new byte[size]);
            return Convert.ToBase64String(output.ToArray());
        }

        var directory = Directory.CreateTempSubdirectory("fgopet-uv-");
        try
        {
            var png = "data:image/png;base64," + Png;
            var palette = Compressed(3 * 256 * 320 * 4);
            void Open(int fps = 24, int uv = 5, int right = 2, double blink = 0, bool duplicate = false,
                string? daily = null, int count = 96, int rate = 24, int? letterCount = null,
                int? sleepCount = null, string sleepMode = "loop", int? tail = null, bool tamper = false)
            {
                var ids = new[] { "sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land" };
                var clips = ids.ToDictionary(id => id, id => new
                {
                    schema = id == "sit" ? "chibi-clip/3" : "chibi-clip/2", clip = id,
                    output = new { fps = id == "sit" ? fps : 12, frame_count = id == "sit" ? 2 : 1 },
                    face_overlay = new { enabled = id == "sit", mode = "uv/1", eligible_segments = new[] { "loop" } },
                    frames = Enumerable.Range(1, id == "sit" ? 2 : 1).Select(index => new
                    {
                        index, face = new { width = 1, height = 1, box = new[] { 1, 1, right, 2 },
                            pose = new { blink }, uv = Compressed(uv) }
                    }),
                    segments = new { loop = new { start_frame = 1, end_frame = 1, playback = "loop" } }
                });
                var clipPngUris = ids.ToDictionary(id => id, _ => new Dictionary<string, string> { ["1"] = png });
                clipPngUris["sit"]["2"] = png;
                var bundle = JsonSerializer.SerializeToNode(new
                {
                    clips, clipPngUris, fgMaskUri = png, propUris = new { letter = png },
                    facePatchUris = new { ordinary_closed = png },
                    faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 },
                        ref_head_anchor = new { center_px = new[] { 1, 1 } }, uv_palette = palette }
                })!;
                if (daily != null)
                {
                    var frames = Enumerable.Range(1, count).ToArray();
                    bundle["clips"]![daily] = JsonSerializer.SerializeToNode(new
                    {
                        schema="chibi-clip/3",clip=daily, runtime_timing=true, output=new {fps=rate, frame_count=count},
                        face_overlay=new {enabled=true, mode="uv/1", eligible_segments=new[]{"once"}},
                        segments=new {once=new {start_frame=1,end_frame=count,playback="once"}},
                        frames=frames.Select(index=>new {index,face=clips["sit"].frames.First().face})
                    });
                    bundle["clipPngUris"]![daily] = JsonSerializer.SerializeToNode(frames.ToDictionary(i=>i.ToString(),_=>png));
                }
                if (letterCount.HasValue || sleepCount.HasValue)
                {
                    (string, int, string)[] cycle = letterCount is { } wait
                        ? [("letter_enter",86,"once"),("holding_letter",wait,"loop"),("letter_exit",82,"once")]
                        : [("tired_enter",84,"once"),("tired_hold",96,"loop"),("tired_exit",60,"once"),
                           ("rest_lower",96,"once"),("rest_seat",48,"loop"),("rest_recline",82,"once"),
                           ("rest_sleep",sleepCount!.Value,sleepMode),("rest_wake",36,"once"),
                           ("rest_rise",84,"once"),("rest_stand",84,"once")];
                    foreach (var (name, length, mode) in cycle)
                    {
                        var frames = Enumerable.Range(1, length).ToArray();
                        bundle["clips"]![name] = JsonSerializer.SerializeToNode(new
                        {
                            schema="chibi-clip/3",clip=name,runtime_timing=true,output=new {fps=rate,frame_count=length},
                            face_overlay=new {enabled=true,mode="uv/1",eligible_segments=new[]{mode}},
                            segments=new Dictionary<string,object> { [mode]=new {start_frame=1,end_frame=length,playback=mode} },
                            frames=frames.Select(index=>new {index,face=clips["sit"].frames.First().face})
                        });
                        bundle["clipPngUris"]![name]=JsonSerializer.SerializeToNode(frames.ToDictionary(i=>i.ToString(),_=>png));
                    }
                }
                if (tail is int next)
                {
                    var data = bundle["clips"]!["thinking"]!;
                    data["segments"] = JsonSerializer.SerializeToNode(new {
                        entry = new { start_frame=1, end_frame=54, playback="once" },
                        loop = new { start_frame=55, end_frame=150, playback="loop" },
                        exit = new { start_frame=151, end_frame=192, playback="once" }
                    });
                    data["face_overlay"]!["eligible_segments"] = JsonSerializer.SerializeToNode(new[] { "entry","loop","exit" });
                    bundle["clipPngUris"]!.AsObject().Remove("thinking");
                    object Part(string name, int first)
                    {
                        var shard = JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(first,96)
                            .ToDictionary(i=>i.ToString(), _=>png));
                        File.WriteAllBytes(Path.Combine(directory.FullName,name),shard);
                        return new { path=name, sha256=Convert.ToHexString(SHA256.HashData(shard)) };
                    }
                    bundle["clipFiles"] = JsonSerializer.SerializeToNode(new {
                        thinking=Part("first.json",1), thinking_tail=Part("tail.json",next)
                    });
                }
                var json = bundle.ToJsonString();
                if (duplicate) json = json.Replace("\"2\":", "\"1\":", StringComparison.Ordinal);
                var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                File.WriteAllBytes(Path.Combine(directory.FullName, "chibi.json"), bytes);
                var file = new StagePackFile("chibi.json", Convert.ToHexString(SHA256.HashData(bytes)));
                var index = StagePackAssets.OpenChibiIndex(directory.FullName, file);
                if (tail.HasValue)
                {
                    Assert.False(index.Clips.ContainsKey("thinking_tail"));
                    if (tamper) File.WriteAllBytes(Path.Combine(directory.FullName,"tail.json"), [1]);
                    using var decoded = JsonDocument.Parse(StagePackAssets.ReadVerifiedClipSlice(
                        directory.FullName,file,index.Clips["thinking"]));
                    Assert.Equal(192,decoded.RootElement.EnumerateObject().Count());
                    Assert.Equal(png,decoded.RootElement.GetProperty("192").GetString());
                }
            }
            Open();
            Open(daily:"react_touch",rate:12,count:31);
            Open(daily:"land_dizzy",rate:12,count:23);
            Assert.Throws<InvalidDataException>(()=>Open(daily:"land_dizzy",rate:12,count:22));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"drag_head",rate:12,count:55));
            Open(daily:"thinking",count:192,tail:97);
            Assert.Throws<InvalidDataException>(()=>Open(daily:"thinking",count:192,tail:96));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"thinking",count:192,tail:98));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"thinking",count:192,tail:97,tamper:true));
            Open(daily:"nod");
            Open(daily:"idle_shift");
            Open(daily:"peek_side");
            Open(daily:"idle_tidy", count:120);
            Open(daily:"stretch_yawn", count:120);
            Open(letterCount:72);
            Open(sleepCount:50);
            Assert.Throws<InvalidDataException>(()=>Open(sleepCount:49));
            Assert.Throws<InvalidDataException>(()=>Open(sleepCount:50,rate:12));
            Assert.Throws<InvalidDataException>(()=>Open(sleepCount:50,sleepMode:"once"));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"rest_wake",count:36));
            Assert.Throws<InvalidDataException>(()=>Open(letterCount:71));
            Assert.Throws<InvalidDataException>(()=>Open(letterCount:72,rate:12));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"letter_enter",count:86));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"greeting",rate:12,count:64));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"nod",rate:12));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"nod",count:95));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"thinking",count:192));
            Assert.Throws<InvalidDataException>(()=>Open(daily:"react_hand"));
            Assert.Throws<InvalidDataException>(() => Open(fps: 12));
            Assert.Throws<InvalidDataException>(() => Open(uv: 4));
            Assert.Throws<InvalidDataException>(() => Open(uv: 6));
            Assert.Throws<InvalidDataException>(() => Open(right: 513));
            Assert.Throws<InvalidDataException>(() => Open(blink: 1.1));
            Assert.Throws<InvalidDataException>(() => Open(duplicate: true));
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

    [Fact]
    public void OpenChibiIndex_loads_verified_sharded_clipFiles_and_rejects_tampering_or_traversal()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-sharded-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "stage", "clips"));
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
                    face_overlay = new { enabled = false, mode = "baked", eligible_segments = Array.Empty<string>() },
                    frames = new[] { new { index = 1 } },
                    segments = new { loop = new { start_frame = 1, end_frame = 1, playback = "loop" } },
                };
                clipPngUris[clip] = new Dictionary<string, string> { ["1"] = pngUri };
            }

            clipDefs["drag_head"] = new
            {
                schema = "chibi-clip/2",
                clip = "drag_head",
                output = new { fps = 12, frame_count = 2 },
                face_overlay = new { enabled = false, mode = "baked", eligible_segments = Array.Empty<string>() },
                frames = new[] { new { index = 1 }, new { index = 2 } },
                segments = new
                {
                    lift = new { start_frame = 1, end_frame = 1, playback = "once" },
                    hold = new { start_frame = 2, end_frame = 2, playback = "loop" },
                },
            };

            var shardBytes = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
            {
                ["1"] = pngUri,
                ["2"] = pngUri,
            });
            var shardRel = "stage/clips/drag_head.json";
            var shardPath = Path.Combine(directory.FullName, "stage", "clips", "drag_head.json");
            File.WriteAllBytes(shardPath, shardBytes);
            var shardHash = Convert.ToHexString(SHA256.HashData(shardBytes)).ToLowerInvariant();

            var chibiBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                clipFiles = new Dictionary<string, object>
                {
                    ["drag_head"] = new { path = shardRel, sha256 = shardHash },
                },
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
            });
            var chibiPath = Path.Combine(directory.FullName, "stage", "chibi.json");
            File.WriteAllBytes(chibiPath, chibiBytes);
            var descriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(chibiBytes)));

            var index = StagePackAssets.OpenChibiIndex(directory.FullName, descriptor);
            Assert.Equal(8, index.Clips.Count);
            Assert.Equal(shardRel, index.Clips["drag_head"].RelativePath);

            var loadedShard = StagePackAssets.ReadVerifiedClipSlice(directory.FullName, descriptor, index.Clips["drag_head"]);
            Assert.Equal(shardBytes, loadedShard);

            // Tampered shard fails hash check
            File.WriteAllBytes(shardPath, shardBytes.Select((b, idx) => idx == 2 ? (byte)(b ^ 0x10) : b).ToArray());
            Assert.Throws<InvalidDataException>(() => StagePackAssets.ReadVerifiedClipSlice(directory.FullName, descriptor, index.Clips["drag_head"]));

            // Traversal path in clipFiles fails
            var badChibiBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                clipFiles = new Dictionary<string, object>
                {
                    ["drag_head"] = new { path = "../drag_head.json", sha256 = shardHash },
                },
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
            });
            File.WriteAllBytes(chibiPath, badChibiBytes);
            var badDescriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(badChibiBytes)));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.OpenChibiIndex(directory.FullName, badDescriptor));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OpenChibiIndex_validates_and_emits_chibi_interaction_v1_and_rejects_invalid_zones()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-interaction-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "stage"));
            var pngUri = "data:image/png;base64," + Png;
            var clipDefs = new Dictionary<string, object>();
            var clipPngUris = new Dictionary<string, object>();
            foreach (var clip in new[] { "sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land", "drag_head", "head_pat", "peek_side" })
            {
                clipDefs[clip] = new
                {
                    schema = "chibi-clip/2",
                    clip,
                    output = new { fps = 12, frame_count = 1 },
                    face_overlay = new { enabled = false, mode = "baked", eligible_segments = Array.Empty<string>() },
                    frames = new[] { new { index = 1 } },
                    segments = new { loop = new { start_frame = 1, end_frame = 1, playback = "loop" } },
                };
                clipPngUris[clip] = new Dictionary<string, string> { ["1"] = pngUri };
            }

            var validBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
                interaction = new
                {
                    schema = "chibi-interaction/1",
                    default_drag_zone = "collar",
                    zones = new object[]
                    {
                        new
                        {
                            id = "head",
                            priority = 20,
                            hit = new { anchor = "head_anchor", offset_px = new[] { 0, -6 }, radius_px = 74 },
                            pivot_px = new[] { 256, 128 },
                            tap = new { clip = "head_pat", emotion = "happy", rub_loop = true },
                            drag = new
                            {
                                clip = "drag_head",
                                fallback_clip = "drag-land",
                                anchor_lock_ms = 140,
                                physics = new { max_tilt_deg = 14, stiffness = 18, damping = 0.78 },
                            },
                        },
                        new
                        {
                            id = "collar",
                            priority = 15,
                            hit = new { bbox_norm = new[] { 0.30, 0.42, 0.70, 0.56 } },
                            drag = new { clip = "drag-land" },
                        },
                    },
                    idle_fidgets = new[]
                    {
                        new { clip = "peek_side", weight = 3, min_gap_sec = 18 },
                    },
                },
            });
            var chibiPath = Path.Combine(directory.FullName, "stage", "chibi.json");
            File.WriteAllBytes(chibiPath, validBytes);
            var descriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(validBytes)));

            var index = StagePackAssets.OpenChibiIndex(directory.FullName, descriptor);
            using var indexDoc = JsonDocument.Parse(index.IndexUtf8);
            Assert.Equal("chibi-interaction/1", indexDoc.RootElement.GetProperty("interaction").GetProperty("schema").GetString());

            // Invalid zone id should fail validation
            var invalidBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
                interaction = new
                {
                    schema = "chibi-interaction/1",
                    zones = new[]
                    {
                        new { id = "unknown_zone", priority = 10, hit = new { bbox_norm = new[] { 0.2, 0.2, 0.8, 0.8 } } },
                    },
                },
            });
            File.WriteAllBytes(chibiPath, invalidBytes);
            var invalidDesc = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(invalidBytes)));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.OpenChibiIndex(directory.FullName, invalidDesc));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OpenChibiIndex_rejects_duplicate_clip_in_both_inline_and_sharded_maps()
    {
        var directory = Directory.CreateTempSubdirectory("fgopet-stage-dup-");
        try
        {
            Directory.CreateDirectory(Path.Combine(directory.FullName, "stage", "clips"));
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
                    face_overlay = new { enabled = false, mode = "baked", eligible_segments = Array.Empty<string>() },
                    frames = new[] { new { index = 1 } },
                    segments = new { loop = new { start_frame = 1, end_frame = 1, playback = "loop" } },
                };
                clipPngUris[clip] = new Dictionary<string, string> { ["1"] = pngUri };
            }

            var shardBytes = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["1"] = pngUri });
            File.WriteAllBytes(Path.Combine(directory.FullName, "stage", "clips", "sit.json"), shardBytes);
            var shardHash = Convert.ToHexString(SHA256.HashData(shardBytes)).ToLowerInvariant();

            var chibiBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                clips = clipDefs,
                clipPngUris,
                clipFiles = new Dictionary<string, object>
                {
                    ["sit"] = new { path = "stage/clips/sit.json", sha256 = shardHash },
                },
                faceAtlas = new { schema = "chibi-face-atlas/1", crop_origin_px = new[] { 0, 0 }, ref_head_anchor = new { center_px = new[] { 10, 10 } } },
                fgMaskUri = pngUri,
                facePatchUris = new Dictionary<string, string> { ["ordinary_closed"] = pngUri },
                propUris = new Dictionary<string, string> { ["letter"] = pngUri },
            });
            File.WriteAllBytes(Path.Combine(directory.FullName, "stage", "chibi.json"), chibiBytes);
            var descriptor = new StagePackFile("stage/chibi.json", Convert.ToHexString(SHA256.HashData(chibiBytes)));
            Assert.Throws<InvalidDataException>(() => StagePackAssets.OpenChibiIndex(directory.FullName, descriptor));
        }
        finally { directory.Delete(recursive: true); }
    }
}
