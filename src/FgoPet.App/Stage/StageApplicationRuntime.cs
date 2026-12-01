using System.IO;
using FgoPet.App.Bootstrap;
using FgoPet.App.Runtime;
using FgoPet.Infrastructure.Packs;
using FgoPet.Kernel.Companion;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal static class StageApplicationRuntime
{
    private const string MashRoleId = "official.mash";

    internal static string ResolveStageRoot(AppPaths paths) =>
        Environment.GetEnvironmentVariable("FGO_PET_STAGE_ROOT") is null ? paths.StorageRoot : StageRpcHost.GetStageRoot();

    internal static CompanionStageBridge CreateBridge(string stageRoot, AppPaths paths, AppRuntime runtime,
        StageDeskKitRoutes routes, TimeProvider clock, StagePerformanceRoutes? performance = null,
        StageProactiveRoutes? proactive = null, StageR4PreferenceStore? preferences = null, StageRolePackData? packData = null)
    {
        var profiles = new JsonCompanionProfileStore(stageRoot, clock);
        var bridge = new CompanionStageBridge(GetIdentity, profiles, new StageOfflineMirrors(stageRoot),
            (request, token) => request.Action switch
            {
                "stage.perform" when performance is not null => performance.ExecuteAsync(request, token),
                "stage.propose_proactive" when proactive is not null => proactive.ExecuteAsync(request, token),
                _ => routes.ExecuteAsync(request, token),
            }, clock, preferences is null ? null : () => preferences.Current.ProactiveRemind);
        proactive?.Attach(bridge);
        if (performance is not null)
            performance.SpeechInterrupted += payload => bridge.TryPublishLocalSpeechInterruption(payload);
        return bridge;

        StageRoleIdentity GetIdentity()
        {
            var active = runtime.ActiveRole;
            string roleId = active?.PackageId ?? MashRoleId;
            var overlay = profiles.Read(roleId).IdentityOverlay;
            var persona = active is null ? null : PersonaManifestReader.ReadOptional(
                Path.Combine(paths.PackagesRoot, active.PackageId, active.PackageVersion), active.ServantId);
            var appearance = active is null ? null : persona?.FindAppearance(active.AppearanceId);
            string? personaPrompt = persona?.CoreText;
            if (appearance is not null)
                personaPrompt = string.Concat(personaPrompt, "\n\n", appearance.Text);
            var pack = packData?.Read(active);
            var stage = pack?.Stage;
            return new(roleId, $"main:{roleId}", $"ltr_initial:{roleId}", "envelope", new
            {
                roleId,
                roleName = pack?.Name ?? (roleId == MashRoleId ? "Mash Kyrielight" : active!.ServantId),
                appearanceId = active?.AppearanceId,
                userNickname = overlay.UserNickname ?? appearance?.DefaultAddress ?? persona?.DefaultAddress,
                personaPrompt,
                knowledgeBlocks = Array.Empty<object>(),
                actions = stage?.Actions ?? [],
                emotions = stage?.Emotions ?? [],
                stickers = stage?.Stickers.Select(sticker => new { sticker.Id, sticker.Label, sticker.Intent }).ToArray() ?? [],
            });
        }
    }
}
