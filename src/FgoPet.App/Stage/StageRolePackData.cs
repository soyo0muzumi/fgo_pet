using System.IO;
using System.Runtime;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using FgoPet.App.Bootstrap;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Infrastructure.Packs;
using FgoPet.App.Runtime;

namespace FgoPet.App.Stage;

internal sealed class StageRolePackData(AppPaths paths, ILogger<StageRolePackData> log) : IDisposable
{
    private readonly object gate = new();
    private (string Package, string Version, string Appearance)? key;
    private StagePackManifest? metadata;
    private string? root;
    private string? name;
    private string? previewPath;
    private string? preview;
    private StageChibiIndex? chibiIndexData;
    private bool chibiRead;
    private readonly Dictionary<(string Clip,string Segment),int> actionDurations = new();
    private void IndexDurations(byte[] index)
    {
        actionDurations.Clear();
        using var json = JsonDocument.Parse(index);
        foreach (var clip in json.RootElement.GetProperty("clips").EnumerateObject())
        {
            var doc = clip.Value;
            if (!doc.TryGetProperty("runtime_timing", out var timing) || timing.ValueKind != JsonValueKind.True) continue;
            var fps = doc.GetProperty("output").GetProperty("fps").GetInt32();
            foreach (var segment in doc.GetProperty("segments").EnumerateObject())
            {
                var range = segment.Value;
                var count = range.GetProperty("end_frame").GetInt32() - range.GetProperty("start_frame").GetInt32() + 1;
                actionDurations[(clip.Name, segment.Name)] = (int)Math.Ceiling(count * 1000.0 / fps);
            }
        }
    }
    private double runSpeedDip = 175;

    internal double RunSpeedDip { get { lock (gate) return runSpeedDip; } }

    // Sending a letter must never open a pack or decode a clip on the UI thread.
    internal (string[] Declared, string[] Clips, IReadOnlyList<string> Emotions) LoadedActions(
        ActiveRoleState role, bool hasThinkingClip)
    {
        lock (gate)
        {
            if (key != (role.PackageId, role.PackageVersion, role.AppearanceId) || metadata is null || chibiIndexData is null)
                return ([], [], []);
            return (metadata.Actions.Select(action => action.Id).ToArray(),
                chibiIndexData.Clips.Keys.Where(id => hasThinkingClip || id != "thinking").ToArray(),
                metadata.Emotions);
        }
    }

    internal (StagePackManifest? Stage, string? Name) Read(ActiveRoleState? role)
    {
        lock (gate)
        {
            Select(role);
            return (metadata, name);
        }
    }

    internal byte[]? ReadChibi(ActiveRoleState? role, string? clipId)
    {
        lock (gate)
        {
            Select(role);
            if (!chibiRead)
            {
                try
                {
                    if (metadata?.Chibi is { } asset)
                    {
                        chibiIndexData = StagePackAssets.OpenChibiIndex(root!, asset);
                        IndexDurations(chibiIndexData.IndexUtf8);
                        runSpeedDip = chibiIndexData.RunSpeedDip;
                        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                    }
                    else Diagnostic("bundle.select", "STAGE_CHIBI_MISSING");
                }
                catch (Exception error) when (InvalidAsset(error)) { Diagnostic("bundle.verify", "STAGE_CHIBI_INVALID"); }
                chibiRead = true;
            }
            if (clipId is null) return chibiIndexData?.IndexUtf8;
            if (chibiIndexData is null || metadata?.Chibi is not { } chibiAsset ||
                !chibiIndexData.Clips.TryGetValue(clipId, out var slice))
                return null;
            try
            {
                return StagePackAssets.ReadVerifiedClipSlice(root!, chibiAsset, slice);
            }
            catch (Exception error) when (InvalidAsset(error))
            {
                Diagnostic("bundle.verify", "STAGE_CHIBI_INVALID");
                return null;
            }
        }
    }

    // Consult only the verified in-memory index. A legacy declaration of "nod"
    // alone does not mean the character has an authored acknowledgement.
    internal bool HasDailyMotions(ActiveRoleState? role)
    {
        lock (gate)
            return role is not null && key == (role.PackageId, role.PackageVersion, role.AppearanceId) && chibiIndexData is not null &&
                actionDurations.GetValueOrDefault(("nod", "once")) == 4000 &&
                actionDurations.GetValueOrDefault(("thinking", "loop")) == 4000;
    }

    internal bool HasLetterMotions(ActiveRoleState? role)
    {
        lock (gate)
            return role is not null && key == (role.PackageId, role.PackageVersion, role.AppearanceId) && chibiIndexData is not null &&
                actionDurations.ContainsKey(("letter_enter", "once")) &&
                actionDurations.ContainsKey(("holding_letter", "loop")) &&
                actionDurations.ContainsKey(("letter_exit", "once"));
    }

    internal bool HasRestMotions(ActiveRoleState? role)
    {
        lock (gate)
            return role is not null && key == (role.PackageId, role.PackageVersion, role.AppearanceId) && chibiIndexData is not null &&
                actionDurations.ContainsKey(("tired_hold", "loop")) &&
                actionDurations.ContainsKey(("rest_sleep", "loop"));
    }

    internal int FrontTurnDurationMs(ActiveRoleState? role)
    {
        lock (gate)
        {
            if (role is null || key != (role.PackageId, role.PackageVersion, role.AppearanceId) || chibiIndexData is null ||
                !actionDurations.ContainsKey(("sit", "turn_back"))) return 0;
            return actionDurations.GetValueOrDefault(("sit", "turn_front"));
        }
    }

    internal int? AuthoredActionDurationMs(ActiveRoleState? role, string clip, string segment)
    {
        lock (gate)
        {
            Select(role);
            if (chibiIndexData is null || !actionDurations.TryGetValue((clip,segment), out var duration))
                return null;
            // Keep the host's original grace period for older packs. Longer
            // turns need both segments and one touch frame of scheduling slack.
            var margin = 750;
            if (clip is "head_pat" or "poke_cheek" &&
                actionDurations.TryGetValue(("sit", "turn_front"), out var front) &&
                actionDurations.TryGetValue(("sit", "turn_back"), out var back))
                margin = Math.Max(margin, front + back + 83);
            return duration + margin;
        }
    }

    internal string? HandoffKey(ActiveRoleState? role)
    {
        lock (gate)
        {
            Select(role);
            if (role is null || metadata?.Handoff is not { } h || h.AppearanceId != role.AppearanceId) return null;
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{role.PackageId}/{role.PackageVersion}/{role.AppearanceId}/" +
                string.Join("/", h.Assets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Value.Sha256)))));
        }
    }

    internal byte[]? ReadHandoff(ActiveRoleState? role, string name, string key)
    {
        lock (gate)
        {
            if (HandoffKey(role) != key || metadata?.Handoff is not { } h) return null;
            try { return h.Read(root!, name); }
            catch (Exception error) when (InvalidAsset(error))
            { Diagnostic("handoff.verify", "STAGE_HANDOFF_INVALID"); return null; }
        }
    }

    // Reading the photo strip must not evict the active renderer's clip index.
    internal string? ReadOutfitPhoto(StageOutfit outfit)
    {
        if (!SafeComponent(outfit.PackageId) || !SafeComponent(outfit.Version)) return null;
        try
        {
            var directory = Path.Combine(paths.PackagesRoot, outfit.PackageId, outfit.Version);
            var manifest = ReadManifest(directory);
            if (manifest.PackageId != outfit.PackageId || manifest.ServantId != outfit.ServantId ||
                manifest.PackageVersion != outfit.Version || !manifest.Appearances.Any(a => a.AppearanceId == outfit.Id) ||
                string.IsNullOrEmpty(manifest.PreviewPath) || !manifest.Files.Contains(manifest.PreviewPath)) return null;
            var bytes = StagePackAssets.ReadVerified(directory, new(manifest.PreviewPath, outfit.PreviewSha256), 512 * 1024);
            StagePackAssets.ValidatePng(bytes);
            return "data:image/png;base64," + Convert.ToBase64String(bytes);
        }
        catch (Exception error) when (InvalidAsset(error))
        {
            Diagnostic("wardrobe.photo", "STAGE_PREVIEW_UNAVAILABLE");
            return null;
        }
    }

    internal string? ReadPreview(ActiveRoleState? role)
    {
        lock (gate)
        {
            Select(role);
            if (previewPath is null) return preview;
            try
            {
                var bytes = StagePackAssets.ReadFile(root!, previewPath, 2 * 1024 * 1024);
                StagePackAssets.ValidatePng(bytes);
                preview = "data:image/png;base64," + Convert.ToBase64String(bytes);
            }
            catch (Exception error) when (InvalidAsset(error)) { Diagnostic("preview.verify", "STAGE_PREVIEW_UNAVAILABLE"); }
            previewPath = null;
            return preview;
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

    internal ActiveRoleState? ReadStageRole(PortraitSelection selection, bool verifyStageAssets = false)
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
            if (verifyStageAssets)
            {
                if (manifest.Stage.Chibi is not { } chibi || manifest.Stage.Handoff is not { } handoff ||
                    handoff.AppearanceId != selection.AppearanceId) return null;
                _ = StagePackAssets.OpenChibiIndex(directory, chibi);
                handoff.Verify(directory);
            }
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
        (string, string, string)? next = role is null ? null : (role.PackageId, role.PackageVersion, role.AppearanceId);
        if (key == next) return;
        key = next;
        (metadata, root, name, chibiIndexData, chibiRead, previewPath, preview) = (null, null, null, null, false, null, null);
        runSpeedDip = 175;
        actionDurations.Clear();
        if (role is null || !SafeComponent(role.PackageId) || !SafeComponent(role.PackageVersion)) return;
        try
        {
            var directory = Path.Combine(paths.PackagesRoot, role.PackageId, role.PackageVersion);
            var manifest = ReadManifest(directory);
            if (manifest.PackageId != role.PackageId || manifest.PackageVersion != role.PackageVersion) return;
            (metadata, root, name) = (manifest.Stage, directory, manifest.DisplayName);
            if (metadata?.Handoff is { } h && !h.IsValid(manifest.Files)) metadata = metadata with { Handoff = null };
            previewPath = manifest.PreviewPath;
        }
        catch (Exception error) when (InvalidAsset(error)) { Diagnostic("manifest.verify", "STAGE_MANIFEST_UNAVAILABLE"); }
    }

    public void Dispose()
    {
        lock (gate) Select(null);
    }

    private void Diagnostic(string phase, string code) =>
        log.LogInformation("Stage R4 {TimeUtc} {Phase} {Code}", DateTimeOffset.UtcNow, phase, code);

    private static bool SafeComponent(string id) => id is not ("." or "..") && id.Length > 0 &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '+');
    private static bool InvalidAsset(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or PackFailureException or FormatException;
}
