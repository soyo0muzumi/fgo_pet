using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Windowing;
using System.IO;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private static IEnumerable<string> Commands(DeskPropKind? kind, bool isPet) => isPet
        ? ["window.regions", "character.diagnostic", "character.grab", "character.move", "character.release",
            "proactive.click", "proactive.open", "proactive.dismiss", "report.dismiss", "reminder.open", "reminder.dismiss"]
        : kind == DeskPropKind.Journal
        ? ["journal.read", "journal.seen", "journal.position", "journal.image.read", "tips.trigger", "tips.dismiss",
            "window.regions", "window.close", "window.move", "window.drop", "prop.state", "prop.stow"]
        : new[] { "stage.state", "window.regions", "window.close", "window.move", "window.drop", "tips.trigger", "tips.dismiss" }
        .Concat(kind is null ? [] : new[] { "prop.state", "prop.stow" })
        .Concat(kind switch
        {
            null => ["drawer.open", "drawer.collect", "drawer.side", "drawer.move",
                "drawer.drag.start", "drawer.drag.move", "drawer.drag.end",
                "character.action", "focus.state", "focus.command"],
            DeskPropKind.Focus => ["focus.state", "focus.command", "prop.sound"],
            DeskPropKind.Settings => ["settings.preferences", "settings.profile", "settings.link", "settings.pack.list",
                "settings.pack.import", "settings.pack.activate", "settings.profile.export", "drawer.open", "tips.reset", "prop.sound"],
            DeskPropKind.JournalArchive => ["journal.read", "journal.correct", "journal.source", "journal.discuss",
                "journal.topic.feedback", "journal.seen", "share.page", "prop.sound"],
            DeskPropKind.Todo => ["todo.list", "todo.create", "todo.update", "todo.completion", "todo.delete",
                "todo.reminder.read", "todo.reminder.set", "drawer.open", "prop.sound"],
            DeskPropKind.Letter => ["letter.draft", "letter.send", "letter.stop", "letter.tear", "letter.auto_seal",
                "letter.topic.clear", "letter.history.list", "letter.history.get", "letter.history.delete",
                "letter.history.continue", "letter.approval", "letter.answer", "sticker.read", "drawer.open",
                "letter.image.choose", "letter.image.remove", "letter.attachment.state", "letter.attachment.access", "letter.attachment.cancel", "letter.context.choose",
                "letter.context.remove", "share.page", "prop.sound"],
            _ => [],
        });

    private async ValueTask<WebSurfaceCommandResult> ExecuteAsync(DeskPropKind? kind, TransparentPropWindow window,
        WebSurfacePolicy policy, WebSurfaceMessage message, CancellationToken token)
    {
        var data = message.Payload;
        var action = message.Type;
        var id = Field(data, "id");
        switch (action)
        {
            case "prop.sound" when kind is { } soundKind:
                var clip = soundKind switch
                {
                    DeskPropKind.Focus => "brass-click.wav",
                    DeskPropKind.Todo => "pencil-stroke.wav",
                    DeskPropKind.JournalArchive or DeskPropKind.Letter or DeskPropKind.Settings => "paper-turn.wav",
                    _ => null,
                };
                if (clip is null) return Fail();
                if (window.IsVisible && drawer?.IsVisible == true)
                    PlayPropSound(clip);
                return Ok();
            case "share.page" when kind is DeskPropKind.Letter or DeskPropKind.JournalArchive:
                if (Number(data, "entries") is not { } total || total is < 0 or > 9999)
                    return Fail();
                try
                {
                    using var _ = EnterModalDialog(kind.Value);
                    return Ok(new { saved = StageShareCard.Save(window, kind == DeskPropKind.Letter, (int)total) });
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Fail("SHARE_SAVE_FAILED"); }
            case "window.regions":
                if (!data.TryGetProperty("regions", out var value) || ReadRegions(value) is not { } regions) return Fail();
                if (window == drawer)
                {
                    var targets = data.TryGetProperty("drawerRegions", out var target) ? ReadRegions(target) : [];
                    if (targets is null || targets.Length > 2 || targets.Any(rect => !regions.Contains(rect))) return Fail();
                    drawerDropRegions = targets;
                }
                if (window == petStage) petAttachmentRegions = regions;
                window.UpdateHitRegions(regions);
                return Ok();
            case "window.close" when kind is not null:
                _ = dispatcher.InvokeAsync(() => StowProp(kind.Value));
                return Ok();
            case "prop.state" when kind is { } stateKind:
                var stateName = Field(data, "state");
                if (stateName is not ("folded" or "open")) return Fail();
                if (!propStates.ContainsKey(stateKind)) return Fail();
                propStates[stateKind] = stateName;
                return Ok();
            case "prop.stow" when kind is not null:
                if (data.TryGetProperty("screenX", out _) && DoubleField(data, "screenX") is null ||
                    data.TryGetProperty("screenY", out _) && DoubleField(data, "screenY") is null) return Fail();
                _ = dispatcher.InvokeAsync(() => StowProp(kind.Value));
                return Ok();
            case "window.move" when kind is not null:
                if (DoubleField(data, "dx") is not { } dx || DoubleField(data, "dy") is not { } dy) return Fail();
                var overDrawer = await dispatcher.InvokeAsync(() => MovePropWindow(kind.Value, window, dx, dy));
                return Ok(new { overDrawer });
            case "window.drop" when kind is not null:
                var cancelled = data.TryGetProperty("cancelled", out var cancel) && cancel.ValueKind == JsonValueKind.True;
                _ = dispatcher.InvokeAsync(() => DropPropWindow(kind.Value, cancelled));
                return Ok();
            case "character.diagnostic":
                if (id is not ("STAGE_BUNDLE_RECEIVED" or "STAGE_BUNDLE_TRANSPORT_FAILED" or
                    "STAGE_CHIBI_READY" or "STAGE_CHIBI_DECODE_FAILED" or "STAGE_CHIBI_RENDER_FAILED" or "STAGE_BUNDLE_RETRY" or
                    "STAGE_CHIBI_UNKNOWN_ACTION" or "STAGE_CHIBI_ACTION_ASSET_MISSING")) return Fail();
                LogStage("renderer", id);
                return Ok();
            case "character.grab":
                if (PersonalDesktop.Enabled) GrabPet(DoubleField(data, "x"), DoubleField(data, "y"));
                else GrabPet(DoubleField(data, "targetOffsetDipX"), DoubleField(data, "targetOffsetDipY"),
                    DoubleField(data, "anchorLockMs"));
                return Ok();
            case "character.move":
                MovePet();
                return Ok();
            case "character.release":
                ReleasePet(data);
                return Ok();
            case "report.dismiss":
                shelvedReport = pending?.RequestId;
                PublishReport();
                return Ok();
            case "reminder.open":
                var openReminderId = activeReminder?.Id ?? id;
                AdvanceReminder();
                if (openReminderId is { Length: > 0 and <= 128 }) pendingTodoId = openReminderId;
                Open(DeskPropKind.Todo);
                return Ok();
            case "reminder.dismiss":
                AdvanceReminder();
                return Ok();
            case "drawer.open":
                if (!Enum.TryParse<DeskPropKind>(Field(data, "kind"), true, out var prop) || prop == DeskPropKind.JournalArchive || !Views.ContainsKey(prop)) return Fail();
                if (kind == DeskPropKind.Todo && (prop != DeskPropKind.Focus || id is not { Length: > 0 and <= 128 } ||
                    !routes.SelectFocusTodo(id))) return Fail("FOCUS_TODO_UNAVAILABLE");
                if (kind is null && Field(data, "initialState") == "folded" &&
                    open.TryGetValue(prop, out var onDesk) && onDesk.IsVisible &&
                    !closing.Contains(prop) && fetchingProp != prop)
                {
                    onDesk.Activate();
                    Host(prop)?.PostEvent(new { type = "prop.attention" });
                    return Ok();
                }
                if (prop == DeskPropKind.Journal && Field(data, "chapter") is "memo" or "topics")
                {
                    if (kind != DeskPropKind.Settings) return Fail();
                    pendingJournalChapter = Field(data, "chapter");
                    prop = DeskPropKind.JournalArchive;
                }
                if (prop == DeskPropKind.Todo) pendingTodoId = id;
                if (kind == DeskPropKind.Letter && prop == DeskPropKind.Settings)
                    showConnectionPage = true;
                Open(prop, initialState: kind is null && Field(data, "initialState") == "folded" ? "folded" : "open");
                return Ok();
            case "drawer.collect":
                _ = dispatcher.InvokeAsync(() =>
                {
                    foreach (var openKind in open.Keys.ToArray()) StowProp(openKind);
                });
                return Ok();
            case "drawer.move" when kind is null:
                if (DoubleField(data, "dy") is not { } drawerDy) return Fail();
                var persistTop = Flag(data, "persist") == true;
                _ = dispatcher.InvokeAsync(() =>
                {
                    if (drawerDy != 0) MoveDrawerVertical(drawerDy);
                    if (persistTop)
                        preferences.TryUpdate(current => current with { DrawerTopDip = drawerTopDip });
                });
                return Ok();
            case "drawer.drag.start" when kind is null:
                if (!Enum.TryParse<DeskPropKind>(Field(data, "kind"), true, out var dragKind) || dragKind == DeskPropKind.JournalArchive || !Views.ContainsKey(dragKind) ||
                    draggingProp is not null || OpenPropNames().Contains(PropName(dragKind))) return Fail();
                return StartDrawerDrag(dragKind) ? Ok() : Fail();
            case "drawer.drag.move" when kind is null:
                MoveDrawerDrag();
                return Ok();
            case "drawer.drag.end" when kind is null:
                if (!Enum.TryParse<DeskPropKind>(Field(data, "kind"), true, out var dropKind) || dropKind == DeskPropKind.JournalArchive || !Views.ContainsKey(dropKind) ||
                    draggingProp != dropKind) return Fail();
                var outside = data.TryGetProperty("outside", out var outProp) && outProp.ValueKind == JsonValueKind.True;
                EndDrawerDrag();
                if (outside && !IsOverDrawer() && GetCursorPos(out var cursor))
                    Open(dropKind, cursor.X, cursor.Y, initialState: "folded");
                return Ok();
            case "drawer.side":
                HidePropsForDockChange();
                preferences.TryUpdate(current => current with { DockSide = current.DockSide == "left" ? "right" : "left" });
                Dock();
                performance.LocalAction("run");
                actionUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(1400);
                SyncTimerCadence();
                return Ok(preferences.Current);

            case "settings.link" when kind == DeskPropKind.Settings:
                if (id is "settings" or "workbench" && bundledHermes.Managed &&
                    bridge.ConnectedAdapter?.HarnessKind is null or "hermes")
                    return await bundledHermes.OpenSettingsAsync(paths.StorageRoot, token) ? Ok() : Fail("LINK_UNAVAILABLE");
                return OpenExternal(policy, id switch
                {
                    "settings" => bridge.ConnectedAdapter?.SettingsUrl?.AbsoluteUri,
                    "workbench" => bridge.ConnectedAdapter?.WorkbenchUrl?.AbsoluteUri,
                    _ => null,
                });
            case "journal.read" when kind == DeskPropKind.JournalArchive:
                var archive = Field(data, "backend") is "hermes" or "dsh" or "legacy"
                    ? bridge.ReadJournalMirror(Field(data, "backend")!)
                    : bridge.ReadJournal();
                return Ok(archive.Where(row => Field(row, "chapter") is "memo" or "topics").ToArray());
            case "journal.correct" when id is { Length: > 0 and <= 128 }:
                var fact = Field(data, "correctedFact");
                if (!data.TryGetProperty("correctedFact", out var correction) ||
                    correction.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
                    fact is not null && (fact.Length is < 1 or > 500 || string.IsNullOrWhiteSpace(fact))) return Fail();
                try { await bridge.CorrectMemoAsync(id, fact, token); }
                catch (KeyNotFoundException) { return Fail("MEMO_NOT_FOUND"); }
                return Ok(bridge.ReadJournal().Where(row => Field(row, "chapter") is "memo" or "topics").ToArray());
            case "journal.topic.feedback" when kind == DeskPropKind.JournalArchive && id is { Length: > 0 and <= 128 } &&
                Field(data, "choice") is { } choice:
                return await bridge.RecordTopicFeedbackAsync(id, choice, token) ? Ok() : Fail("TOPIC_FEEDBACK_UNAVAILABLE");
            case "journal.source":
            case "journal.discuss":
                var topic = bridge.ReadJournal("topics").FirstOrDefault(entry => Field(entry, "id") == id);
                if (topic.ValueKind == JsonValueKind.Undefined) return Fail();
                if (action == "journal.source") return OpenExternal(policy, Field(topic, "sourceUrl") ?? Field(topic, "url") ?? NestedField(topic, "source", "url"));
                topicId = id;
                topicTitle = Field(topic, "title") ?? Field(topic, "sourceTitle") ?? NestedField(topic, "source", "title");
                Open(DeskPropKind.Letter);
                return Ok();
            case "sticker.read" when id is not null: return Ok(pack.Sticker(runtime.ActiveRole, id));
            case "character.action":
                if (id is not ("dragged" or "land" or "walk-drawer" or "run" or "catch" or "sit" or "sleep"
                    or "greet_proactive" or "head_pat" or "poke_cheek" or "peek_side" or "stretch_yawn" or "idle_tidy"))
                    return Fail();
                if (id is "dragged" or "land") performance.Physical(id);
                else performance.LocalAction(id);
                actionUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(
                    id == "dragged" ? 15000 : id == "greet_proactive" ? 3500 : id == "catch" ? 2600 : 1800);
                SyncTimerCadence();
                return Ok();
            case "proactive.click":
                CancelFetch();
                proactive.Tick();
                if (proactive.Bubble is { } waiting)
                    ReceiveBubble(waiting.ProactiveId);
                else if (HasReport)
                    Open(DeskPropKind.Letter);
                else if (!proactive.ClickCue())
                {
                    var current = performance.Snapshot.ActionId;
                    if (current == "greet_proactive")
                    {
                        performance.LocalAction("greet_ack");
                        actionUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(1200);
                    }
                    else if (current is not ("react_touch" or "react_touch_alt" or "head_pat" or "poke_cheek"
                        or "react_hand" or "react_leg" or "greet_ack"))
                    {
                        if (PersonalDesktop.Enabled && Field(data, "facing") is "left" or "right")
                            facing = Field(data, "facing")!;
                        var tapAction = Field(data, "zone") switch
                        {
                            "head" => "head_pat",
                            "cheek" => "poke_cheek",
                            "hand" => "react_hand",
                            "leg" => "react_leg",
                            _ => "react_touch",
                        };
                        performance.LocalAction(tapAction);
                        actionUntil = elapsed.Elapsed + TimeSpan.FromMilliseconds(2300);
                    }
                }
                PublishReport();
                return Ok();
            case "proactive.open":
            case "proactive.dismiss":
                proactive.Tick();
                var taken = action == "proactive.open" ? ReceiveBubble(id) : proactive.TakeBubble(id, dismissed: true) is not null;
                if (taken && action == "proactive.dismiss") performance.StopSpeech();
                PublishBubble();
                return taken ? Ok() : Fail();
            case "focus.state":
            case "focus.command":
            case "todo.list":
            case "todo.create":
            case "todo.update":
            case "todo.completion":
                var result = await routes.ExecuteAsync(new(action, data, Local, id), token);
                return new(result.Ok, result.Data, result.Error?.Code);
            case "todo.reminder.read" when kind == DeskPropKind.Todo && id is { Length: > 0 and <= 128 }:
                return Ok(new { remindAtUtc = reminders.Read(id) });
            case "todo.reminder.set" when kind == DeskPropKind.Todo && id is { Length: > 0 and <= 128 }:
                if (routes.ReminderTitle(id) is null || !data.TryGetProperty("remindAtUtc", out var remindAt)) return Fail();
                DateTimeOffset? due = null;
                if (remindAt.ValueKind != JsonValueKind.Null)
                {
                    if (remindAt.ValueKind != JsonValueKind.String || !remindAt.TryGetDateTimeOffset(out var parsed)) return Fail();
                    due = parsed.ToUniversalTime();
                }
                if (data.TryGetProperty("expectedRemindAtUtc", out var prior))
                {
                    DateTimeOffset? expectedReminder = null;
                    if (prior.ValueKind != JsonValueKind.Null)
                    {
                        if (prior.ValueKind != JsonValueKind.String || !prior.TryGetDateTimeOffset(out var priorTime)) return Fail();
                        expectedReminder = priorTime;
                    }
                    if (!reminders.SetIfUnchanged(id, expectedReminder, due, DateTimeOffset.UtcNow, out var reminderConflict))
                        return Fail(reminderConflict ? "TODO_CONFLICT" : "TODO_REMINDER_FAILED");
                    return Ok(new { remindAtUtc = due });
                }
                return reminders.Set(id, due, DateTimeOffset.UtcNow) ? Ok(new { remindAtUtc = due }) : Fail("TODO_REMINDER_FAILED");
            case "todo.delete" when id is not null && Field(data, "expectedEtag") is { Length: 64 } etag:
                try
                {
                    routes.DeleteLocalTodo(id, etag, token);
                    reminders.Set(id, null, DateTimeOffset.UtcNow);
                    return Ok();
                }
                catch (InvalidOperationException) { return Fail("TODO_CONFLICT"); }
                catch (KeyNotFoundException) { return Fail("TODO_NOT_FOUND"); }
            case "tips.trigger" when window != petStage:
                if (!StageR4Tips.IsValidId(id)) return Fail();
                var manual = Flag(data, "manual") ?? false;
                var surface = kind is { } tipKind ? PropName(tipKind) : "drawer";
                var seen = preferences.Current.SeenTips ?? [];
                var alreadySeen = seen.Contains(id, StringComparer.Ordinal);
                var suppressed = proactive.IsTipsSuppressed();
                var shown = tips.TryAcquire(surface, id, manual, alreadySeen, suppressed,
                    out var displacedSurface, out var displacedTipId, out var reason);
                if (shown && displacedSurface is not null)
                    TipSurfaceHost(displacedSurface)?.PostEvent(new { type = "tips.hide", id = displacedTipId });
                return Ok(new { shown, id, reason, seenTips = seen });
            case "tips.dismiss" when window != petStage:
                if (!StageR4Tips.IsValidId(id)) return Fail();
                var markSeen = Flag(data, "markSeen") ?? true;
                var tipSurface = kind is { } dismissKind ? PropName(dismissKind) : "drawer";
                tips.Release(tipSurface, id);
                if (markSeen)
                    preferences.TryUpdate(current => current with { SeenTips = StageR4Tips.AddSeen(current.SeenTips, id) });
                var updatedSeen = preferences.Current.SeenTips ?? [];
                if (markSeen) BroadcastTipsEvent(new { type = "tips.state", seenTips = updatedSeen });
                return Ok(new { seenTips = updatedSeen });
            case "tips.reset" when kind == DeskPropKind.Settings:
                tips.Reset();
                preferences.TryUpdate(current => current with { SeenTips = [] });
                BroadcastTipsEvent(new { type = "tips.hide" });
                BroadcastTipsEvent(new { type = "tips.state", seenTips = Array.Empty<string>() });
                return Ok(new { seenTips = Array.Empty<string>() });
        }

        var state = bridge.GetViewState();
        if (action == "stage.state") return Ok(ViewState(state, kind == DeskPropKind.Settings));
        if (kind == DeskPropKind.Settings) return await SettingsCommand(window, state, action, data, token);
        return kind == DeskPropKind.Letter ? await LetterCommand(window, state, action, data, id, token) : Fail();
    }

    private bool ReceiveBubble(string? id)
    {
        if (proactive.TakeBubble(id, dismissed: false) is not { } bubble) return false;
        topicId = bubble.TopicRefId;
        topicTitle = null;
        proactiveLetter = bubble.Text;
        Open(DeskPropKind.Letter);
        PublishBubble();
        return true;
    }

    private string? proactiveLetter;

    private object ViewState(CompanionStageViewState state, bool settings)
    {
        var adapter = bridge.ConnectedAdapter;
        var roleData = pack.Read(runtime.ActiveRole);
        return new
        {
            state.RoleId, state.MainChannelId, state.ActiveLetterId, state.CanSendLetter, state.CanEditHistory,
            state.CanPlaySpeech, state.Profile, Preferences = preferences.Current, TopicRefId = topicId, TopicTitle = topicTitle, proactiveLetter,
            Draft = bridge.GetDraft(state.RoleId, state.ActiveLetterId), ActiveRunId = run,
            CanAttachLetterImage = CanAttachLetterImage(state),
            Speech = new { speech.Load().Connection.DoNotDisturb, speech.Load().Connection.Volume },
            EndpointReady = File.Exists(Path.Combine(StageApplicationRuntime.ResolveStageRoot(paths), "runtime", "stage-endpoint.json")),
            PackageVersion = runtime.ActiveRole?.PackageVersion,
            MirrorBackends = bridge.ReadableMirrorBackends(),
            PersonalDesktopEnabled = PersonalDesktop.Enabled,
            RoutineUsage = settings && PersonalDesktop.Enabled
                ? PersonalRoutineUsage.Read(StageApplicationRuntime.ResolveStageRoot(paths), state.RoleId,
                    DateOnly.FromDateTime(DateTime.Now)) : null,
            BundledHermesAvailable = bundledHermes.Managed,
            AppearanceId = runtime.ActiveRole?.AppearanceId,
            RoleName = roleData.Name ?? (state.RoleId == "official.mash" ? "玛修" : state.RoleId),
            Actions = roleData.Stage?.Actions, Emotions = roleData.Stage?.Emotions,
            Stickers = roleData.Stage?.Stickers.Select(sticker => new { sticker.Id, sticker.Label, sticker.Intent }),
            Adapter = adapter is null ? null : new
            {
                adapter.AdapterName, adapter.HarnessKind, adapter.AdapterVersion,
                Tier = adapter.Tier.ToString(), adapter.Capabilities,
                HasSettings = adapter.SettingsUrl is not null, HasWorkbench = adapter.WorkbenchUrl is not null,
                SelectedProtocolVersion = "1.0",
            },
        };
    }

    private static WebSurfaceCommandResult OpenExternal(WebSurfacePolicy policy, string? url)
    {
        if (!policy.TryGetExternalLink(url, true, out var uri)) return Fail("LINK_UNAVAILABLE");
        try { Process.Start(new ProcessStartInfo(uri!.AbsoluteUri) { UseShellExecute = true }); return Ok(); }
        catch (System.ComponentModel.Win32Exception) { return Fail("LINK_UNAVAILABLE"); }
    }

    private static string? Field(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;
    private static Rect[]? ReadRegions(JsonElement value)
    {
        var rectangles = value.Deserialize<double[][]>(Json) ?? [];
        if (rectangles.Length > 128 || rectangles.Any(rect => rect is not { Length: 4 } ||
            rect.Any(n => !double.IsFinite(n) || Math.Abs(n) > 8192) || rect[2] <= 0 || rect[3] <= 0)) return null;
        return rectangles.Select(r => new Rect(r[0], r[1], r[2], r[3])).ToArray();
    }
    private static string? NestedField(JsonElement value, string outer, string inner) => value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty(outer, out var nested) ? Field(nested, inner) : null;
    private static long? Number(JsonElement value, string name) => value.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var number) ? number : null;
    private static double? DoubleField(JsonElement value, string name) => value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Number &&
        field.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;
    private static WebSurfaceCommandResult Ok(object? data = null) => new(true, data);
    private static WebSurfaceCommandResult Fail(string code = "INVALID_REQUEST") => new(false, ErrorCode: code);
}
