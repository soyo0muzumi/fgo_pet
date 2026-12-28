using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Dialogue;
using FgoPet.App.Runtime;
using FgoPet.App.Windowing;
using FgoPet.Dialogue.Contracts;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;
using FgoPet.StageRpc;

namespace FgoPet.App.Stage;

internal sealed partial class StageR4Desktop
{
    private (ActiveRoleState? Role, StageAdapterConnection? Adapter, TimeSpan At) observationSample;
    private PersonalInvitationSelection? invitationSelection;
    private PersonalDialogueOffer? dialogueOffer;

    private bool SendLetter(object payload, string roleId, string letterId, StageAdapterConnection? adapter,
        bool ordinaryText = false)
    {
        if (adapter is null) return false;
        PersonalDialogueOffer? offer = null;
        var sample = observationSample;
        var age = elapsed.Elapsed - sample.At;
        if (PersonalDesktop.Enabled && hasThinkingClip is { } thinking && !rendererPaused && petStage?.IsVisible == true &&
            PetHost?.State == WebSurfaceState.Ready && lastFrame.Action is not null &&
            sample.Role is { } role && role == runtime.ActiveRole &&
            PersonalStageObservation.CanSend(adapter, sample.Adapter, roleId, role.PackageId, age))
        {
            var actions = pack.LoadedActions(role, thinking);
            var observation = PersonalStageObservation.Describe(roleId,
                DateTimeOffset.UtcNow.Subtract(age).ToUnixTimeMilliseconds(),
                lastRest == RestGoal.Stand ? lastFrame.Action : "resting", lastFrame.Emotion,
                proactive.Bubble is not null, pending is not null, routes.FocusInProgress,
                proactive.QuietForMotion, preferences.Current.ReduceMotion, handoffActive, actions.Declared, actions.Clips)
                with
                {
                    InvitationSelected = invitationSelection?.Matches(roleId, letterId, adapter, elapsed.Elapsed) == true,
                    LastExpression = expressionNote?.For(role, adapter, letterId, elapsed.Elapsed)
                };
            var message = JsonSerializer.SerializeToNode(payload, Json)!.AsObject();
            var state = JsonSerializer.SerializeToNode(observation, Json)!.AsObject();
            if (ordinaryText && ContactSounds && VoiceAllowed && !speech.Load().Connection.DoNotDisturb &&
                observation is { Availability: "idle", InvitationSelected: false } &&
                voice.ReplyVoices() is { Length: > 0 } choices)
            {
                state["dialogueVoices"] = JsonSerializer.SerializeToNode(choices, Json);
                offer = new(new(role, adapter), letterId, choices, voice.Generation);
            }
            message["stageObservation"] = state;
            payload = message;
        }
        if (!bridge.TrySendLetter(payload, adapter)) return false;
        StopDialogue();
        dialogueOffer = offer;
        expressionNote = null;
        return true;
    }

    internal static bool ValidAttachmentOffset(string text, int offset) =>
        offset >= 0 && offset <= text.Length && (offset == text.Length || !char.IsLowSurrogate(text[offset]));

    private StagePendingInteraction? pending;
    private NativeApprovalDialog? approval;
    private string? run;
    private PersonalActivityOwner turnOwner;
    private bool ActivePersonalTurn => run is not null && turnOwner.Matches(runtime.ActiveRole, bridge.ConnectedAdapter);
    private FileDeliveryDraft? fileDeliveryDraft;

    private sealed record FileDeliveryDraft(string RoleId, string LetterId, StageAdapterConnection Adapter,
        string Text, LetterImage? Image, LetterContext[] Contexts)
    {
        public string? RunId { get; set; }
    }

    private async ValueTask<WebSurfaceCommandResult> LetterCommand(Window window, CompanionStageViewState state,
        string action, JsonElement data, string? id, CancellationToken token)
    {
        var letter = state.ActiveLetterId;
        switch (action)
        {
            case "letter.attachment.cancel":
                if (!Guid.TryParseExact(Field(data, "view"), "D", out var view)) return Fail();
                CancelAttachmentPreviews(view);
                return Ok();
            case "letter.attachment.access":
                return await AccessAttachmentAsync(window, state, data, token);
            case "letter.attachment.state" when Field(data, "letterId") == letter:
                return Ok(LetterAttachments(state));
            case "letter.image.choose" when Field(data, "letterId") == letter:
                return await ChooseLetterImageAsync(window, state, token);
            case "letter.image.remove" when Field(data, "letterId") == letter:
                ClearLetterImage();
                return Ok();
            case "letter.context.choose" when Field(data, "letterId") == letter &&
                Field(data, "kind") is "window" or "file":
                return await ChooseLetterContextAsync(window, state, Field(data, "kind")!, token);
            case "letter.context.remove" when Field(data, "letterId") == letter &&
                Field(data, "kind") is "window" or "file":
                letterImageRevision++;
                var removeKind = Field(data, "kind");
                var remove = Field(data, "contextId") ?? letterContexts.Values.FirstOrDefault(x => x.Kind == removeKind)?.Id;
                if (remove is null || !letterContexts.TryGetValue(removeKind == "window" ? "window" : remove, out var target) ||
                    target.Id != remove || target.Kind != removeKind || !target.Matches(state, bridge.ConnectedAdapter))
                    return Fail("LETTER_IMAGE_STALE");
                letterContexts.Remove(removeKind == "window" ? "window" : remove);
                return Ok(LetterAttachments(state));
            case "letter.draft":
                if (Field(data, "text") is not { Length: <= 16000 } draft || Field(data, "letterId") != letter) return Fail();
                bridge.SaveDraft(state.RoleId, letter, draft);
                return Ok();
            case "letter.auto_seal":
                var sealedNow = await TryAutoSealIfNeededAsync(state, token);
                return Ok(new { autoSealed = sealedNow, activeLetterId = bridge.GetViewState().ActiveLetterId });
            case "letter.send":
                if (Field(data, "text") is not { Length: <= 16000 } text ||
                    Field(data, "letterId") != letter || !state.CanSendLetter) return Fail("LETTER_UNAVAILABLE");
                var selected = Field(data, "attachmentId");
                var attached = selected is null ? null : letterImage;
                var adapter = bridge.ConnectedAdapter;
                if (fileDeliveryDraft is { } queued && queued.RoleId == state.RoleId &&
                    queued.LetterId == letter && ReferenceEquals(queued.Adapter, adapter)) return Fail("LETTER_UNAVAILABLE");
                var contexts = new List<LetterContext>();
                if (data.TryGetProperty("contextIds", out var contextIds))
                {
                    if (contextIds.ValueKind != JsonValueKind.Array || contextIds.GetArrayLength() > (adapter?.Capabilities.OrderedAttachments == true ? 8 : 2)) return Fail();
                    foreach (var value in contextIds.EnumerateArray())
                    {
                        if (value.ValueKind != JsonValueKind.String ||
                            letterContexts.Values.FirstOrDefault(context => context.Id == value.GetString()) is not { } context ||
                            !context.Matches(state, adapter) || contexts.Contains(context))
                            return Fail("LETTER_IMAGE_STALE");
                        contexts.Add(context);
                    }
                }
                var ordered = adapter?.Capabilities.OrderedAttachments == true;
                var acceptDeliveries = ordered && adapter?.Capabilities.ManagedAttachments == true;
                if (contexts.Count + (attached is null ? 0 : 1) > 8) return Fail("LETTER_ATTACHMENT_LIMIT");
                if (string.IsNullOrWhiteSpace(text) && (!ordered || (attached is null && !contexts.Any(x => x.Kind == "file"))))
                    return Fail("LETTER_UNAVAILABLE");
                var positions = new Dictionary<string, (int Offset, int Index)>();
                if (ordered && data.TryGetProperty("positions", out var positionsJson))
                {
                    if (positionsJson.ValueKind != JsonValueKind.Array || positionsJson.GetArrayLength() > 8) return Fail();
                    foreach (var point in positionsJson.EnumerateArray())
                    {
                        if (point.ValueKind != JsonValueKind.Object || Field(point, "id") is not { } key ||
                            Number(point, "offset") is not long offset || offset is < 0 or > 16000 ||
                            !ValidAttachmentOffset(text, (int)offset) ||
                            !positions.TryAdd(key, ((int)offset, positions.Count))) return Fail();
                    }
                    if (positions.Count != contexts.Count + (attached is null ? 0 : 1) ||
                        contexts.Any(x => !positions.ContainsKey(x.Id)) ||
                        (attached is not null && !positions.ContainsKey(attached.Id))) return Fail();
                }
                var followupId = Field(data, "followupId");
                var followupTurn = Field(data, "followupTurn");
                if ((followupId is not null || followupTurn is not null) &&
                    (adapter?.Capabilities.ManagedAttachments != true || followupId is not { Length: > 0 and <= 64 } ||
                    followupTurn is not { Length: > 0 and <= 128 } || contexts.Count != 0 || selected is not null))
                    return Fail("LETTER_IMAGE_STALE");
                var autoSealedOnSend = false;
                if (followupId is null && selected is null && contexts.Count == 0 && await TryAutoSealIfNeededAsync(state, token))
                {
                    autoSealedOnSend = true;
                    state = bridge.GetViewState();
                    letter = state.ActiveLetterId;
                    if (!state.CanSendLetter) return Fail("LETTER_UNAVAILABLE");
                }
                if ((selected is not null || contexts.Count != 0) &&
                    (!CanAttachLetterImage(state) || adapter is null || run is not null || choosingLetterImage))
                    return Fail("LETTER_IMAGE_STALE");
                if (selected is not null && (attached is null || selected != attached.Id ||
                    !attached.Matches(state, adapter)))
                    return Fail("LETTER_IMAGE_STALE");
                if ((attached is not null || contexts.Any(context => context.Bytes is not null)) &&
                    sentLetterAttachments.Any(item => item.LetterId == letter && item.RoleId == state.RoleId))
                    return Fail("LETTER_IMAGE_STALE");
                var clientMessageId = $"msg_{Guid.NewGuid():N}";
                var parts = new List<(string Id, object Value)>();
                void AddPart(string key, object value)
                {
                    if (ordered)
                    {
                        var fields = System.Text.Json.JsonSerializer.SerializeToNode(value, Json)!.AsObject();
                        fields["id"] = key;
                        fields["offset"] = positions.TryGetValue(key, out var pos) ? pos.Offset : text.Length;
                        value = fields;
                    }
                    parts.Add((key, value));
                }
                var staged = new List<string>();
                try
                {
                    if (attached is not null)
                    {
                        var name = "letter-image-" + attached.Id + (attached.Mime == "image/png" ? ".png" : ".jpg");
                        var file = StageLetterAttachment(name, attached.Bytes);
                        staged.Add(file);
                        AddPart(attached.Id, new { kind = "image", mime = attached.Mime, localPath = file });
                    }
                    foreach (var context in contexts)
                    {
                        if (context.Bytes is { } bytes)
                        {
                            var file = StageLetterAttachment($"letter-file-{context.Id}.{context.FileType}", bytes);
                            staged.Add(file);
                            AddPart(context.Id, context.Mime == "text/plain"
                                ? new { kind = "file", mime = context.Mime, localPath = file, title = context.Title, fileType = context.FileType }
                                : new { kind = "file", mime = context.Mime, localPath = file, title = context.Title });
                        }
                        else AddPart(context.Id, ordered && context.Kind == "file"
                            ? new { kind = context.Kind, mime = "text/plain", textExcerpt = context.Text, title = context.Title }
                            : new { kind = context.Kind, mime = "text/plain", textExcerpt = context.Text });
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    foreach (var file in staged) DeleteStagedLetterAttachment(file);
                    return Fail("LETTER_ATTACHMENT_STAGING_FAILED");
                }
                var attachments = parts.OrderBy(part => positions.GetValueOrDefault(part.Id))
                    .Select(part => part.Value).ToList();
                if (attachments.Count > 0)
                {
                    if (!SendLetter(new
                        {
                            state.RoleId, state.MainChannelId, letterId = letter, clientMessageId, modality = "text", text,
                            topicRefId = topicId, attachments, acceptDeliveries,
                        }, state.RoleId, letter, adapter))
                    {
                        foreach (var file in staged) DeleteStagedLetterAttachment(file);
                        return Fail("STAGE_OFFLINE");
                    }
                    foreach (var file in staged)
                        sentLetterAttachments.Add(new(state.RoleId, letter, adapter!, file, DateTimeOffset.UtcNow.AddMinutes(20)));
                    if (staged.Count > 0 || ordered && contexts.Any(x => x.Kind == "file"))
                        fileDeliveryDraft = new(state.RoleId, letter, adapter!, text, attached, contexts.ToArray());
                    if (attached is not null) ClearLetterImage();
                    foreach (var context in contexts) letterContexts.Remove(context.Kind == "window" ? "window" : context.Id);
                    LogStage("letter.attachment.dispatch", "LETTER_ATTACHMENT_SENT");
                }
                else if (followupId is not null)
                {
                    if (!SendLetter(new
                    {
                        state.RoleId, state.MainChannelId, letterId = letter, clientMessageId,
                        modality = "text", text, topicRefId = topicId, followupTurn, followupId, acceptDeliveries,
                    }, state.RoleId, letter, adapter)) return Fail("STAGE_OFFLINE");
                }
                else if (!SendLetter(new
                    {
                        state.RoleId, state.MainChannelId, letterId = letter, clientMessageId,
                        modality = "text", text, topicRefId = topicId, acceptDeliveries,
                    }, state.RoleId, letter, adapter, ordinaryText: topicId is null && acceptDeliveries)) return Fail("STAGE_OFFLINE");
                performance.StopSpeech(FgoPet.Core.Speech.StageSpeechInterruption.NewTurn);
                bridge.SaveDraft(state.RoleId, letter, "");
                topicId = topicTitle = proactiveLetter = null;
                invitationSelection = null;
                return autoSealedOnSend ? Ok(new { letterId = letter, autoSealed = true }) : Ok();
            case "letter.topic.clear":
                topicId = topicTitle = null;
                invitationSelection = null;
                return Ok();
            case "letter.stop":
                InvalidateExpression("cancelled");
                performance.StopSpeech();
                return bridge.TryStopLetter(new { state.RoleId, state.MainChannelId, letterId = letter, runId = run })
                    ? Ok() : Fail("STAGE_OFFLINE");
            case "letter.approval":
            case "letter.answer":
                return HandleInteraction(window, action, state, data);
            case "letter.history.list" or "letter.history.get" when Field(data, "backend") is { } backend:
                var mirror = bridge.ReadLetterMirror(backend, action, JsonSerializer.SerializeToElement(new
                {
                    letterId = id, query = Field(data, "query"), cursor = Field(data, "cursor"), limit = 50,
                }, Json));
                return new(mirror.Ok, mirror.Data, mirror.ErrorCode);
            case "letter.tear":
            case "letter.history.list":
            case "letter.history.get":
            case "letter.history.delete":
            case "letter.history.continue":
                var result = await bridge.RequestLetterAsync(action, JsonSerializer.SerializeToElement(new
                {
                    state.RoleId, state.MainChannelId, letterId = action == "letter.tear" ? letter : id,
                    query = Field(data, "query"), cursor = Field(data, "cursor"), limit = 50,
                    expectedRevision = Number(data, "expectedRevision"), reason = action == "letter.tear" ? "user_tear" : null,
                    mode = action == "letter.history.continue" ? "branch_new" : null,
                }, Json), token);
                if (result.Ok && action is "letter.tear" or "letter.history.continue" or "letter.history.delete" &&
                    bridge.GetViewState().ActiveLetterId != letter)
                {
                    InvalidateExpression("stale_turn");
                    invitationSelection = null;
                    ClearLetterAttachments();
                }
                return new(result.Ok, result.Data, result.ErrorCode);
            default: return Fail();
        }
    }

    private WebSurfaceCommandResult HandleInteraction(Window owner, string action, CompanionStageViewState state, JsonElement data)
    {
        if (pending is not { } request || request.RoleId != state.RoleId || request.LetterId != state.ActiveLetterId ||
            request.RequestId != Field(data, "id") || request.Revision != Number(data, "revision")) return Fail("STALE_REQUEST");
        if (action == "letter.approval")
        {
            if (request.Expires <= DateTimeOffset.UtcNow) return Fail("STALE_REQUEST");
            if (Field(data, "decision") is "allow_once" or "deny" or "cancel")
            {
                var directDecision = Field(data, "decision")!;
                pending = null;
                approval?.Close();
                return Decide(state, request, directDecision) ? Ok() : Fail("STAGE_OFFLINE");
            }
            if (request.Approval is { } frozen && approval is null)
            {
                var dialog = new NativeApprovalDialog(frozen) { Owner = owner };
                approval = dialog;
                try { dialog.ShowDialog(); }
                finally { approval = null; }
                if (pending != request) return Fail("STALE_REQUEST");
                pending = null;
                var decision = dialog.Decision switch
                {
                    ChatApprovalDecision.Allow => "allow_once", ChatApprovalDecision.Deny => "deny", _ => "cancel",
                };
                return Decide(state, request, decision) ? Ok() : Fail("STAGE_OFFLINE");
            }
        }
        if (action == "letter.answer" && request.Questions is { } && request.Expires > DateTimeOffset.UtcNow &&
            data.TryGetProperty("answers", out var answers) && answers.ValueKind == JsonValueKind.Array &&
            answers.GetArrayLength() is > 0 and <= 20 && bridge.TryPublishInteraction("interaction.answer_ask", new
            {
                state.RoleId, state.MainChannelId, request.LetterId, request.RunId, request.RequestId, request.Revision, answers,
            }))
        {
            pending = null;
            return Ok();
        }
        return Fail();
    }

    private bool Decide(CompanionStageViewState state, StagePendingInteraction request, string decision) =>
        bridge.TryPublishInteraction("interaction.decide_approval", new
        {
            request.RoleId, state.MainChannelId, request.LetterId, request.RunId, request.RequestId, request.Revision, decision,
        });

    private void OnTurn(string type, JsonElement data) => dispatcher.InvokeAsync(() =>
    {
        if (disposed) return;
        var eventRun = Field(data, "runId");
        var eventRole = Field(data, "roleId");
        var eventLetter = Field(data, "letterId");
        if (type == "turn.started")
        {
            if (fileDeliveryDraft is { } queued && queued.RoleId == eventRole && queued.LetterId == eventLetter)
                queued.RunId ??= eventRun;
            foreach (var item in sentLetterAttachments.Where(item => item.RoleId == eventRole && item.LetterId == eventLetter))
                item.RunId ??= eventRun;
        }
        else if (type is "turn.completed" or "turn.failed" && eventRun is not null)
            ReleaseSentLetterAttachments(item => item.RunId == eventRun && item.RoleId == eventRole && item.LetterId == eventLetter);
        var state = bridge.GetViewState();
        var retryReady = false;
        if (type is ("turn.completed" or "turn.failed") && eventRun is not null &&
            fileDeliveryDraft is { } saved && saved.RunId == eventRun && saved.RoleId == eventRole &&
            saved.LetterId == eventLetter)
        {
            fileDeliveryDraft = null;
            if (type == "turn.failed" && data.TryGetProperty("retryable", out var canRetry) &&
                canRetry.ValueKind == JsonValueKind.True && state.RoleId == saved.RoleId &&
                state.ActiveLetterId == saved.LetterId && ReferenceEquals(bridge.ConnectedAdapter, saved.Adapter))
            {
                // Do not overwrite a newer user attachment or draft.
                if (letterImage is null && letterContexts.Count == 0 &&
                    string.IsNullOrWhiteSpace(bridge.GetDraft(saved.RoleId, saved.LetterId)))
                {
                    letterImageRevision++;
                    letterImage = saved.Image;
                    foreach (var context in saved.Contexts) AddLetterContext(context);
                    bridge.SaveDraft(saved.RoleId, saved.LetterId, saved.Text);
                    retryReady = true;
                }
            }
        }
        if (Field(data, "roleId") != state.RoleId || Field(data, "letterId") != state.ActiveLetterId) return;
        if (type == "turn.started")
        {
            run = Field(data, "runId");
            if (PersonalDesktop.Enabled)
            {
                dialogueOffer?.Bind(run);
                if (!performance.Expressions.WasAdmitted(run)) performance.Expressions.Stop("stale_turn");
                expressionNote = null;
            }
            companionship.BeginTurn(elapsed.Elapsed);
            if (PersonalDesktop.Enabled) turnOwner = new(runtime.ActiveRole, bridge.ConnectedAdapter);
            SyncTimerCadence();
        }
        if (type is "turn.approval" or "turn.ask")
        {
            if (Field(data, "runId") is not { } runId || Field(data, "requestId") is not { } id ||
                Number(data, "revision") is not { } revision || !DateTimeOffset.TryParse(Field(data, "expiresAtUtc"), out var expires))
                return;
            var title = Field(data, "title");
            ChatWebApproval? frozen = null;
            JsonElement? questions = null;
            if (type == "turn.approval")
            {
                if (!data.TryGetProperty("frozenCommandOrArgs", out var details)) return;
                frozen = new ChatWebApproval(runId, id, revision, expires, title ?? "", details.ValueKind == JsonValueKind.String
                    ? details.GetString()! : details.GetRawText(), false, "")
                    { ActionTitle = title, PlainTextSummary = Field(data, "description") };
            }
            else if (data.TryGetProperty("questions", out var items) && items.ValueKind == JsonValueKind.Array &&
                items.GetArrayLength() is > 0 and <= 20) questions = items;
            else return;
            if (pending is { } existing && existing.RequestId == id && existing.Revision >= revision) return;
            approval?.Close();
            shelvedReport = null;
            pending = new(state.RoleId, state.ActiveLetterId, runId, id, revision, expires, title, frozen, questions);
            PublishPending();
            return;
        }
        if (type is "turn.completed" or "turn.failed")
        {
            if (eventRun is not null && run == eventRun)
            {
                dialogueOffer = null;
                if (type == "turn.failed") InvalidateExpression("stale_turn");
                if (PersonalDesktop.Enabled && ActivePersonalTurn && type == "turn.completed" && !rendererPaused &&
                    !string.IsNullOrWhiteSpace(Field(data, "finalText")))
                    companionship.Completed(elapsed.Elapsed, pack.HasDailyMotions(runtime.ActiveRole),
                        performance.Expressions.WasAdmitted(eventRun));
                run = null;
            }
            if (pending?.RunId == Field(data, "runId"))
            {
                pending = null;
                approval?.Close();
            }
        }
        if (type == "turn.delta" && Field(data, "channel") != "text") return;
        if (retryReady)
        {
            var retryEvent = System.Text.Json.Nodes.JsonNode.Parse(data.GetRawText())!.AsObject();
            retryEvent["retryReady"] = true;
            Host(DeskPropKind.Letter)?.PostEvent(new { type, data = retryEvent });
        }
        else Host(DeskPropKind.Letter)?.PostEvent(new { type, data });
    });

    private async Task<bool> TryAutoSealIfNeededAsync(CompanionStageViewState state, CancellationToken token)
    {
        if (!state.CanEditHistory || run is not null || pending is not null || choosingLetterImage) return false;
        var backend = bridge.ConnectedAdapter?.HarnessKind is "hermes" or "dsh" ? bridge.ConnectedAdapter.HarnessKind : "legacy";
        var mirror = bridge.ReadLetterMirror(backend, "letter.history.get",
            JsonSerializer.SerializeToElement(new { letterId = state.ActiveLetterId }, Json));
        if (!mirror.Ok || mirror.Data is not JsonElement { ValueKind: JsonValueKind.Object } record ||
            !record.TryGetProperty("turnCount", out var countProp) || countProp.ValueKind != JsonValueKind.Number ||
            !countProp.TryGetInt32(out var turnCount) || turnCount <= 0 ||
            Field(record, "updatedAtUtc") is not { } updatedRaw ||
            !DateTimeOffset.TryParse(updatedRaw, out var updatedAtUtc))
            return false;
        var nowUtc = DateTimeOffset.UtcNow;
        var dayRollover = updatedAtUtc.ToLocalTime().Date != DateTimeOffset.Now.Date;
        var idleTimeout = (nowUtc - updatedAtUtc) >= TimeSpan.FromHours(4);
        if (!dayRollover && !idleTimeout) return false;
        var tearResult = await bridge.RequestLetterAsync("letter.tear", JsonSerializer.SerializeToElement(new
        {
            state.RoleId, state.MainChannelId, letterId = state.ActiveLetterId,
            reason = dayRollover ? "day_rollover" : "idle_timeout",
        }, Json), token);
        var changed = tearResult.Ok && bridge.GetViewState().ActiveLetterId != state.ActiveLetterId;
        if (changed)
        {
            InvalidateExpression("stale_turn");
            ClearLetterAttachments();
        }
        return changed;
    }

    private void PublishPending()
    {
        if (pending is { } request)
            Host(DeskPropKind.Letter)?.PostEvent(new
            {
                type = request.Approval is null ? "turn.ask" : "turn.approval",
                data = new
                {
                    request.RoleId, request.LetterId, request.RunId, request.RequestId, request.Revision,
                    expiresAtUtc = request.Expires, request.Title,
                    description = request.Approval?.PlainTextSummary,
                    frozenCommandOrArgs = request.Approval?.PlainTextDetails,
                    request.Questions,
                },
            });
    }

    private void TickInteraction()
    {
        var show = open.GetValueOrDefault(DeskPropKind.Letter)?.IsVisible == true;
        performance.SetHoldingLetter(PersonalDesktop.Enabled ? HasPendingReport : pending is not null && !show);
        if (sentLetterAttachments.Count > 0)
        {
            var current = bridge.GetViewState();
            var now = DateTimeOffset.UtcNow;
            ReleaseSentLetterAttachments(item => item.Expires <= now || item.RoleId != current.RoleId ||
                item.LetterId != current.ActiveLetterId || !ReferenceEquals(item.Adapter, bridge.ConnectedAdapter));
        }
        if (fileDeliveryDraft is { } draft && sentLetterAttachments.Count == 0 &&
            (draft.Image is not null || draft.Contexts.Any(x => x.Bytes is not null) ||
             !ReferenceEquals(draft.Adapter, bridge.ConnectedAdapter) || draft.LetterId != bridge.GetViewState().ActiveLetterId))
            fileDeliveryDraft = null;
        if (letterImage is { } attachment && !attachment.Matches(bridge.GetViewState(), bridge.ConnectedAdapter))
            ClearLetterImage();
        if (letterContexts.Count > 0)
        {
            var current = bridge.GetViewState();
            foreach (var kind in letterContexts.Where(item => !item.Value.Matches(current, bridge.ConnectedAdapter))
                .Select(item => item.Key).ToArray())
                letterContexts.Remove(kind);
        }
        if (pending is not { } request) return;
        var state = bridge.GetViewState();
        var same = bridge.IsConnected && state.RoleId == request.RoleId && state.ActiveLetterId == request.LetterId;
        if (same && request.Expires > DateTimeOffset.UtcNow) return;
        if (approval is not null && same) return;
        pending = null;
        approval?.Close();
        if (same && request.Approval is not null) Decide(state, request, "cancel");
        Host(DeskPropKind.Letter)?.PostEvent(new { type = "interaction.expired" });
    }

    private sealed record StagePendingInteraction(string RoleId, string LetterId, string RunId, string RequestId,
        long Revision, DateTimeOffset Expires, string? Title, ChatWebApproval? Approval, JsonElement? Questions);
}
