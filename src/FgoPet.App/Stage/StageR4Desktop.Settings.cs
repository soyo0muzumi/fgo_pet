using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using FgoPet.App.Windowing;
using FgoPet.Core.Packs;
using System.Text.Json;
using System.Windows;
using FgoPet.Core.Portraits;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;
using Microsoft.Extensions.Logging;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private async ValueTask<WebSurfaceCommandResult> SettingsCommand(Window owner, CompanionStageViewState state,
        string action, JsonElement data, CancellationToken token)
    {
        switch (action)
        {
            case "settings.preferences":
                var interactionVolume = Number(data, "interactionVoiceVolume");
                var effectsVolume = Number(data, "effectsVolume");
                if ((data.TryGetProperty("effectsVolume", out _) && effectsVolume is not (>= 0 and <= 100)) ||
                    (data.TryGetProperty("effectsEnabled", out _) && Flag(data, "effectsEnabled") is null))
                    return Fail();
                if (data.TryGetProperty("interactionVoiceVolume", out _) && interactionVolume is not (>= 0 and <= 100))
                    return Fail();
                var defaultSilent = !preferences.Current.InteractionVoiceEnabled && speech.Load().Connection.Volume == 0;
                var previousDockSide = preferences.Current.DockSide;
                bool PersonalFlag(string name, bool current) =>
                    PersonalDesktop.Enabled ? Flag(data, name) ?? current : current;
                if (!preferences.TryUpdate(current => current with
                {
                    ProactiveRemind = Field(data, "proactiveRemind") ?? current.ProactiveRemind,
                    DockSide = Field(data, "dockSide") ?? current.DockSide,
                    Theme = Field(data, "theme") ?? current.Theme,
                    PetTop = Flag(data, "petTop") ?? current.PetTop,
                    PropTop = Flag(data, "propTop") ?? current.PropTop,
                    Fold = Flag(data, "fold") ?? current.Fold,
                    VoiceEnabled = Flag(data, "voiceEnabled") ?? current.VoiceEnabled,
                    EffectsEnabled = Flag(data, "effectsEnabled") ?? current.EffectsEnabled,
                    EffectsVolume = effectsVolume is { } level ? (int)level : current.EffectsVolume,
                    InteractionVoiceEnabled = Flag(data, "interactionVoiceEnabled") ?? current.InteractionVoiceEnabled,
                    InteractionVoiceVolume = interactionVolume is { } value ? (int)value :
                        defaultSilent && Flag(data, "interactionVoiceEnabled") == true ? 0 : current.InteractionVoiceVolume,
                    TopicSearch = PersonalFlag("topicSearch", current.TopicSearch),
                    RoutinePaused = PersonalFlag("routinePaused", current.RoutinePaused),
                    DailyNotes = PersonalFlag("dailyNotes", current.DailyNotes),
                    WeeklyReview = PersonalFlag("weeklyReview", current.WeeklyReview),
                    InvitationLimit = PersonalDesktop.Enabled && Number(data, "invitationLimit") is { } limit
                        ? (int)Math.Clamp(limit, -1, 9) : current.InvitationLimit,
                    ReduceMotion = Flag(data, "reduceMotion") ?? current.ReduceMotion,
                    BackendMode = Field(data, "backendMode") ?? current.BackendMode,
                    Scale = Number(data, "scale") is { } scale ? (int)Math.Clamp(scale, -1, 101) : current.Scale,
                })) return Fail();
                var speechSettings = speech.Load();
                var volume = Number(data, "voiceVolume");
                if (volume is < 0 or > 100) return Fail();
                bool? mute = Flag(data, "muteAll");
                if (mute is not null || volume is not null)
                {
                    var nextMute = mute ?? speechSettings.Connection.DoNotDisturb;
                    var nextVolume = volume is { } percent ? percent / 100d : speechSettings.Connection.Volume;
                    speech.Save(speechSettings with { Connection = speechSettings.Connection with
                        { DoNotDisturb = nextMute, Volume = nextVolume } });
                    UpdatePropSoundSettings(nextMute, nextVolume);
                }
                var prefs = preferences.Current;
                RefreshPropSound();
                voice.Select(runtime.ActiveRole, prefs.InteractionVoiceEnabled);
                if (mute == true || !prefs.InteractionVoiceEnabled || prefs.InteractionVoiceVolume == 0 || prefs.ReduceMotion)
                    SilenceReactions(mute == true);
                if (mute == true || !prefs.VoiceEnabled)
                    performance.StopSpeech(FgoPet.Core.Speech.StageSpeechInterruption.MuteToggled);
                if (drawer is not null) drawer.Topmost = prefs.PetTop;
                if (petStage is not null) petStage.Topmost = prefs.PetTop;
                PublishPetPreferences();
                foreach (var prop in open.Values) prop.Topmost = prefs.PropTop;
                if (Field(data, "dockSide") is { } nextSide && nextSide != previousDockSide)
                    HidePropsForDockChange(except: DeskPropKind.Settings);
                Dock();
                foreach (var prop in open.Values)
                    if (prop.Content is WebView2SurfaceHost host) host.PostEvent(new { type = "settings.changed", preferences = prefs });
                return Ok(prefs);
            case "settings.profile":
                var nickname = Field(data, "nickname")?.Trim();
                if (nickname is { Length: > 80 } || nickname?.Any(char.IsControl) == true) return Fail();
                var mode = Field(data, "proactiveMode") ?? state.Profile.ProactivePreferences.Mode;
                var start = Field(data, "quietStart");
                var end = Field(data, "quietEnd");
                if (mode is not ("gentle" or "active" or "off") || (start is null) != (end is null)) return Fail();
                if (start is not null && end is not null && (start.Length > 0 || end.Length > 0) &&
                    (!ValidTime(start) || !ValidTime(end) || start == end)) return Fail();
                var quiet = start is null ? state.Profile.ProactivePreferences.QuietHoursLocal
                    : start.Length == 0 ? [] : new[] { $"{start}-{end}" };
                var identity = data.TryGetProperty("nickname", out _) ? state.Profile.IdentityOverlay with
                    { UserNickname = string.IsNullOrEmpty(nickname) ? null : nickname } : state.Profile.IdentityOverlay;
                var revision = Number(data, "expectedRevision");
                return revision == state.Profile.Revision && bridge.TryUpdateProfile(state.RoleId, revision.Value, identity,
                    state.Profile.ConfirmedPreferences, new(mode, quiet)) ? Ok() : Fail("PROFILE_CONFLICT");
            case "settings.pack.list":
                var catalog = await packages.ListServantsAsync(token);
                return Ok(await Task.Run(() => catalog.Select(item => new
                {
                    id = item.PackageId, name = item.DisplayName, version = item.PackageVersion,
                    appearances = item.Appearances.Select(a => new { id = a.AppearanceId, version = a.PackageVersion,
                        name = StageWardrobe.Find(item.PackageId, item.ServantId, a.AppearanceId, a.PackageVersion)?.Name ?? a.AppearanceId }),
                    outfits = StageWardrobe.Installed(item).Select(o => new
                    {
                        o.Id, o.Version, o.Name, o.CenterX, o.SoleY, image = pack.ReadOutfitPhoto(o),
                    }).ToArray(),
                }).ToArray(), token));
            case "settings.pack.import":
                using (EnterModalDialog(DeskPropKind.Settings))
                {
                    var import = new OpenFileDialog
                    {
                        Filter = "FGO Pet 角色包 (*.fgopetpack)|*.fgopetpack",
                        CheckFileExists = true,
                        FileName = offeredPack ?? "",
                    };
                    offeredPack = null;
                    if (import.ShowDialog(owner) != true) return Ok();
                    return await ImportPack(owner, import.FileName, token);
                }
            case "settings.pack.activate":
                var package = Field(data, "id");
                var appearance = Field(data, "appearanceId");
                var version = Field(data, "version");
                if (package is not { Length: > 0 and <= 128 } || appearance is not { Length: > 0 and <= 128 } ||
                    version is not { Length: > 0 and <= 128 }) return Fail();
                var available = await packages.ListServantsAsync(token);
                if (!available.Any(item => item.PackageId == package &&
                    item.Appearances.Any(a => a.AppearanceId == appearance && a.PackageVersion == version))) return Fail();
                var chosen = new PortraitSelection(package, appearance, version);
                if (Flag(data, "outfit") == true && !StageWardrobe.IsWardrobeChange(runtime.ActiveRole, chosen))
                    return Fail("ROLE_SWITCH_BLOCKED");
                if (StageWardrobe.IsWardrobeChange(runtime.ActiveRole, chosen)) return QueueWardrobe(chosen);
                if (pending is not null || run is not null || wardrobeSwitching) return Fail("ROLE_SWITCH_BLOCKED");
                queuedWardrobe = null;
                return await ActivatePack(chosen, token);
            case "settings.profile.export":
                using (EnterModalDialog(DeskPropKind.Settings))
                {
                    var save = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "relationship-profile.v1.json",
                        AddExtension = true, OverwritePrompt = true };
                    if (save.ShowDialog(owner) == true)
                        await File.WriteAllTextAsync(save.FileName, JsonSerializer.Serialize(state.Profile, Json), token);
                    return Ok();
                }
            default:
                return Fail();
        }
    }

    private async ValueTask<WebSurfaceCommandResult> ImportPack(Window owner, string path, CancellationToken token)
    {
        LogStage("pack.install", "STAGE_PACK_INSTALL_STARTED");
        var installed = await installer.InstallAsync(path, token);
        var duplicate = !installed.Installed &&
            installed.Failure is { Code: PackErrorCode.PackageArchiveInvalid, Message: var reason } &&
            reason.EndsWith("已安装，不会覆盖已有版本。", StringComparison.Ordinal);
        if (!installed.Installed && !duplicate)
        {
            LogStage("pack.install", "PACK_INSTALL_FAILED");
            return Fail("PACK_INSTALL_FAILED");
        }

        var identity = installed.Identity;
        if (duplicate && identity is null)
            identity = await Task.Run(() => ReadImportIdentity(path), token);
        await packages.ScanAsync(token);
        var available = await packages.ListServantsAsync(token);
        var servant = available.FirstOrDefault(item => item.PackageId == identity?.PackageId &&
            item.Appearances.Any(a => a.PackageVersion == identity.PackageVersion));
        var appearance = servant?.Appearances.FirstOrDefault(a => a.PackageVersion == identity?.PackageVersion);
        if (identity is null || appearance is null)
        {
            LogStage("pack.install", duplicate ? "PACK_ALREADY_INSTALLED" : "STAGE_PACK_ACTIVATION_UNAVAILABLE");
            return duplicate ? Fail("PACK_ALREADY_INSTALLED") : Ok();
        }

        var selection = new PortraitSelection(identity.PackageId, appearance.AppearanceId, identity.PackageVersion);
        if (duplicate)
        {
            LogStage("pack.install", "PACK_ALREADY_INSTALLED");
            if (pending is not null || run is not null)
            {
                MessageBox.Show(owner, "此版本已安装。当前信笺处理结束后，即可从角色包列表切换。", "角色包已安装",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return Ok(new { code = "PACK_ALREADY_INSTALLED", selection, activated = false });
            }
            if (MessageBox.Show(owner, $"版本 {identity.PackageVersion} 已安装。现在切换到这个版本？", "角色包已安装",
                MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                return Ok(new { code = "PACK_ALREADY_INSTALLED", selection, activated = false });
        }
        else LogStage("pack.install", "STAGE_PACK_INSTALLED");

        if (!duplicate && (pending is not null || run is not null)) return Ok();
        var result = await ActivatePack(selection, token);
        return duplicate && result.Success ? Ok(new { code = "PACK_ALREADY_INSTALLED", selection, activated = true }) : result;
    }

    private PackIdentity? ReadImportIdentity(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            if (archive.GetEntry("package.json") is not { Length: > 0 and <= 1048576 } entry) return null;
            using var input = entry.Open();
            var bytes = new byte[(int)entry.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1) return null;
            var manifest = PackJson.DeserializeStrict<PackManifestV1>(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            return new(manifest.PackageId, manifest.PackageVersion);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or
            JsonException or PackFailureException)
        {
            LogStage("pack.identity", "STAGE_PACK_IDENTITY_UNAVAILABLE");
            return null;
        }
    }

    private bool activatingPack;
    private bool triedBundledPack;

    private async Task RestoreStageRole(CancellationToken token)
    {
        try
        {
            var selection = characterSettings.Load().Selection;
            var location = await packages.ResolveStartupSelectionAsync(selection, token);
            if (location is null && selection is null && !triedBundledPack)
            {
                triedBundledPack = true;
                var archive = Path.Combine(AppContext.BaseDirectory, "role-packs", "default-mash.fgopetpack");
                var expected = PersonalDesktop.Enabled ? "official.mash.paladin" : "official.mash";
                if (File.Exists(archive) && await Task.Run(() => ReadImportIdentity(archive), token) is { } identity &&
                    identity.PackageId == expected)
                {
                    var installed = await installer.InstallAsync(archive, token);
                    LogStage("pack.default", installed.Installed ? "STAGE_PACK_INSTALLED" : "PACK_INSTALL_FAILED");
                    if (installed.Installed)
                    {
                        await packages.ScanAsync(token);
                        location = await packages.ResolveStartupSelectionAsync(null, token);
                    }
                }
            }
            if (location is null || runtime.ActiveRole is not null || activatingPack) return;
            await ActivatePack(new(location.Identity.PackageId, location.AppearanceId, location.Identity.PackageVersion), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            LogStage("pack.restore", "STAGE_PACK_RESTORE_CANCELLED");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PackFailureException)
        {
            LogStage("pack.restore", "STAGE_PACK_RESTORE_FAILED");
        }
    }

    private async ValueTask<WebSurfaceCommandResult> ActivatePack(PortraitSelection selection, CancellationToken token)
    {
        if (pending is not null || run is not null || activatingPack || wardrobeSwitching || disposed) return Fail("ROLE_SWITCH_BLOCKED");
        activatingPack = true;
        LogStage("pack.activate", "STAGE_PACK_ACTIVATION_STARTED");
        try
        {
            // Stage renders from the declared pack assets. The legacy portrait backend expects
            // a manifest.json basename, while Stage packs may declare appearance.json.
            var stageRole = await Task.Run(() => pack.ReadStageRole(selection), token);
            token.ThrowIfCancellationRequested();
            if (disposed || pending is not null || run is not null) return Fail("ROLE_SWITCH_BLOCKED");
            if (stageRole is not null)
            {
                await packages.MarkLastKnownGoodAsync(selection, token);
                characterSettings.Save(characterSettings.Load() with { Selection = selection });
                runtime.SetActiveRole(stageRole);
                LogStage("pack.activate", "STAGE_PACK_ACTIVATED");
                return Ok();
            }
            var result = await activation.ActivateAsync(selection, token);
            LogStage("pack.activate", result.Succeeded ? "STAGE_PACK_ACTIVATED" : "ROLE_SWITCH_BLOCKED");
            return result.Succeeded ? Ok() : Fail("ROLE_SWITCH_BLOCKED");
        }
        finally { activatingPack = false; }
    }

    private static bool? Flag(JsonElement data, string name) => data.TryGetProperty(name, out var value) &&
        value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;
    private static bool ValidTime(string value) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
