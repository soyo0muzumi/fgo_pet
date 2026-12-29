using System.IO;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FgoPet.App.Runtime;
using FgoPet.App.Windowing;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private PortraitSelection? queuedWardrobe;
    private bool wardrobeSwitching;
    private WardrobeVisual? wardrobeVisual;
    private ContextMenu? wardrobeMenu;
    private sealed record WardrobeVisual(ActiveRoleState Previous, ActiveRoleState Target, string Token, TaskCompletionSource<bool> Ready);
    private ActiveRoleState? ConfirmedRole => wardrobeVisual?.Previous ?? runtime.ActiveRole;

    private bool WardrobeBusy => disposed || activatingPack || pending is not null || run is not null ||
        petDragging || petGrab is not null || authoredPetLanding || handoffActive || fetchAction is not null ||
        actionUntil != TimeSpan.Zero || elapsed.Elapsed < attachmentCatchUntil ||
        routes.FocusInProgress || voice.Reading || voice.Playing || Rest.Goal != RestGoal.Stand ||
        petStage?.IsVisible != true || rendererPaused || proactive.Bubble is not null || activeReminder is not null;

    private WebSurfaceCommandResult QueueWardrobe(PortraitSelection selection)
    {
        if (wardrobeSwitching || queuedWardrobe is not null || activatingPack || !StageWardrobe.IsWardrobeChange(runtime.ActiveRole, selection))
            return Fail("ROLE_SWITCH_BLOCKED");
        queuedWardrobe = selection;
        LogStage("wardrobe.queue", "STAGE_WARDROBE_QUEUED");
        Host(DeskPropKind.Settings)?.PostEvent(new { type = "stage.changed" });
        return Ok(new { queued = true });
    }

    private void TickWardrobe()
    {
        if (wardrobeSwitching || WardrobeBusy || queuedWardrobe is not { } next) return;
        queuedWardrobe = null;
        if (!StageWardrobe.IsWardrobeChange(runtime.ActiveRole, next))
        {
            Host(DeskPropKind.Settings)?.PostEvent(new { type = "stage.changed" });
            return;
        }
        if (wardrobeMenu is not null) wardrobeMenu.IsOpen = false;
        wardrobeSwitching = true;
        LogStage("wardrobe.preload", "STAGE_WARDROBE_STARTED");
        _ = ApplyWardrobeAsync(next);
    }

    private async Task ApplyWardrobeAsync(PortraitSelection next)
    {
        var old = runtime.ActiveRole;
        var token = shutdown.Token;
        ActiveRoleState? candidate = null;
        bool saved = false;
        try
        {
            if (old is null || !StageWardrobe.IsWardrobeChange(old, next)) return;
            candidate = await Task.Run(() => pack.ReadStageRole(next, verifyStageAssets: true), token);
            if (candidate is null || candidate.ServantId != old.ServantId || candidate.PackageId != old.PackageId)
                throw new InvalidDataException("Wardrobe preflight failed.");
            if (runtime.ActiveRole != old) return;
            if (WardrobeBusy) { queuedWardrobe ??= next; return; }
            var visual = new WardrobeVisual(old, candidate, Guid.NewGuid().ToString("N"),
                new(TaskCreationOptions.RunContinuationsAsynchronously));
            wardrobeVisual = visual;
            runtime.SetActiveRole(candidate);
            var ready = await visual.Ready.Task.WaitAsync(TimeSpan.FromSeconds(35), token);
            if (!ready || runtime.ActiveRole != candidate) throw new InvalidDataException("Wardrobe renderer failed.");
            // A body that draws successfully is not yet a usable wardrobe. The new
            // appearance must also prewarm its own file-handoff textures and publish
            // a valid native hit region (unless Reduce Motion disables handoff).
            if (!preferences.Current.ReduceMotion && HandoffKey is null)
                throw new InvalidDataException("Wardrobe handoff unavailable.");
            var handoffDeadline = elapsed.Elapsed + TimeSpan.FromSeconds(35);
            while (HandoffKey is not null && !HandoffReady)
            {
                if (elapsed.Elapsed >= handoffDeadline || runtime.ActiveRole != candidate)
                    throw new InvalidDataException("Wardrobe handoff failed to prewarm.");
                await Task.Delay(50, token);
            }
            await packages.MarkLastKnownGoodAsync(next, token);
            characterSettings.Save(characterSettings.Load() with { Selection = next });
            saved = true;
            PetHost?.PostEvent(new { type = "wardrobe.committed", id = visual.Token });
            LogStage("wardrobe", "STAGE_WARDROBE_COMMITTED");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or
            TimeoutException or OperationCanceledException or PackFailureException)
        {
            if (!saved && old is not null && candidate is not null && runtime.ActiveRole == candidate)
            {
                runtime.SetActiveRole(old);
                if (!disposed)
                {
                    var prior = new PortraitSelection(old.PackageId, old.AppearanceId, old.PackageVersion);
                    try
                    {
                        await packages.MarkLastKnownGoodAsync(prior, CancellationToken.None);
                        characterSettings.Save(characterSettings.Load() with { Selection = prior });
                    }
                    catch (Exception restore) when (restore is IOException or UnauthorizedAccessException or PackFailureException)
                    { LogStage("wardrobe", "STAGE_WARDROBE_SAVE_ROLLBACK_FAILED"); }
                }
            }
            LogStage("wardrobe", "STAGE_WARDROBE_RETAINED");
            Host(DeskPropKind.Settings)?.PostEvent(new { type = "wardrobe.failed" });
        }
        finally
        {
            wardrobeVisual = null;
            wardrobeSwitching = false;
            Host(DeskPropKind.Settings)?.PostEvent(new { type = "stage.changed" });
        }
    }

    private bool WardrobeDrawn(string? id, bool ready)
    {
        if (wardrobeVisual is not { } visual || visual.Token != id || runtime.ActiveRole != visual.Target) return false;
        return visual.Ready.TrySetResult(ready);
    }

    private async ValueTask<WebSurfaceCommandResult> ShowWardrobeMenu(CancellationToken token)
    {
        if (runtime.ActiveRole is not { } current ||
            petStage?.IsVisible != true || petDragging || wardrobeSwitching) return Fail();
        var catalog = await packages.ListServantsAsync(token);
        if (runtime.ActiveRole != current || petStage?.IsVisible != true || wardrobeSwitching) return Fail();
        var entry = catalog.FirstOrDefault(p => p.PackageId == current.PackageId && p.ServantId == current.ServantId);
        if (entry is null) return Fail();
        var options = StageWardrobe.Installed(entry);
        if (options.Length < 2) return Ok();
        if (wardrobeMenu is not null) wardrobeMenu.IsOpen = false;
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint, PlacementTarget = petStage, StaysOpen = false };
        wardrobeMenu = menu;
        menu.Closed += (_, _) => { if (wardrobeMenu == menu) wardrobeMenu = null; };
        menu.Items.Add(new MenuItem { Header = "切换衣装", IsEnabled = false });
        menu.Items.Add(new Separator());
        foreach (var a in options)
        {
            var item = new MenuItem
            {
                Header = a.Name,
                IsCheckable = true,
                IsChecked = current.AppearanceId == a.Id && current.PackageVersion == a.Version,
                IsEnabled = current.AppearanceId != a.Id && queuedWardrobe is null,
            };
            var selection = new PortraitSelection(entry.PackageId, a.Id, a.Version);
            item.Click += (_, _) => QueueWardrobe(selection);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
        return Ok();
    }
}
