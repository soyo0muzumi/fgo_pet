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
}
