using Microsoft.Extensions.Logging;
using System.IO;
using System.Text;
using System.Text.Json;
using FgoPet.App.Bootstrap;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Infrastructure.Packs;
using FgoPet.App.Runtime;

namespace FgoPet.App.Stage;

internal sealed class StageRolePackData(AppPaths paths, ILogger<StageRolePackData> log)
{
    private readonly object gate = new();
    private (string Package, string Version)? key;
    private StagePackManifest? metadata;
    private string? root;
    private string? name;
    private byte[]? chibi;
    private bool chibiRead;

    internal (StagePackManifest? Stage, string? Name) Read(ActiveRoleState? role)
    {
        lock (gate)
        {
            Select(role);
            return (metadata, name);
        }
    }

    internal byte[]? ReadChibi(ActiveRoleState? role)
    {
        lock (gate)
        {
            Select(role);
            if (!chibiRead)
            {
                try
                {
                    if (metadata?.Chibi is { } asset)
                        chibi = Encoding.UTF8.GetBytes(StagePackAssets.ReadChibi(root!, asset).GetRawText());
                    else Diagnostic("bundle.select", "STAGE_CHIBI_MISSING");
                }
                catch (Exception error) when (InvalidAsset(error)) { Diagnostic("bundle.verify", "STAGE_CHIBI_INVALID"); }
                chibiRead = true;
            }
            return chibi;
        }
    }

    internal string? Sticker(ActiveRoleState? role, string id)
    {
        lock (gate)
        {
            Select(role);
            if (metadata?.Stickers.FirstOrDefault(sticker => sticker.Id == id) is not { } sticker) return null;
            try
            {
                var bytes = StagePackAssets.ReadVerified(root!, sticker.Image, 512 * 1024);
                StagePackAssets.ValidatePng(bytes);
                return "data:image/png;base64," + Convert.ToBase64String(bytes);
            }
            catch (Exception error) when (InvalidAsset(error)) { Diagnostic("sticker.verify", "STAGE_STICKER_INVALID"); return null; }
        }
    }

    internal ActiveRoleState? ReadStageRole(PortraitSelection selection)
    {
        if (selection.PackageVersion is not { } version || !SafeComponent(selection.PackageId) || !SafeComponent(version))
            return null;
        try
        {
            var directory = Path.Combine(paths.PackagesRoot, selection.PackageId, version);
            var manifest = ReadManifest(directory);
            var slot = manifest.Appearances.FirstOrDefault(a => a.AppearanceId == selection.AppearanceId);
            if (manifest.PackageId != selection.PackageId || manifest.PackageVersion != version ||
                manifest.Stage is null || slot is null) return null;
            var appearanceBytes = StagePackAssets.ReadFile(directory, slot.ManifestPath, 1024 * 1024);
            var appearance = PackJson.DeserializeStrict<AppearanceManifestV3>(Encoding.UTF8.GetString(appearanceBytes));
            var appearanceRoot = Path.GetDirectoryName(Path.Combine(directory, slot.ManifestPath))!;
            if (appearance.AppearanceId != selection.AppearanceId || !AppearanceValidator.ValidateStatic(appearance, appearanceRoot).IsValid)
                return null;
            return new(manifest.PackageId, appearance.AppearanceId, manifest.PackageVersion, manifest.ServantId);
        }
        catch (Exception error) when (InvalidAsset(error))
        {
            Diagnostic("role.verify", "STAGE_APPEARANCE_INVALID");
            return null;
        }
    }

    private static PackManifestV1 ReadManifest(string directory) =>
        PackJson.DeserializeStrict<PackManifestV1>(Encoding.UTF8.GetString(
            StagePackAssets.ReadFile(directory, "package.json", 1024 * 1024)));

    private void Select(ActiveRoleState? role)
    {
        (string, string)? next = role is null ? null : (role.PackageId, role.PackageVersion);
        if (key == next) return;
        key = next;
        (metadata, root, name, chibi, chibiRead) = (null, null, null, null, false);
        if (role is null || !SafeComponent(role.PackageId) || !SafeComponent(role.PackageVersion)) return;
        try
        {
            var directory = Path.Combine(paths.PackagesRoot, role.PackageId, role.PackageVersion);
            var manifest = ReadManifest(directory);
            if (manifest.PackageId != role.PackageId || manifest.PackageVersion != role.PackageVersion) return;
            (metadata, root, name) = (manifest.Stage, directory, manifest.DisplayName);
        }
        catch (Exception error) when (InvalidAsset(error)) { Diagnostic("manifest.verify", "STAGE_MANIFEST_UNAVAILABLE"); }
    }

    private void Diagnostic(string phase, string code) =>
        log.LogInformation("Stage R4 {TimeUtc} {Phase} {Code}", DateTimeOffset.UtcNow, phase, code);

    private static bool SafeComponent(string id) => id is not ("." or "..") && id.Length > 0 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+');
    private static bool InvalidAsset(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or PackFailureException or FormatException;
}
